using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;

namespace Eck.Core.Characters;

public enum HeldKind { Weapon, Shield, Torch }

/// <summary>
/// A thing in a creature's hand and where the game puts it (0.9.46) [VERIFIED: code FUN_1000efd80 (what goes where),
/// FUN_100155250 and the table 0x1002bac50 (the grips), FUN_1001539e0 (a weapon), FUN_100153d50 (a shield),
/// FUN_100155c20 (a torch)]: the thing's own space placed by a grip in the frame of a bone — the right hand (17), the
/// left hand (18), for a shield the left forearm (16).
/// </summary>
public sealed record HeldItem(int Hand, HeldKind Kind, string Model, uint WeaponClass, uint Reference)
{
    /// <summary>The weapon's part 0x4000 as the game has it: what <see cref="Forge"/> makes a «@…» weapon by; null — none.</summary>
    public byte[]? Weapon { get; init; }

    private const int RightHand = 17, LeftHand = 18, LeftForearm = 16, Ogre = 4;

    /// <summary>A grip: the bone, the place in its frame (cm), the angles (degrees, the game's order), the ogre's own place.</summary>
    private readonly record struct Grip(int Bone, Vector3 At, Vector3 Angles, Vector3 OgreAt);

    // by the weapon's class (bits 0x70 of its first word): one hand, two hands, poles; then a weapon in the other hand, a torch there
    private static readonly Grip OneHanded = new(RightHand, new(-12, -1.5f, 6), new(70, -15, 20), new(-27.5f, -7, 9));
    private static readonly Grip TwoHanded = new(RightHand, new(-13, -2, 6), new(70, -15, 20), new(-30, -2, 14));
    private static readonly Grip Pole = new(LeftHand, new(11, -2, 2), new(110, 15, -170), new(11, -2, 2));
    private static readonly Grip OtherHand = new(LeftHand, new(11, -0.5f, 6), new(110, 15, 160), new(30, -4, 14));
    private static readonly Grip TorchHand = new(LeftHand, new(13, -1.5f, 6), new(70, 15, -20), new(13, -1.5f, 6));

    /// <summary>
    /// What a reference of a record's hand (0 — the right, 1 — the left) is; null — nothing the game holds in a hand.
    /// Templates of the level — as the game has them once it is loaded (<see cref="LoadedPart"/>).
    /// </summary>
    public static HeldItem? Of(uint reference, int hand, RdbDatabase? level, RdbDatabase objects)
    {
        byte[]? Part(uint kind) => (reference & 0x3FFFFFFF) == 0 ? null : LoadedPart.Of(reference, kind, level, objects);
        if (Part(RdbPart.Item) is not { Length: >= 16 } item || RdbDatabase.Text16(item) is not { Length: > 0 } model)
            return null;
        var weapon = Part(RdbPart.Weapon);
        uint cls = weapon is { Length: >= 4 } ? BinaryPrimitives.ReadUInt32LittleEndian(weapon) : 0;
        bool burns = Part(RdbPart.Light) != null;
        if (cls == 0 && !(hand == 1 && burns))
            return Part(RdbPart.Shield) != null ? new HeldItem(hand, HeldKind.Shield, model, 0, reference) : null;
        return new HeldItem(hand, burns ? HeldKind.Torch : HeldKind.Weapon, model, cls, reference) { Weapon = weapon };
    }

    /// <summary>A weapon the game puts together from parts («@…», <see cref="Items.FactoryRecipe"/>), else a model of Objects.rpk.</summary>
    public bool BuiltFromParts => Model.StartsWith('@');

    /// <summary>
    /// The bone the thing hangs on and its place in the bone's frame. <paramref name="size"/> — the race's size times the
    /// build's (<see cref="SizeOf"/>).
    /// </summary>
    public (int Bone, Matrix4x4 Place) On(BodySkeleton body, int race, float size)
    {
        if (Kind == HeldKind.Shield)
        {
            // on the forearm, at the joint of the hand
            var joint = body.Rest.TryGetValue(LeftHand, out var hand) && body.Rest.TryGetValue(LeftForearm, out var arm) && Matrix4x4.Invert(arm, out var inverse)
                ? Vector3.Transform(hand.Translation, inverse) : Vector3.Zero;
            return (LeftForearm, StoryStart.GameEuler(new Vector3(0, 0, -5), joint));
        }
        var grip = Hand == 1 ? (Kind == HeldKind.Torch ? TorchHand : OtherHand)
            : (WeaponClass & 0xF0) == 0x90 ? OneHanded : ((WeaponClass & 0x70) >> 4) switch { 2 => TwoHanded, 3 => Pole, _ => OneHanded };
        return (grip.Bone, StoryStart.GameEuler(grip.Angles, race == Ogre ? grip.OgreAt : grip.At * size));
    }

    /// <summary>
    /// The way a creature holds what is in its hands [VERIFIED: code FUN_100152660]: which sets of motions it moves by
    /// (<see cref="HumanoidMotions.Find(string, string, uint)"/>); 0 — empty hands.
    /// </summary>
    public static uint StyleOf(IReadOnlyList<HeldItem> held)
    {
        const uint torchToo = 0x10010000;
        var right = held.FirstOrDefault(h => h.Hand == 0);
        var left = held.FirstOrDefault(h => h.Hand == 1);
        bool burns = right?.Kind == HeldKind.Torch;
        if (left != null)
            return left.Kind switch { HeldKind.Shield => 0x100 | (burns ? torchToo : 0), HeldKind.Torch => 3u, _ => 4u };
        uint cls = (right?.WeaponClass ?? 0) & 0xFFFF;
        return (cls & 0xF0) switch
        {
            0x10 => burns ? torchToo | 1 : 1,
            0x20 => cls == 0x521 ? 0x30u : (cls & 1) != 0 ? 0x20u : 0x10u,
            0x30 => 0x40,
            _ => 0,
        };
    }

    /// <summary>How the grip's place grows with the body: tall people hold a little farther out (FUN_1000ee9c0).</summary>
    public static float SizeOf(BodyBuild build, float raceSize = 1f) => raceSize * (1 - build.Height * 0.05f);
}
