using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Levels;

namespace Eck.Core.Characters;

/// <summary>
/// A race of <c>Resource.rpk/races.rdb</c> (magic 0xDBCB0D00): name[16] at +0, flags at +0x14, the body key[16] at
/// +0x20 (the body is <c>Resource.rpk/&lt;key&gt;base.rfc</c>; humans draw <c>humanmorph.rfc</c> over it).
/// Flags read by the skin code (FUN_1000ec3e0): 0x1 — two sexes (male/female textures), 0x100 — the body can rot
/// (Decomp). Only Human has 0x100 in 0.9.5.2g. [VERIFIED: data + code, docs/CHARACTER_SYSTEM.md §12]
/// </summary>
public sealed record RaceInfo(int Id, string Name, string Body, uint Flags)
{
    /// <summary>
    /// The motion set of humanoid.rsq the race moves by: name[16] at +0x48 ("Default", "Ogre", "Golem" …; the game
    /// reads the set name at +0x48 of the character's race data, FUN_1001523f0) [PARTLY VERIFIED: the offset is the
    /// code's, that the pointer there is this record is inferred from the names].
    /// </summary>
    public string MotionSet { get; init; } = "Default";
    public const uint TwoSexes = 0x1, OneSkin = 0x2, Wears = 0x4, GrowsHair = 0x10, GrowsBeard = 0x20, Decomposes = 0x100;
    public bool HasSexes => (Flags & TwoSexes) != 0;
    /// <summary>
    /// The skin over its body is painted by the game (FUN_1000ec3e0) from pictures named after the body: «…difm» colour,
    /// «…nrmm0» relief, «…spcm» gloss, for women «…f» — humans, and with one skin for all — ancients.
    /// </summary>
    public bool HasPaintedSkin => (Flags & (TwoSexes | OneSkin)) != 0;
    public bool CanDecompose => (Flags & Decomposes) != 0;
    /// <summary>The game gives the race hair (FUN_1000ee9c0) and beards (FUN_1000ec3e0) by these bits [VERIFIED: code].</summary>
    public bool HasHair => (Flags & GrowsHair) != 0;
    public bool HasBeard => (Flags & GrowsBeard) != 0;
    /// <summary>Things worn are seen on the race's body (FUN_1000e7ec0): humans, skeletons, ancients, ogres, the Manipulator.</summary>
    public bool WearsThings => (Flags & Wears) != 0;
    /// <summary>How large the race is reckoned (races.rdb +0x64; the grip of a weapon grows with it).</summary>
    public float Size { get; init; } = 1f;
    /// <summary>The race takes things into its hands (word +0x58, bit 0; FUN_1000f0170).</summary>
    public bool HoldsThings { get; init; } = true;
    /// <summary>Its sounds, sets of Sound.rpk (+0x134, +0x144, +0x174, +0x184): how its body moves, its steps, its voice, the voice of a rotten one; empty — none of its own.</summary>
    public string Rustle { get; init; } = "";
    public string Steps { get; init; } = "";
    public string Voice { get; init; } = "";
    public string RottenVoice { get; init; } = "";
    /// <summary>The race's body model in Resource.rpk.</summary>
    public AssetPath BodyPath => new("Resource.rpk", Body.ToLowerInvariant() + "base.rfc");
    public bool IsHuman => Body.Equals("Human", StringComparison.OrdinalIgnoreCase);
}

public static class RaceTable
{
    public const uint Magic = 0xDBCB0D00;
    public static readonly AssetPath Path = new("Resource.rpk", "races.rdb");
    private static readonly ConditionalWeakTable<GameData, IReadOnlyDictionary<int, RaceInfo>> Cache = new();

    /// <summary>The races of a races.rdb file: index {u32 id; u32; u32 offset; u32 size}, offsets from the data start.</summary>
    public static IReadOnlyDictionary<int, RaceInfo> Parse(byte[] rdb)
    {
        var result = new Dictionary<int, RaceInfo>();
        if (rdb.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(rdb) != Magic)
            throw new InvalidDataException("Не таблица рас (races.rdb)");
        int index = BinaryPrimitives.ReadInt32LittleEndian(rdb.AsSpan(4));
        int n = index / 16 - 1, data = 8 + index;
        if (n < 0 || n > 1000 || data > rdb.Length)
            throw new InvalidDataException("Таблица рас повреждена");
        for (int i = 0; i < n; i++)
        {
            var e = rdb.AsSpan(8 + 16 * i, 16);
            int id = BinaryPrimitives.ReadInt32LittleEndian(e);
            int off = BinaryPrimitives.ReadInt32LittleEndian(e[8..]), size = BinaryPrimitives.ReadInt32LittleEndian(e[12..]);
            if (size < 0x30 || data + off + size > rdb.Length)
                continue;
            var r = rdb.AsSpan(data + off, size);
            result[id] = new RaceInfo(id, Text(r[..16]), Text(r.Slice(0x20, 16)), BinaryPrimitives.ReadUInt32LittleEndian(r[0x14..]))
            {
                MotionSet = size >= 0x58 ? Text(r.Slice(0x48, 16)) : "Default",
                Size = size >= 0x68 && BinaryPrimitives.ReadSingleLittleEndian(r[0x64..]) is > 0.05f and < 20f and var s ? s : 1f,
                HoldsThings = size < 0x5C || (BinaryPrimitives.ReadUInt32LittleEndian(r[0x58..]) & 1) != 0,
                Rustle = Name(r, 0x134), Steps = Name(r, 0x144), Voice = Name(r, 0x174), RottenVoice = Name(r, 0x184),
            };
        }
        return result;
    }

    /// <summary>The game's races (cached per game), empty when the file is missing.</summary>
    public static IReadOnlyDictionary<int, RaceInfo> Load(GameData game) => Cache.GetValue(game, g =>
    {
        try
        {
            return Parse(g.Read(Path));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or FileNotFoundException)
        {
            return new Dictionary<int, RaceInfo>();
        }
    });

    private static string Name(ReadOnlySpan<byte> r, int at) => r.Length < at + 16 ? "" : Text(r.Slice(at, 16)) is var s && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? s : "";

    private static string Text(ReadOnlySpan<byte> s)
    {
        int z = s.IndexOf((byte)0);
        return Encoding.Latin1.GetString(z < 0 ? s : s[..z]);
    }
}

/// <summary>
/// How a character record (0xCDAC05..07, the game's TSGCharacter) asks the game to paint its body. Read in the
/// order of the game's own readers (FUN_100115450 for v7, FUN_100114a20 for v5/v6 — the same up to +0xb8), used by
/// the skin code FUN_1000ec3e0 [VERIFIED: code]:
/// <list type="bullet">
/// <item>+0x3c/+0x3e (file 56): two u16 → the skin colour (<see cref="SkinTone.Colour"/>);</item>
/// <item>+0x54 (file 92): bit 0 — female (races with two sexes), ((x &gt;&gt; 8) &amp; 0xFF) + 1 — the race id;</item>
/// <item>+0x38 (file 52), +0x90 (the first u32 after the worn list): decomposition — Decomp = +0x90 when the race
/// can rot and +0x90 or +0x38 is above 0 (the game clamps both to 0…1 on spawn, FUN_1000ee9c0);</item>
/// <item>+0xb8 (24 bytes after +0x90): the seed of the decomposition pattern's offset (UVOfs).</item>
/// </list>
/// </summary>
public sealed record CharacterLook(int RaceId, bool Female, ushort Tone, ushort Shade, float F38, float F90, uint Seed)
{
    /// <summary>The build of the body: fat, muscles, height, age (0.9.45); <see cref="BodyBuild.Plain"/> — the skin file's own body.</summary>
    public BodyBuild Build { get; init; } = BodyBuild.Plain;

    /// <summary>Hair and beard (0.9.45).</summary>
    public HairLook Hair { get; init; } = HairLook.None;

    /// <summary>The beard's number the game paints for this race, 0 — none (women and races without beards have none).</summary>
    public int BeardFor(RaceInfo? race) => race?.HasBeard == true && !Female && Hair.Beard <= HairLook.Beards ? Hair.Beard : 0;

    /// <summary>Where the record keeps the skin colour's two numbers (u16 0…65535).</summary>
    public const int ToneAt = 56, ShadeAt = 58;

    /// <summary>A copy of a record with another skin colour (<see cref="SkinTone.Colour"/> of the two numbers, 0…1).</summary>
    public static byte[] WithTone(byte[] record, float tone, float shade)
    {
        if (Read(record) == null)
            throw new InvalidDataException("Запись существа не разбирается: цвет кожи менять нельзя");
        var r = (byte[])record.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(ToneAt), (ushort)MathF.Round(Math.Clamp(tone, 0, 1) * 65535));
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(ShadeAt), (ushort)MathF.Round(Math.Clamp(shade, 0, 1) * 65535));
        return r;
    }

    /// <summary>
    /// A copy of a record of another race: the body, its motions and characteristics are the race's (bits 8…15 of the
    /// field at 92 = the race id − 1); everything else stays.
    /// </summary>
    public static byte[] WithRace(byte[] record, int raceId)
    {
        if (Read(record) == null)
            throw new InvalidDataException("Запись существа не разбирается: расу менять нельзя");
        if (raceId is < 1 or > 256)
            throw new ArgumentOutOfRangeException(null, "Номер расы — от 1");
        var r = (byte[])record.Clone();
        r[93] = (byte)(raceId - 1);
        return r;
    }

    /// <summary>The look of a record; null when it is too short or not a character record.</summary>
    public static CharacterLook? Read(byte[] r)
    {
        if (r.Length < 140 || !CharacterRecord.IsValid(r))
            return null;
        int worn = CharacterRecord.WornCount(r);
        int at90 = CharacterRecord.WornAt + 8 * worn;
        if (worn < 0 || worn > 256 || at90 + 28 > r.Length)
            return null;
        uint f54 = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(92));
        return new CharacterLook(
            RaceId: (int)((f54 >> 8) & 0xFF) + 1,
            Female: (f54 & 1) != 0,
            Tone: BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(56)),
            Shade: BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(58)),
            F38: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(52))),
            F90: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(at90))),
            Seed: BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(at90 + 24)))
        {
            Build = BodyBuild.Read(r) ?? BodyBuild.Plain,
            Hair = HairLook.Read(r) ?? HairLook.None,
        };
    }

    /// <summary>The kit's plain look for a new human (middle colour, no decay).</summary>
    public static CharacterLook Plain { get; } = new(1, false, 0x8000, 0x8000, 0, 0, 1);

    /// <summary>Decomp as the game sets it for this race (0 — fresh skin).</summary>
    public float DecompFor(RaceInfo? race) => race?.CanDecompose == true && (F90 > 0 || F38 > 0) ? F90 : 0;

    /// <summary>Female textures: only for races with two sexes.</summary>
    public bool FemaleFor(RaceInfo? race) => Female && race?.HasSexes == true;

    /// <summary>The skin colour the game passes to its skin shaders (SknCol / SCol).</summary>
    public Vector3 SkinColour => SkinTone.Colour(Tone / 65535f, Shade / 65535f);

    /// <summary>
    /// UVOfs: two draws of the game's generator (s = s·0x8088405 + 1, value s / 2³²) minus 0.5 (FUN_100017670).
    /// The game draws a random seed when +0xb8 is 0; the kit then uses 1.
    /// </summary>
    public Vector2 UvOffset
    {
        get
        {
            uint s = Seed == 0 ? 1u : Seed;
            s = unchecked(s * 0x8088405u + 1);
            float x = (float)(s * 2.3283064365386963E-10) - 0.5f;
            s = unchecked(s * 0x8088405u + 1);
            float y = (float)(s * 2.3283064365386963E-10) - 0.5f;
            return new Vector2(x, y);
        }
    }

    private static float Clamp01(float v) => float.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1);
}

/// <summary>
/// The game's skin colour (FUN_1002926a0 with the table FUN_100293000 builds at start) [VERIFIED: code + constants]:
/// a 3×3 table of HSV colours → RGB → linear; (tone, shade) pick a point between four of them (×2, the cell index is
/// whether the value went over 1); divided by the base texture's own colour (0.8, 0.651, 0.573 in sRGB, made linear),
/// × 0.6, back to sRGB, × 1.4. The skin texture is multiplied by it.
/// </summary>
public static class SkinTone
{
    // DAT_1002f1570: rows by shade, columns by tone; (h, s, v)
    private static readonly float[] Hsv =
    [
        0.082f, 0.35f, 0.35f, 0.075f, 0.28f, 0.38f, 0.055f, 0.15f, 0.38f,
        0.08f, 0.35f, 0.28f, 0.062f, 0.3f, 0.33f, 0.055f, 0.3f, 0.38f,
        0.065f, 0.35f, 0.21f, 0.055f, 0.38f, 0.28f, 0.062f, 0.38f, 0.34f,
    ];

    private static readonly Vector3[] Grid = BuildGrid();
    private static readonly Vector3 Base = Linear(new Vector3(0.8f, 0.6509804f, 0.57254905f));

    private static Vector3[] BuildGrid()
    {
        var g = new Vector3[9];
        for (int i = 0; i < 9; i++)
            g[i] = Linear(HsvToRgb(Hsv[3 * i], Hsv[3 * i + 1], Hsv[3 * i + 2]));
        return g;
    }

    /// <summary>SknCol for tone, shade in 0…1 (the record's u16 / 65535).</summary>
    public static Vector3 Colour(float tone, float shade)
    {
        float a = Math.Clamp(tone, 0, 1) * 2, b = Math.Clamp(shade, 0, 1) * 2;
        int col = 0, row = 0;
        if (a > 1) { a -= 1; col = 1; }
        if (b > 1) { b -= 1; row = 1; }
        var top = Vector3.Lerp(Grid[row * 3 + col], Grid[row * 3 + col + 1], a);
        var bottom = Vector3.Lerp(Grid[(row + 1) * 3 + col], Grid[(row + 1) * 3 + col + 1], a);
        var c = Vector3.Lerp(top, bottom, b) / Base * 0.6f;
        return Encode(c) * 1.4f;
    }

    /// <summary>The game's HSV → RGB (FUN_10026a1e0), h in turns.</summary>
    public static Vector3 HsvToRgb(float h, float s, float v)
    {
        if (s == 0)
            return new Vector3(v);
        float x = h * 6;
        int i = (int)MathF.Floor(x);
        float f = x - i;
        float p = (1 - s) * v, q = (1 - s * f) * v, t = (1 - (1 - f) * s) * v;
        return i switch
        {
            1 => new Vector3(q, v, p),
            2 => new Vector3(p, v, t),
            3 => new Vector3(p, q, v),
            4 => new Vector3(t, p, v),
            5 => new Vector3(v, p, q),
            _ => new Vector3(v, t, p),
        };
    }

    public static float Linear(float c) => c > 0.04045f ? MathF.Pow((c + 0.055f) / 1.055f, 2.4f) : c / 12.92f;
    public static float Encode(float c) => c > 0.0031308f ? 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f : c * 12.92f;
    public static Vector3 Linear(Vector3 c) => new(Linear(c.X), Linear(c.Y), Linear(c.Z));
    public static Vector3 Encode(Vector3 c) => new(Encode(c.X), Encode(c.Y), Encode(c.Z));
}
