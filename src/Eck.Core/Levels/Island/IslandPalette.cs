using System.Buffers.Binary;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Formats.Rft;

namespace Eck.Core.Levels.Island;

/// <summary>
/// The set of grounds the island is painted with (0.9.75, the user's point 59). The richest set of the game, UWB6G, has streets, tiles, fields and a forest floor, but no sand: its «Mat Sand» and «Mat Surf»
/// name pictures the game has not (Trn_RiPb_A01D, TrnSn01D — such ground is dead white in the game) [VERIFIED: in the game, 24.12.2026]. The one sand there is, Trn_SandA01D, only the set «seaside» names, which
/// has none of the others. So the island has a set of its own: UWB6G with that sand in both places, dry and wet. It is put together out of the user's own game when a level needs it and goes beside the level.
/// <para>
/// Its brushes are mended too: those that ask for the second input («Surf», and through it «Beach Flat») choose by a table the game sets aside (DAT_10052d6b0, 244 × 241 numbers) and never fills; the rubbish in
/// it makes the sums of their materials no numbers, the materials fall out of the block and the ground is black there (FUN_1001ada20) [VERIFIED: the sums read in the running game, 24.12.2026].
/// </para>
/// </summary>
public static class IslandPalette
{
    public const string Name = "ECKIsle";
    private const string Package = "Resource.rpk", From = "uwb6g.ftb", Sand = "seaside.ftb";
    private const int First = 0x94, Size = 0xE8, ColourAt = 0x8C, ShineAt = 0x9C, TileAt = 0x74, MaskAt = 0x44, LastAt = 0x64;

    public static AssetPath Target => new(Package, Name.ToLowerInvariant() + ".ftb");

    public static bool Is(string? palette) => Name.Equals(palette, StringComparison.OrdinalIgnoreCase);

    public static byte[] File(GameData game)
    {
        var data = game.Read(new AssetPath(Package, From));
        var sand = game.Read(new AssetPath(Package, Sand));
        int source = Material(sand, "Mat Sand");
        // the title of a set stands at +8
        Put(data.AsSpan(8, 16), Name);
        foreach (var (name, r, g, b, shine) in new[] { ("Mat Sand", 0.485f, 0.495f, 0.525f, 0.1f), ("Mat Surf", 0.36f, 0.375f, 0.41f, 0.1f) })
        {
            int at = Material(data, name);
            var record = data.AsSpan(at, Size);
            sand.AsSpan(source, Size).CopyTo(record);
            Put(record[..16], name);
            // the sand has no mask of its own and no last picture, and what is laid without them among stones shines white: those of the earth
            Put(record.Slice(MaskAt, 16), "Trn_ErthA01M");
            Put(record.Slice(LastAt, 16), "Trn_ErthA01B");
            BinaryPrimitives.WriteSingleLittleEndian(record[TileAt..], 3);
            BinaryPrimitives.WriteSingleLittleEndian(record[ColourAt..], r);
            BinaryPrimitives.WriteSingleLittleEndian(record[(ColourAt + 4)..], g);
            BinaryPrimitives.WriteSingleLittleEndian(record[(ColourAt + 8)..], b);
            BinaryPrimitives.WriteSingleLittleEndian(record[ShineAt..], shine);
        }
        // the stones and the earth are as bright as cellars need them: under the sun they would be white
        foreach (var (name, dim) in new[] { ("Mat Pvmnt", 0.76f), ("Mat Stones", 0.8f), ("Mat Earth", 0.84f), ("Mat Dirt", 0.84f), ("Mat PvmnB", 0.84f), ("Mat Pvmna", 0.84f) })
        {
            var record = data.AsSpan(Material(data, name), Size);
            for (int k = 0; k < 3; k++)
                BinaryPrimitives.WriteSingleLittleEndian(record[(ColourAt + 4 * k)..], BinaryPrimitives.ReadSingleLittleEndian(record[(ColourAt + 4 * k)..]) * dim);
        }
        // the brushes stand after the materials: a name, marks, the input, the two it chooses from, where it begins and where it ends
        int at0 = First + BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(First - 4)) * Size;
        for (int i = 0, n = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at0)); i < n; i++)
        {
            var brush = data.AsSpan(at0 + 4 + i * BrushSize, BrushSize);
            string name = RftFile.Name(brush[..16]);
            if (BinaryPrimitives.ReadInt32LittleEndian(brush[InputAt..]) == EmptyInput)
                BinaryPrimitives.WriteInt32LittleEndian(brush[InputAt..], NoiseInput);
            // sand with a few stones, not stones with a little sand; and no wet patches high on the beach
            if (name.Equals("StonesSand", StringComparison.OrdinalIgnoreCase))
                BinaryPrimitives.WriteSingleLittleEndian(brush[HighAt..], 2.6f);
            else if (name.Equals("Surf", StringComparison.OrdinalIgnoreCase))
                Put(brush.Slice(SecondAt, 16), "Mat Sand");
        }
        return data;
    }

    private const int BrushSize = 0x40, InputAt = 0x14, SecondAt = 0x28, HighAt = 0x3C, EmptyInput = 2, NoiseInput = 4;

    private static int Material(byte[] file, string name)
    {
        int count = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(First - 4));
        for (int i = 0; i < count; i++)
            if (RftFile.Name(file.AsSpan(First + i * Size, 16)).Equals(name, StringComparison.OrdinalIgnoreCase))
                return First + i * Size;
        throw new InvalidDataException($"В палитре земли нет материала «{name}»");
    }

    private static void Put(Span<byte> to, string name)
    {
        to.Clear();
        Encoding.ASCII.GetBytes(name).CopyTo(to);
    }
}
