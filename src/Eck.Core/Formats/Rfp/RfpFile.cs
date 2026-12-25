using Eck.Core.IO;

namespace Eck.Core.Formats.Rfp;

/// <summary>
/// Project file of the engine (Exanima.rfp, magic 0xAFDFBD10):
/// <c>u32 magic, u32 0, name[16], str s1, str resource_dir, u32 n + str object_libs[n],
/// u32 n + str texture_libs[n], u32 n + str material_libs[n]</c>; str = u32 length + Latin-1.
/// Library paths without ':' are relative to the game folder; "Resource\x.rml" points inside Resource.rpk.
/// </summary>
public sealed class RfpFile
{
    public const uint Magic = 0xAFDFBD10;

    public uint Reserved { get; set; }
    public Name16 Name { get; set; } = Name16.From("Exanima");
    public string Text1 { get; set; } = "";
    public string ResourceDir { get; set; } = "Resource";
    public List<string> ObjectLibraries { get; } = new();
    public List<string> TextureLibraries { get; } = new();
    public List<string> MaterialLibraries { get; } = new();
    /// <summary>Bytes after the known fields (none in 0.9.5.2g); kept for an exact round trip.</summary>
    public byte[] Tail { get; set; } = [];

    public static RfpFile Parse(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        uint magic = r.U32();
        if (magic != Magic)
            throw new EckFormatException($"Не файл проекта RFP (сигнатура {magic:X8})", 0);
        var f = new RfpFile { Reserved = r.U32(), Name = r.Name16(), Text1 = r.LengthString(), ResourceDir = r.LengthString() };
        ReadList(ref r, f.ObjectLibraries, "библиотек объектов");
        ReadList(ref r, f.TextureLibraries, "библиотек текстур");
        ReadList(ref r, f.MaterialLibraries, "библиотек материалов");
        f.Tail = r.Bytes(r.Remaining).ToArray();
        return f;
    }

    public byte[] ToBytes()
    {
        var w = new ByteWriter(256);
        w.U32(Magic);
        w.U32(Reserved);
        w.Name16(Name);
        w.LengthString(Text1);
        w.LengthString(ResourceDir);
        foreach (var list in new[] { ObjectLibraries, TextureLibraries, MaterialLibraries })
        {
            w.U32((uint)list.Count);
            foreach (var s in list)
                w.LengthString(s);
        }
        w.Bytes(Tail);
        return w.ToArray();
    }

    private static void ReadList(ref SpanReader r, List<string> dst, string what)
    {
        int n = r.Count(r.U32(), 4, "число " + what);
        for (int i = 0; i < n; i++)
            dst.Add(r.LengthString());
    }
}
