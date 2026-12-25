using Eck.Core.Formats.Rfi;
using Eck.Core.Formats.Rpk;
using Eck.Core.IO;

namespace Eck.Core.Fonts;

/// <summary>
/// Where the game keeps its text font: five A8 atlases of 16 × 16 cells embedded in Exanima.exe (8 × 16 up to 32 × 64
/// pixel cells; the game picks one by the window size) and <c>fontbase24r.rfi</c> in Resource.rpk. The 8 × 16 one is the
/// pixel design itself; the larger ones are its enlargements.
/// </summary>
public static class GameFontSource
{
    /// <summary>Textures embedded in an exe (signature of .rfi), in file order; ones that do not parse are skipped.</summary>
    public static List<(int Offset, RfiTexture Texture)> EmbeddedTextures(ReadOnlySpan<byte> exe)
    {
        var found = new List<(int, RfiTexture)>();
        for (int i = 0; i + RfiHeader.Size <= exe.Length; i++)
        {
            if (exe[i] != 0xC6 || exe[i + 1] != 0x3D || exe[i + 2] != 0x2D || exe[i + 3] != 0x1D)
                continue;
            try
            {
                found.Add((i, RfiTexture.Parse(exe[i..])));
            }
            catch (EckFormatException)
            {
            }
        }
        return found;
    }

    /// <summary>The smallest font atlas of the exe (cells of at least 8 × 16), or null.</summary>
    public static PixelFont? FromExe(string exePath)
    {
        if (!File.Exists(exePath))
            return null;
        var atlases = EmbeddedTextures(File.ReadAllBytes(exePath))
            .Select(t => t.Texture)
            .Where(t => t.Format == RfiPixelFormat.A8 && t.Height == t.Width * 2 && t.Width >= 128)
            .OrderBy(t => t.Width)
            .ToList();
        foreach (var tex in atlases)
        {
            try
            {
                return PixelFont.FromTexture(tex);
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }

    /// <summary><c>fontbase24r.rfi</c> of a Resource.rpk, or null.</summary>
    public static PixelFont? FromResource(string resourceRpk)
    {
        if (!File.Exists(resourceRpk))
            return null;
        using var rpk = RpkArchive.Open(resourceRpk);
        if (rpk.Find("fontbase24r.rfi") is not { } entry)
            return null;
        try
        {
            return PixelFont.FromTexture(RfiTexture.Parse(rpk.Read(entry)));
        }
        catch (Exception e) when (e is ArgumentException or EckFormatException)
        {
            return null;
        }
    }

    /// <summary>The font of a game folder (its exe first, then Resource.rpk), or null.</summary>
    public static PixelFont? FromGameFolder(string folder) =>
        FromExe(Path.Combine(folder, "Exanima.exe")) ?? FromResource(Path.Combine(folder, "Resource.rpk"));
}
