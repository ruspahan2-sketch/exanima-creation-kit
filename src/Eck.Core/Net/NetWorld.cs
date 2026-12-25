using System.Numerics;

namespace Eck.Core.Net;

/// <summary>A character's movement state on the floor (metres, radians).</summary>
public struct NetBody
{
    public Vector2 Position;
    public Vector2 Velocity;
    public float Yaw;

    public NetBody(Vector2 position, float yaw)
    {
        Position = position;
        Yaw = yaw;
        Velocity = Vector2.Zero;
    }

    public readonly Vector3 Position3 => new(Position.X, 0, Position.Y);
    public readonly Vector3 Velocity3 => new(Velocity.X, 0, Velocity.Y);

    public static NetBody From(NetEntity e) => new() { Position = new Vector2(e.Position.X, e.Position.Z), Velocity = new Vector2(e.Velocity.X, e.Velocity.Z), Yaw = e.Yaw };
}

/// <summary>
/// The prototype's world (spec §16.3: "a separate experimental prototype"): a 20 × 20 m room with pillars, a wall
/// across it with a door (server-owned state), a barrel that characters push (a server-side physics body) and
/// wandering creatures (server-side AI). The character step is the same code on the server and in a client's
/// prediction — it is deterministic for the same inputs and door state.
/// </summary>
public sealed class NetWorld
{
    public const float Half = 10f, CharacterRadius = 0.3f, WalkSpeed = 1.6f, RunSpeed = 3.6f, TurnRate = 2.6f;
    public const float DoorHalfWidth = 0.7f, WallZ = 2f, DoorReach = 1.6f;
    public const float BarrelRadius = 0.4f, BarrelFriction = 2.5f;

    public static readonly Vector2[] Pillars = [new(-5, -5), new(5, -5), new(-5, 6), new(5, 6), new(0, -6)];
    public const float PillarRadius = 0.6f;

    public static readonly Vector2 DoorCentre = new(0, WallZ);
    public static readonly uint DoorId = NetEntity.Id(NetKind.Door, 0);
    public static readonly uint BarrelId = NetEntity.Id(NetKind.PhysicsObject, 0);

    /// <summary>World identity sent in the Welcome (both ends must run the same world).</summary>
    public const uint WorldId = 0x16010001;

    public bool DoorOpen { get; set; }
    public NetBody Barrel = new(new Vector2(1.5f, -3f), 0);
    public NetBody[] Creatures { get; } = [new(new Vector2(-6, -1), 0), new(new Vector2(6, 8), 3.1f)];
    private readonly Random _creatureRandom = new(7);
    private readonly float[] _creatureTurn = [0.6f, -0.5f];

    public static NetBody Spawn(int slot) => new(new Vector2(-2 + 4 * (slot % 2), -7 + 1.5f * (slot / 2)), 0);

    /// <summary>One fixed step of a character by one input (server and prediction).</summary>
    public static NetBody Step(NetBody s, NetInput input, float dt, bool doorOpen)
    {
        s.Yaw += input.Turn / 127f * TurnRate * dt;
        float speed = (input.Buttons & NetInput.Run) != 0 ? RunSpeed : WalkSpeed;
        var forward = new Vector2(MathF.Sin(s.Yaw), MathF.Cos(s.Yaw));
        var right = new Vector2(forward.Y, -forward.X);
        var wish = (forward * input.Forward + right * input.Strafe) / 127f;
        if (wish.LengthSquared() > 1)
            wish = Vector2.Normalize(wish);
        var target = wish * speed;
        s.Velocity += (target - s.Velocity) * MathF.Min(1, 10 * dt);
        var before = s.Position;
        s.Position += s.Velocity * dt;
        s.Position = Collide(before, s.Position, CharacterRadius, doorOpen);
        return s;
    }

    /// <summary>Keeps a circle inside the room, out of the pillars and out of the wall (the doorway lets it through when open).</summary>
    public static Vector2 Collide(Vector2 before, Vector2 p, float radius, bool doorOpen)
    {
        float lim = Half - radius;
        p = Vector2.Clamp(p, new Vector2(-lim), new Vector2(lim));
        foreach (var c in Pillars)
        {
            var d = p - c;
            float min = radius + PillarRadius;
            if (d.LengthSquared() < min * min)
                p = c + (d.LengthSquared() < 1e-8f ? new Vector2(min, 0) : Vector2.Normalize(d) * min);
        }
        // the wall z = WallZ, 0.2 m thick; the doorway |x| < DoorHalfWidth
        float wallHalf = 0.1f + radius;
        bool inDoorway = MathF.Abs(p.X) < DoorHalfWidth - radius * 0.5f;
        if (MathF.Abs(p.Y - WallZ) < wallHalf && !(doorOpen && inDoorway))
            p.Y = before.Y < WallZ ? WallZ - wallHalf : WallZ + wallHalf;
        return p;
    }

    /// <summary>The server's own bodies: the barrel pushed by characters, the creatures wandering.</summary>
    public void StepServerBodies(float dt, IEnumerable<NetBody> characters)
    {
        // barrel: pushed out of characters, slides with friction (the server is its only authority)
        foreach (var c in characters)
        {
            var d = Barrel.Position - c.Position;
            float min = BarrelRadius + CharacterRadius;
            if (d.LengthSquared() < min * min && d.LengthSquared() > 1e-8f)
            {
                var n = Vector2.Normalize(d);
                Barrel.Position = c.Position + n * min;
                Barrel.Velocity += n * MathF.Max(0, Vector2.Dot(c.Velocity, n)) * 0.9f;
            }
        }
        Barrel.Velocity *= MathF.Max(0, 1 - BarrelFriction * dt);
        var before = Barrel.Position;
        Barrel.Position = Collide(before, Barrel.Position + Barrel.Velocity * dt, BarrelRadius, DoorOpen);
        // creatures: walk and turn now and then
        for (int k = 0; k < Creatures.Length; k++)
        {
            if (_creatureRandom.NextDouble() < 0.02)
                _creatureTurn[k] = (float)(_creatureRandom.NextDouble() * 2 - 1) * 0.9f;
            var c = Creatures[k];
            var stepped = Step(c, new NetInput(0, 70, 0, (sbyte)(_creatureTurn[k] * 127), 0), dt, DoorOpen);
            if (Vector2.Distance(stepped.Position, c.Position + c.Velocity * dt) > 0.01f)
                _creatureTurn[k] = -_creatureTurn[k] + 0.3f;
            Creatures[k] = stepped;
        }
    }

    public static bool NearDoor(Vector2 p) => Vector2.Distance(p, DoorCentre) < DoorReach;

    /// <summary>A blow's reach (metres from the attacker's centre) and half its arc (radians) in front.</summary>
    public const float BlowReach = 1.6f, BlowArc = 1.05f;

    /// <summary>Does a blow of <paramref name="attacker"/> land on something at <paramref name="target"/> (x, z)? The
    /// same test on the client (what it shows) and on the server (what it had at the client's view time).</summary>
    public static bool InReach(NetBody attacker, Vector2 target)
    {
        var to = target - attacker.Position;
        float d = to.Length();
        if (d > BlowReach || d < 1e-4f)
            return d < 1e-4f;
        float want = MathF.Atan2(to.X, to.Y);
        return MathF.Abs(MathF.IEEERemainder(want - attacker.Yaw, MathF.Tau)) <= BlowArc;
    }

    /// <summary>The server's entities other than the players: the door, the barrel, the creatures.</summary>
    public IEnumerable<NetEntity> WorldEntities()
    {
        yield return new NetEntity(DoorId, new Vector3(DoorCentre.X, 0, DoorCentre.Y), 0, Vector3.Zero, DoorOpen ? 1u : 0u);
        yield return new NetEntity(BarrelId, Barrel.Position3, Barrel.Yaw, Barrel.Velocity3, 0);
        for (int k = 0; k < Creatures.Length; k++)
            yield return new NetEntity(NetEntity.Id(NetKind.Creature, k), Creatures[k].Position3, Creatures[k].Yaw, Creatures[k].Velocity3, 0);
    }

    /// <summary>A hash of a state (positions to the millimetre), to compare ends (desync detection).</summary>
    public static uint Hash(IEnumerable<NetEntity> entities)
    {
        uint h = 2166136261;
        foreach (var e in entities.OrderBy(e => e.NetId))
        {
            void Mix(int v)
            {
                h ^= (uint)v;
                h *= 16777619;
            }
            Mix((int)e.NetId);
            Mix((int)MathF.Round(e.Position.X * 1000));
            Mix((int)MathF.Round(e.Position.Z * 1000));
            Mix((int)e.State);
        }
        return h;
    }
}
