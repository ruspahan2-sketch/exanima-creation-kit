using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Eck.Core.Net;

/// <summary>Kinds of network entities; the high byte of a <see cref="NetEntity.NetId"/>.</summary>
public enum NetKind : byte
{
    None = 0,
    Player = 1,
    Creature = 2,
    Door = 3,
    PhysicsObject = 4,
    Mechanism = 5,
    Container = 6,
    Trigger = 7,
    Logic = 8,
}

/// <summary>One command of a player for one server tick: move (−127…127 each), turn, buttons.</summary>
/// <param name="Sequence">Grows by one per client tick; the server applies each exactly once, in order.</param>
/// <param name="Buttons"><see cref="Run"/>, <see cref="Use"/>, <see cref="Attack"/>.</param>
/// <param name="ViewTime">The server time (seconds) the client was showing the others at when it gave this command —
/// the server checks a blow against the world as the player saw it (lag compensation).</param>
public readonly record struct NetInput(uint Sequence, sbyte Forward, sbyte Strafe, sbyte Turn, byte Buttons, float ViewTime = 0)
{
    public const byte Run = 1, Use = 2, Attack = 4;
}

/// <summary>The state of one entity in a snapshot (positions in metres, yaw in radians).</summary>
/// <param name="State">Kind-specific: a door — 1 open; a player — the last buttons.</param>
public readonly record struct NetEntity(uint NetId, Vector3 Position, float Yaw, Vector3 Velocity, uint State)
{
    public NetKind Kind => (NetKind)(NetId >> 24);

    public static uint Id(NetKind kind, int index) => ((uint)kind << 24) | (uint)index;
}

/// <summary>A reliable event (delivered once, in order): a door opened, a lever pulled, a creature died…</summary>
/// <param name="Sequence">1, 2, 3… per server.</param>
/// <param name="Kind"><see cref="NetEvents"/>.</param>
public readonly record struct NetEvent(uint Sequence, uint NetId, ushort Kind, uint Value);

public static class NetEvents
{
    /// <summary><see cref="Hit"/>: NetId — who was hit, Value — the attacker's place (high byte) and the number of the
    /// command that struck (low 24 bits).</summary>
    public const ushort DoorOpened = 1, DoorClosed = 2, PlayerJoined = 3, PlayerLeft = 4, Hit = 5;

    public static string Text(ushort kind) => kind switch
    {
        DoorOpened => "дверь открыта",
        DoorClosed => "дверь закрыта",
        PlayerJoined => "игрок вошёл",
        PlayerLeft => "игрок вышел",
        Hit => "попадание",
        _ => $"событие {kind}",
    };
}

public enum NetMessageKind : byte
{
    Hello = 1,
    Welcome = 2,
    Input = 3,
    Snapshot = 4,
    Bye = 5,
}

/// <summary>A decoded packet (only the fields of its kind are set).</summary>
public sealed class NetMessage
{
    public NetMessageKind Kind { get; init; }

    // Hello
    public string Name { get; init; } = "";
    public uint Token { get; init; }
    /// <summary>The place the player asks for (its own after a reconnect); 0xFF — any.</summary>
    public byte WantedSlot { get; init; } = AnySlot;
    public const byte AnySlot = 0xFF;

    // Welcome
    public ushort Slot { get; init; }
    public uint PlayerId { get; init; }
    public ushort TickRate { get; init; }
    public uint WorldId { get; init; }

    // Input
    public uint AckTick { get; init; }
    public uint AckEvent { get; init; }
    public IReadOnlyList<NetInput> Inputs { get; init; } = [];

    // Snapshot
    public uint Tick { get; init; }
    public uint LastInput { get; init; }
    public uint Hash { get; init; }
    public IReadOnlyList<NetEntity> Entities { get; init; } = [];
    public IReadOnlyList<NetEvent> Events { get; init; } = [];
}

/// <summary>
/// The kit's network prototype protocol (spec §16): little-endian packets <c>"ECKN" u8 version u8 kind …</c>.
/// Inputs travel redundantly (the last unacknowledged ones in every packet), events reliably (resent until the
/// client acknowledges their sequence), snapshots are unreliable (the newest wins).
/// </summary>
public static class NetProtocol
{
    public const uint Magic = 0x4E4B4345;   // "ECKN"
    public const byte Version = 1;
    public const int MaxInputsPerPacket = 8, MaxEventsPerPacket = 32, MaxPacket = 1400;
    public const int EntityBytes = 4 + 12 + 4 + 12 + 4;

    public static byte[] Hello(string name, uint token, byte wantedSlot = NetMessage.AnySlot)
    {
        var w = Head(NetMessageKind.Hello, 64);
        var bytes = Encoding.UTF8.GetBytes(name.Length > 32 ? name[..32] : name);
        w.Add((byte)bytes.Length);
        w.AddRange(bytes);
        U32(w, token);
        w.Add(wantedSlot);
        return [.. w];
    }

    public static byte[] Welcome(ushort slot, uint playerId, ushort tickRate, uint tick, uint worldId)
    {
        var w = Head(NetMessageKind.Welcome, 24);
        U16(w, slot);
        U32(w, playerId);
        U16(w, tickRate);
        U32(w, tick);
        U32(w, worldId);
        return [.. w];
    }

    public static byte[] Input(uint ackTick, uint ackEvent, IReadOnlyList<NetInput> inputs)
    {
        if (inputs.Count > MaxInputsPerPacket)
            throw new ArgumentException($"не больше {MaxInputsPerPacket} команд в пакете");
        var w = Head(NetMessageKind.Input, 16 + 12 * inputs.Count);
        U32(w, ackTick);
        U32(w, ackEvent);
        w.Add((byte)inputs.Count);
        foreach (var i in inputs)
        {
            U32(w, i.Sequence);
            w.Add((byte)i.Forward);
            w.Add((byte)i.Strafe);
            w.Add((byte)i.Turn);
            w.Add(i.Buttons);
            F32(w, i.ViewTime);
        }
        return [.. w];
    }

    public static byte[] Snapshot(uint tick, uint lastInput, uint hash, IReadOnlyList<NetEntity> entities, IReadOnlyList<NetEvent> events)
    {
        if (events.Count > MaxEventsPerPacket)
            events = events.Take(MaxEventsPerPacket).ToList();
        var w = Head(NetMessageKind.Snapshot, 24 + EntityBytes * entities.Count + 14 * events.Count);
        U32(w, tick);
        U32(w, lastInput);
        U32(w, hash);
        U16(w, (ushort)entities.Count);
        foreach (var e in entities)
        {
            U32(w, e.NetId);
            V3(w, e.Position);
            F32(w, e.Yaw);
            V3(w, e.Velocity);
            U32(w, e.State);
        }
        w.Add((byte)events.Count);
        foreach (var e in events)
        {
            U32(w, e.Sequence);
            U32(w, e.NetId);
            U16(w, e.Kind);
            U32(w, e.Value);
        }
        return [.. w];
    }

    public static byte[] Bye() => [.. Head(NetMessageKind.Bye, 6)];

    /// <summary>Decodes a packet; null when it is not one of ours or does not read to its end.</summary>
    public static NetMessage? Read(ReadOnlySpan<byte> p)
    {
        if (p.Length < 6 || BinaryPrimitives.ReadUInt32LittleEndian(p) != Magic || p[4] != Version)
            return null;
        var kind = (NetMessageKind)p[5];
        var r = new Reader(p[6..].ToArray());
        try
        {
            NetMessage m = kind switch
            {
                NetMessageKind.Hello => new NetMessage { Kind = kind, Name = Encoding.UTF8.GetString(r.Bytes(r.U8())), Token = r.U32(), WantedSlot = r.U8() },
                NetMessageKind.Welcome => new NetMessage { Kind = kind, Slot = r.U16(), PlayerId = r.U32(), TickRate = r.U16(), Tick = r.U32(), WorldId = r.U32() },
                NetMessageKind.Input => ReadInput(r),
                NetMessageKind.Snapshot => ReadSnapshot(r),
                NetMessageKind.Bye => new NetMessage { Kind = kind },
                _ => throw new InvalidDataException("kind"),
            };
            return r.AtEnd ? m : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static NetMessage ReadInput(Reader r)
    {
        uint ackTick = r.U32(), ackEvent = r.U32();
        int n = r.U8();
        if (n > MaxInputsPerPacket)
            throw new InvalidDataException("inputs");
        var list = new NetInput[n];
        for (int k = 0; k < n; k++)
            list[k] = new NetInput(r.U32(), (sbyte)r.U8(), (sbyte)r.U8(), (sbyte)r.U8(), r.U8(), r.F32());
        return new NetMessage { Kind = NetMessageKind.Input, AckTick = ackTick, AckEvent = ackEvent, Inputs = list };
    }

    private static NetMessage ReadSnapshot(Reader r)
    {
        uint tick = r.U32(), last = r.U32(), hash = r.U32();
        int n = r.U16();
        var entities = new NetEntity[n];
        for (int k = 0; k < n; k++)
            entities[k] = new NetEntity(r.U32(), r.V3(), r.F32(), r.V3(), r.U32());
        int m = r.U8();
        var events = new NetEvent[m];
        for (int k = 0; k < m; k++)
            events[k] = new NetEvent(r.U32(), r.U32(), r.U16(), r.U32());
        return new NetMessage { Kind = NetMessageKind.Snapshot, Tick = tick, LastInput = last, Hash = hash, Entities = entities, Events = events };
    }

    private static List<byte> Head(NetMessageKind kind, int capacity)
    {
        var w = new List<byte>(capacity + 6);
        U32(w, Magic);
        w.Add(Version);
        w.Add((byte)kind);
        return w;
    }

    private static void U16(List<byte> w, ushort v)
    {
        w.Add((byte)v);
        w.Add((byte)(v >> 8));
    }

    private static void U32(List<byte> w, uint v)
    {
        w.Add((byte)v);
        w.Add((byte)(v >> 8));
        w.Add((byte)(v >> 16));
        w.Add((byte)(v >> 24));
    }

    private static void F32(List<byte> w, float v) => U32(w, BitConverter.SingleToUInt32Bits(v));

    private static void V3(List<byte> w, Vector3 v)
    {
        F32(w, v.X);
        F32(w, v.Y);
        F32(w, v.Z);
    }

    private sealed class Reader(byte[] data)
    {
        private int _at;

        public bool AtEnd => _at == data.Length;

        private ReadOnlySpan<byte> Take(int n)
        {
            if (n < 0 || _at + n > data.Length)
                throw new InvalidDataException("short");
            var s = data.AsSpan(_at, n);
            _at += n;
            return s;
        }

        public byte U8() => Take(1)[0];
        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        public float F32() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));
        public Vector3 V3() => new(F32(), F32(), F32());
        public byte[] Bytes(int n) => Take(n).ToArray();
    }
}
