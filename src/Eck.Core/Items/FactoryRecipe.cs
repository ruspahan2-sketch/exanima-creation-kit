using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Eck.Core.Assets;

namespace Eck.Core.Items;

/// <summary>One material a group of a weapon may be made of: how rare it is and at which quality it is used.</summary>
public readonly record struct FactoryChoice(byte Material, byte Rarity, byte Colour, byte Rule)
{
    /// <summary>The colour is the one named here; else it is drawn by the material's own rule.</summary>
    public bool OwnColour => Rule == 5;
    /// <summary>A second layer of the same material goes over it through one of the emblems' patterns.</summary>
    public bool Patterned => (Rule & 0x40) != 0;
}

/// <summary>A group of materials of a recipe ("Assembly", "Blade" …): the weapon is made with one of its choices.</summary>
public sealed record FactoryGroup(string Name, IReadOnlyList<FactoryChoice> Choices);

/// <summary>
/// One choice for a slot of a weapon: a model of <c>Components.rpk</c> (its pictures — <c>ComponentTex.rpk</c>, the
/// name with d, n, m1…m4) and how often the game picks it.
/// </summary>
public sealed record FactoryVariant(string Model, int Weight)
{
    /// <summary>By mask m1…m4: the material group it is made of.</summary>
    public byte[] Groups { get; init; } = [0, 0, 0, 0];
    /// <summary>Marks shared with pieces of other slots: they go only with each other (the extras of the recipe).</summary>
    public byte Pair { get; init; }
    /// <summary>Slots (bits) that stay empty with this piece.</summary>
    public ushort Excludes { get; init; }
    /// <summary>0x8 — not turned at random; 0x1000 — an emblem goes on it, placed by the numbers after.</summary>
    public ushort Flags { get; init; }
    /// <summary>How far up it carries the pieces that stand on it (0.1 cm).</summary>
    public sbyte Lift { get; init; }
    /// <summary>What it adds to the weapon's slash, crush, pierce and thrust.</summary>
    public (short Slash, short Crush, short Pierce, short Thrust) Adds { get; init; }
}

/// <summary>
/// How a slot varies from weapon to weapon (28 bytes): the kind of change and its axis, how much, where, and how much of
/// the draw comes from the second seed.
/// </summary>
public readonly record struct FactoryChange(uint Flags, float Amount, float At, float Span, float Second)
{
    /// <summary>How much of the draw the weapon's numbers follow.</summary>
    public float Weight { get; init; } = 1f;

    /// <summary>1 — scaled, 2 — stretched within a span, 3 — tapered, 4 — bent, 5 — thickened outside a core, 6 — its picture stretched.</summary>
    public int Kind => (int)(Flags & 0xFF);
    /// <summary>0 — all, 1…3 — X, Y, Z, 4 — XY, 5 — XZ, 6 — YZ.</summary>
    public int Axis => (int)(Flags >> 8 & 0xFF);
    /// <summary>Only the side above the point; for a bend — only one way; for a scale — pieces standing on it are scaled too.</summary>
    public bool OneSided => (Flags & 0x10000) != 0;
    /// <summary>Pieces standing on this one change with it.</summary>
    public bool Passes => (Flags & 0x40000) != 0;

    /// <summary>The factor of a draw −1…1 (FUN_10020b840): 1 + x upwards, 1 / (1 − x) downwards.</summary>
    public float Factor(float draw)
    {
        float x = draw * Amount;
        return x <= 0 ? 1f / (1f - x) : x + 1f;
    }
}

/// <summary>
/// A slot of a weapon the game assembles (grip, guard, blade, pommel…): where its piece stands (cm), turned (radians, the
/// game's order X, Z, Y) and scaled, on which other piece, where its picture goes in the weapon's, and the pieces it may be.
/// </summary>
public sealed record FactoryPart(uint Flags, string Name, Vector3 Position, Vector3 Rotation, Vector3 Scale, IReadOnlyList<FactoryVariant> Variants)
{
    public Vector2 UvOffset { get; init; }
    public Vector2 UvScale { get; init; } = Vector2.One;
    /// <summary>The share of the piece's picture cut off on the right.</summary>
    public float UvCut { get; init; }
    public IReadOnlyList<FactoryChange> Changes { get; init; } = [];
    /// <summary>How often the slot is filled, %.</summary>
    public int Chance { get; init; } = 100;
    /// <summary>The slot (from 1) this one stands on; 0 — the weapon's origin.</summary>
    public int Parent { get; init; }
    /// <summary>What the piece is for the weapon's numbers: 1 — the grip, 2, 3 — the head, 4 …, 6 — a second head.</summary>
    public int Role { get; init; }
    /// <summary>Where on the parent: 0 — by its own lift, 1…3 — its lower side along X, Y, Z, 4…6 — the upper one.</summary>
    public int Attach { get; init; }
    /// <summary>Marks (<see cref="FactoryVariant.Pair"/>) an earlier slot has set the pick of.</summary>
    public byte Needs { get; init; }

    /// <summary>A cut into another piece (a fuller, holes): only its pictures are drawn over that piece's, it has no model.</summary>
    public bool IsCut => (Flags & 1) != 0;
    /// <summary>Turned round its axis at random (with the pieces that stand on it).</summary>
    public bool Turns => (Flags & 0x10) != 0;
}

/// <summary>
/// A recipe of <c>Factories.rpk</c> (<c>.fac</c>): how the game builds a weapon whose model is "@Name" in
/// <c>objdb.rdb</c> (98 of 208 weapons) out of <c>Components.rpk</c> pieces, one per slot, no two weapons alike.
/// [VERIFIED: the game's reader FUN_10020b320; all 106 recipes of 0.9.5.2g read to their last byte]
/// <code>
/// u32 magic 0xAFCE0F0v (v = 0..2); u32; u32; u32[4]; u32 width, height of the weapon's pictures; u32 n; n × 8 bytes (n = 0)
/// u32 n; n × group: name[16]; 8 × {u8 material, u8 rarity and quality, u8 colour, u8 rule}; u8 choices; 7 bytes
/// u32 n; n × part:
///   u32 flags; name[16]; pos[3]; rot[3]; scale[3]; f32 uv offset[2], scale[2], cut;
///   3 × change {u32 flags; f32 amount, at, span; from v1 on: f32 second, weight, u32};
///   u8 chance, parent, role, attach; u32 n; n × variant:
///     name[16]; u8 group[10]; i16 slash, crush, pierce, thrust; u8 weight, pair; u16 excludes; u16 flags; v2: i8 emblem scale, lift, emblem shift[2]
/// u32 n; n × name[16]                                             the marks of pairs
/// </code>
/// How a weapon is made of it — <see cref="Forge"/>.
/// </summary>
public sealed class FactoryRecipe
{
    public const string Package = "Factories.rpk";
    public const string PartsPackage = "Components.rpk", PicturesPackage = "ComponentTex.rpk";
    public const uint Magic = 0xAFCE0F00;
    private const int ChoiceCount = 8;

    private static readonly ConditionalWeakTable<GameData, Dictionary<string, FactoryRecipe?>> Cache = new();

    public int Version { get; private init; }
    /// <summary>Size of the weapon's pictures: all its pieces share them, each in its own place.</summary>
    public int Width { get; private init; } = 256;
    public int Height { get; private init; } = 256;
    public IReadOnlyList<FactoryGroup> Groups { get; private init; } = [];
    public IReadOnlyList<FactoryPart> Parts { get; private init; } = [];
    public IReadOnlyList<string> Extras { get; private init; } = [];

    /// <summary>The recipe of an item model "@Name" (<c>Factories.rpk/name</c>); null for a plain model.</summary>
    public static AssetPath? EntryOf(string? model) =>
        model is { Length: > 1 } && model[0] == '@' ? new AssetPath(Package, model[1..].Trim().ToLowerInvariant()) : null;

    /// <summary>The recipe of the weapon "@Name" (read once per game); null — there is none or it does not read.</summary>
    public static FactoryRecipe? Load(GameData game, string? model)
    {
        if (EntryOf(model) is not { } entry)
            return null;
        var cache = Cache.GetValue(game, _ => new Dictionary<string, FactoryRecipe?>(StringComparer.OrdinalIgnoreCase));
        lock (cache)
        {
            if (cache.TryGetValue(entry.Entry, out var known))
                return known;
        }
        FactoryRecipe? recipe = null;
        if (game.FindEntry(entry) != null)
        {
            try
            {
                recipe = Parse(game.Read(entry));
            }
            catch (InvalidDataException)
            {
                recipe = null;
            }
        }
        lock (cache)
            cache[entry.Entry] = recipe;
        return recipe;
    }

    public static FactoryRecipe Parse(ReadOnlySpan<byte> data)
    {
        var r = new Reader(data);
        uint magic = r.U32();
        int version = (int)(magic & 0xFF);
        if ((magic & ~0xFFu) != Magic || version > 2)
            throw new InvalidDataException($"не рецепт оружия (метка 0x{magic:X8})");
        r.Skip(6 * 4);
        int width = (int)r.U32(), height = (int)r.U32();
        r.Skip(8 * r.Count());
        var groups = new List<FactoryGroup>();
        for (int i = r.Count(); i > 0; i--)
        {
            var name = r.Name();
            var choices = new List<FactoryChoice>();
            for (int k = 0; k < ChoiceCount; k++)
                choices.Add(new FactoryChoice(r.U8(), r.U8(), r.U8(), r.U8()));
            int count = r.U8();
            r.Skip(7);
            groups.Add(new FactoryGroup(name, choices.Take(count).ToList()));
        }
        var parts = new List<FactoryPart>();
        for (int i = r.Count(); i > 0; i--)
        {
            uint flags = r.U32();
            var name = r.Name();
            var pos = r.Vector();
            var rot = r.Vector();
            var scale = r.Vector();
            var uvAt = new Vector2(r.F32(), r.F32());
            var uvScale = new Vector2(r.F32(), r.F32());
            float cut = r.F32();
            var changes = new FactoryChange[3];
            for (int k = 0; k < 3; k++)
            {
                uint what = r.U32();
                float amount = r.F32(), at = r.F32(), span = r.F32(), second = 0.3f, weigh = 1f;
                if (version > 0)
                {
                    second = r.F32();
                    weigh = r.F32();
                    r.Skip(4);
                }
                changes[k] = new FactoryChange(what, amount, at, span, second) { Weight = weigh };
            }
            int chance = r.U8(), parent = r.U8(), role = r.U8(), attach = r.U8();
            var variants = new List<FactoryVariant>();
            for (int k = r.Count(); k > 0; k--)
            {
                int start = r.Position;
                var model = r.Name();
                var of = new[] { r.U8(), r.U8(), r.U8(), r.U8() };
                r.Seek(start + 0x1A);
                var adds = ((short)r.U16(), (short)r.U16(), (short)r.U16(), (short)r.U16());
                int weight = r.U8();
                byte pair = r.U8();
                ushort excludes = (ushort)r.U16(), what = (ushort)r.U16();
                sbyte lift = 0;
                if (version == 2)
                {
                    r.Skip(1);
                    lift = (sbyte)r.U8();
                    r.Skip(2);
                }
                variants.Add(new FactoryVariant(model, weight == 0 && version < 2 ? 100 : weight)
                {
                    Groups = of, Pair = pair, Excludes = excludes, Flags = what, Lift = lift, Adds = adds,
                });
            }
            parts.Add(new FactoryPart(flags, name, pos, rot, scale, variants)
            {
                UvOffset = uvAt, UvScale = uvScale, UvCut = cut, Changes = changes, Chance = chance, Parent = parent, Role = role, Attach = attach,
            });
        }
        var extras = new List<string>();
        for (int i = r.Count(); i > 0; i--)
            extras.Add(r.Name());
        if (r.Position != data.Length)
            throw new InvalidDataException($"рецепт оружия прочитан не до конца ({r.Position} из {data.Length} байт)");
        return new FactoryRecipe
        {
            Version = version, Width = Math.Clamp(width, 16, 4096), Height = Math.Clamp(height, 16, 4096), Groups = groups, Extras = extras,
            Parts = WithNeeds(parts, extras.Count),
        };
    }

    /// <summary>Which marks each slot takes over from earlier ones (FUN_10020ca10).</summary>
    private static List<FactoryPart> WithNeeds(List<FactoryPart> parts, int marks)
    {
        var first = Enumerable.Repeat(byte.MaxValue, Math.Min(marks, 8)).ToArray();
        for (int i = 0; i < parts.Count; i++)
        {
            foreach (var v in parts[i].Variants)
                for (int m = 0; m < first.Length; m++)
                    if ((v.Pair & 1 << m) != 0 && i < first[m])
                        first[m] = (byte)i;
            byte needs = 0;
            for (int m = 0; m < first.Length; m++)
                if (first[m] < i)
                    needs |= (byte)(1 << m);
            parts[i] = parts[i] with { Needs = needs };
        }
        return parts;
    }

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        public int Position { get; private set; }

        private ReadOnlySpan<byte> Take(int n)
        {
            if (n < 0 || Position + n > _data.Length)
                throw new InvalidDataException($"рецепт оружия обрывается на байте {Position}");
            var s = _data.Slice(Position, n);
            Position += n;
            return s;
        }

        public void Skip(int n) => Take(n);
        public void Seek(int to)
        {
            if (to < Position)
                throw new InvalidDataException("рецепт оружия: неверный размер записи");
            Take(to - Position);
        }
        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        public int U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        public byte U8() => Take(1)[0];
        public float F32()
        {
            float f = BinaryPrimitives.ReadSingleLittleEndian(Take(4));
            if (!float.IsFinite(f) || MathF.Abs(f) > 1e6f)
                throw new InvalidDataException($"рецепт оружия: неверное число на байте {Position - 4}");
            return f;
        }
        public Vector3 Vector() => new(F32(), F32(), F32());
        public string Name()
        {
            var s = Take(16);
            int n = s.IndexOf((byte)0);
            return Encoding.Latin1.GetString(n < 0 ? s : s[..n]).Trim();
        }
        public int Count()
        {
            uint n = U32();
            return n > 1000 ? throw new InvalidDataException($"рецепт оружия: неверное количество {n}") : (int)n;
        }
    }
}
