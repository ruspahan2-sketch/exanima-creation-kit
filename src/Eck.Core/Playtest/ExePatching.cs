using Eck.Core.Diagnostics;
using Eck.Core.Powers;

namespace Eck.Core.Playtest;

/// <summary>
/// Changes of a copy's own Exanima.exe beyond the quick start (the project's power costs, the mended errors of the game,
/// <see cref="GameFixes"/>): build V 0.9.5.2g only (also after the quick start changed it), every original byte checked
/// first, all or none, written as a new file in place of the copy's exe. Only in a folder the kit made — a test copy or a
/// player's copy with mods; the game's own exe is never touched (refused by path).
/// </summary>
public static class ExePatching
{
    /// <summary>Why the patches cannot be made, null when they can.</summary>
    public static string? Check(byte[] exe, IReadOnlyList<ExePatch> patches)
    {
        foreach (var p in patches)
        {
            if (p.Offset < 0 || p.Offset + p.Original.Length > exe.Length || p.Original.Length != p.Patched.Length)
                return $"Правка {p.Id} выходит за файл";
            var here = exe.AsSpan((int)p.Offset, p.Original.Length);
            if (!here.SequenceEqual(p.Original) && !here.SequenceEqual(p.Patched))
                return $"В Exanima.exe на месте правки {p.Id} не те байты — правки не делаются";
        }
        // the build is checked with these patches put back (a copy the kit already changed is still the build)
        var original = exe;
        foreach (var p in patches.Where(p => exe.AsSpan((int)p.Offset, p.Patched.Length).SequenceEqual(p.Patched) && !p.Patched.AsSpan().SequenceEqual(p.Original)))
        {
            if (ReferenceEquals(original, exe))
                original = (byte[])exe.Clone();
            p.Original.CopyTo(original, p.Offset);
        }
        if (!PowerCatalog.IsKnownBuild(original))
            return "Правки exe сделаны для сборки V 0.9.5.2g, а у этой копии игры другой Exanima.exe";
        return null;
    }

    /// <summary>Patches the copy's exe at <paramref name="exePath"/>; null when done, else why nothing was changed.</summary>
    public static string? Apply(string exePath, IReadOnlyList<ExePatch> patches)
    {
        if (patches.Count == 0)
            return null;
        var folder = Path.GetDirectoryName(Path.GetFullPath(exePath))!;
        if (!File.Exists(Path.Combine(folder, PlaytestBuilder.MarkerFile)) && !File.Exists(Path.Combine(folder, Mods.ModInstaller.MarkerFile)))
            return "Exanima.exe меняется только в копии игры, которую собрал комплект";
        var exe = File.ReadAllBytes(exePath);
        if (Check(exe, patches) is { } why)
            return why;
        foreach (var p in patches)
            p.Patched.CopyTo(exe, p.Offset);
        var tmp = exePath + ".eck-tmp";
        File.WriteAllBytes(tmp, exe);
        IO.SafeFiles.Patiently(() => File.Move(tmp, exePath, overwrite: true));
        Log.Info("playtest", $"Exanima.exe копии: сделано правок {patches.Count} ({string.Join("; ", patches.Select(p => p.What))})");
        return null;
    }
}
