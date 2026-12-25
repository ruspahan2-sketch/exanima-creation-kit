using System.Buffers.Binary;

namespace Eck.Core.Assets;

/// <summary>
/// Address of a game resource: package file + entry (+ entry inside a nested package).
/// Text form: <c>Objlib.rpk/apothshelf01</c>, <c>Resource.rpk/common.rml/_black</c>.
/// </summary>
public readonly record struct AssetPath(string Package, string Entry, string? Inner = null)
{
    public string Name => Inner ?? Entry;

    public override string ToString() => Inner == null ? $"{Package}/{Entry}" : $"{Package}/{Entry}/{Inner}";

    public static AssetPath Parse(string text)
    {
        if (!TryParse(text, out var path))
            throw new FormatException($"Неверный путь ресурса «{text}» (нужно «Пакет.rpk/запись»)");
        return path;
    }

    public static bool TryParse(string? text, out AssetPath path)
    {
        path = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var parts = text.Replace('\\', '/').Split('/', 3);
        if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0)
            return false;
        var pkg = parts[0].EndsWith(".rpk", StringComparison.OrdinalIgnoreCase) ? parts[0] : parts[0] + ".rpk";
        path = new AssetPath(pkg, parts[1], parts.Length == 3 && parts[2].Length > 0 ? parts[2] : null);
        return true;
    }

    public string PackageStem => Path.GetFileNameWithoutExtension(Package);
}

public enum AssetKind
{
    Unknown,
    Package,
    Model,
    Texture,
    Dds,
    Sound,
    Material,
    Database,
    Factory,
    Powers,
    Terrain,
    Ftb,
    Animation,
    Shaders,
    Manual,
    /// <summary>Speakers and their lines (Resource.rpk/narrator.rcd: Narrator, Player, Corlian…).</summary>
    Dialogue,
}

/// <summary>Resource type by package/extension (no reading) or by the first bytes.</summary>
public static class AssetKinds
{
    private static readonly Dictionary<string, AssetKind> PackageDefaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Apparel"] = AssetKind.Texture,
        ["ComponentTex"] = AssetKind.Texture,
        ["Emblems"] = AssetKind.Texture,
        ["Textures"] = AssetKind.Texture,
        ["Characters"] = AssetKind.Model,
        ["CharExt"] = AssetKind.Model,
        ["Components"] = AssetKind.Model,
        ["Objects"] = AssetKind.Model,
        ["Objlib"] = AssetKind.Model,
        ["EckModels"] = AssetKind.Model,
        ["EckTextures"] = AssetKind.Texture,
        ["Sound"] = AssetKind.Sound,
        ["Factories"] = AssetKind.Factory,
    };

    private static readonly Dictionary<string, AssetKind> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".rfc"] = AssetKind.Model,
        [".rfi"] = AssetKind.Texture,
        [".dds"] = AssetKind.Dds,
        [".wav"] = AssetKind.Sound,
        [".rml"] = AssetKind.Package,
        [".rpk"] = AssetKind.Package,
        [".fds"] = AssetKind.Manual,
        [".flb"] = AssetKind.Shaders,
        [".rdb"] = AssetKind.Database,
        [".pwr"] = AssetKind.Powers,
        [".rft"] = AssetKind.Terrain,
        [".ftb"] = AssetKind.Ftb,
        [".rsq"] = AssetKind.Animation,
        [".rcd"] = AssetKind.Dialogue,
    };

    /// <summary>Fast guess without reading data (used to fill the resource tree).</summary>
    public static AssetKind Guess(AssetPath path, bool insideMaterialLibrary = false)
    {
        if (insideMaterialLibrary)
            return AssetKind.Material;
        var ext = Path.GetExtension(path.Name);
        if (ext.Length > 0 && Extensions.TryGetValue(ext, out var k))
            return k;
        return PackageDefaults.GetValueOrDefault(path.PackageStem, AssetKind.Unknown);
    }

    /// <summary>Precise type from the first bytes (falls back to <paramref name="guess"/>).</summary>
    public static AssetKind Detect(ReadOnlySpan<byte> head, AssetKind guess = AssetKind.Unknown)
    {
        if (head.Length < 4)
            return guess;
        uint u = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (u == 0xAFBF0C01)
            return guess is AssetKind.Manual or AssetKind.Shaders ? guess : AssetKind.Package;
        if ((u & 0xFFFF) == 0xAFCF)
            return AssetKind.Model;
        if (u == 0x1D2D3DC6)
            return AssetKind.Texture;
        if (head[..4].SequenceEqual("RIFF"u8))
            return AssetKind.Sound;
        if (head[..4].SequenceEqual("DDS "u8))
            return AssetKind.Dds;
        if (u == 0xAFCE01CE)
            return AssetKind.Powers;
        if ((u & 0xFFFFFF00) == 0xAFCE0F00)
            return AssetKind.Factory;
        if (u == 0x3EEFAD01)
            return AssetKind.Terrain;
        if ((u & 0xFFFFFF00) == 0x3EEFBD00)
            return AssetKind.Ftb;
        if (u == 0xAFBF0C02 || (u & 0xFFFF0000) == 0xDBAC0000 || (u & 0xFFFF00) == 0x0DCB00 || (u & 0xFFFF00) == 0x0DAE00)
            return AssetKind.Database;
        return guess;
    }

    public static string Describe(AssetKind kind) => kind switch
    {
        AssetKind.Package => "Пакет (RPK)",
        AssetKind.Model => "Модель (RFC)",
        AssetKind.Texture => "Текстура (RFI)",
        AssetKind.Dds => "Текстура (DDS)",
        AssetKind.Sound => "Звук (WAV)",
        AssetKind.Material => "Материал",
        AssetKind.Database => "База данных (RDB)",
        AssetKind.Factory => "Фабрика предмета",
        AssetKind.Powers => "Силы (PWR)",
        AssetKind.Terrain => "Ландшафт (RFT)",
        AssetKind.Ftb => "Таблица FTB",
        AssetKind.Animation => "Анимации (RSQ)",
        AssetKind.Shaders => "Шейдеры (FLB)",
        AssetKind.Manual => "Страницы руководства (FDS)",
        AssetKind.Dialogue => "Реплики (RCD)",
        _ => "Неизвестно",
    };

    /// <summary>File extension used when extracting the raw entry.</summary>
    public static string RawExtension(AssetKind kind) => kind switch
    {
        AssetKind.Package => ".rpk",
        AssetKind.Model => ".rfc",
        AssetKind.Texture => ".rfi",
        AssetKind.Dds => ".dds",
        AssetKind.Sound => ".wav",
        AssetKind.Material => ".mat",
        AssetKind.Database => ".rdb",
        AssetKind.Factory => ".fac",
        AssetKind.Powers => ".pwr",
        AssetKind.Terrain => ".rft",
        AssetKind.Ftb => ".ftb",
        AssetKind.Animation => ".rsq",
        AssetKind.Shaders => ".flb",
        AssetKind.Manual => ".fds",
        AssetKind.Dialogue => ".rcd",
        _ => ".bin",
    };
}
