using System.Diagnostics;
using System.Text.RegularExpressions;
using Eck.Core.Diagnostics;
using Eck.Core.Game;
using Microsoft.Win32;

namespace Eck.Core.Export;

/// <summary>
/// Blender on this computer (0.9.58): found where it is usually put — the folder the user chose, what opens .blend files, Steam, Program Files — and started with a
/// model of the kit's in it. The kit never changes Blender or its settings: a file is opened in a new window, or read in the background.
/// </summary>
public static class BlenderApp
{
    public const string Exe = "blender.exe";

    /// <summary>The blender.exe the user showed (or its folder); null — the kit looks for it itself.</summary>
    public static string? Chosen { get; set; }

    /// <summary>blender.exe; null — none found.</summary>
    public static string? Find()
    {
        foreach (var c in Candidates(Chosen))
            if (c is { Length: > 0 } && File.Exists(c))
                return Path.GetFullPath(c);
        return null;
    }

    private static IEnumerable<string?> Candidates(string? chosen)
    {
        if (chosen is { Length: > 0 })
            yield return Directory.Exists(chosen) ? Path.Combine(chosen, Exe) : chosen;
        yield return Registered();
        foreach (var lib in SteamLocator.SteamLibraries())
            yield return Path.Combine(lib, "steamapps", "common", "Blender", Exe);
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var dir = Path.Combine(Environment.GetFolderPath(root), "Blender Foundation");
            if (Directory.Exists(dir))
                // «Blender 5.2» after «Blender 4.5»: the newest first
                foreach (var d in Directory.EnumerateDirectories(dir).OrderByDescending(d => Version(Path.GetFileName(d))))
                    yield return Path.Combine(d, Exe);
        }
    }

    private static double Version(string name) =>
        Regex.Match(name, @"\d+(\.\d+)?") is { Success: true } m && double.TryParse(m.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;

    /// <summary>What Windows opens .blend files with.</summary>
    private static string? Registered()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey(@"blendfile\shell\open\command");
            if (key?.GetValue(null) is not string command || Regex.Match(command, "^\\s*\"?([^\"]+?\\.exe)", RegexOptions.IgnoreCase) is not { Success: true } m)
                return null;
            // the launcher hides the console; the program itself is next to it
            var exe = m.Groups[1].Value;
            var program = Path.Combine(Path.GetDirectoryName(exe) ?? "", Exe);
            return File.Exists(program) ? program : exe;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    // the start scene's own things go out of the way; the model is shown whole, with its materials
    private const string OpenScript = """
        import bpy, sys
        path = sys.argv[sys.argv.index("--") + 1]
        for o in list(bpy.data.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        bpy.ops.import_scene.gltf(filepath=path)
        def show():
            for w in bpy.context.window_manager.windows:
                for a in w.screen.areas:
                    if a.type != 'VIEW_3D':
                        continue
                    a.spaces.active.shading.type = 'MATERIAL'
                    a.spaces.active.clip_end = 1000
                    for r in a.regions:
                        if r.type == 'WINDOW':
                            with bpy.context.temp_override(window=w, area=a, region=r):
                                bpy.ops.view3d.view_all()
            return None
        if not bpy.app.background:
            bpy.app.timers.register(show, first_interval=0.4)
        """;

    private const string ToGlbScript = """
        import bpy, sys
        out = sys.argv[sys.argv.index("--") + 1]
        bpy.ops.export_scene.gltf(filepath=out, export_format='GLB', export_yup=True, export_apply=True, export_animations=False)
        """;

    private static string Script(string name, string text)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ExanimaCreationKit");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name);
        File.WriteAllText(file, text);
        return file;
    }

    private static ProcessStartInfo Start(string exe, params string[] args)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var a in args)
            start.ArgumentList.Add(a);
        return start;
    }

    /// <summary>Opens a GLB in a new Blender window.</summary>
    public static Process? Open(string exe, string glb)
    {
        Log.Info("export", $"Открываю в Блендере: {glb} ({exe})");
        return Process.Start(Start(exe, "--python", Script("open_model.py", OpenScript), "--", glb));
    }

    /// <summary>
    /// A model file of another program as the kit's readers take it: a .blend becomes a GLB of the same name in a temporary folder, any other file stays what it is.
    /// The folder goes with the returned object.
    /// </summary>
    public sealed class Ready : IDisposable
    {
        private readonly string? _dir;

        public Ready(string file)
        {
            File = file;
            if (!Path.GetExtension(file).Equals(".blend", StringComparison.OrdinalIgnoreCase))
                return;
            var exe = Find() ?? throw new InvalidDataException("Файл .blend читает сам Blender, а его на этом компьютере не нашлось. Сохраните модель из Blender как GLB: File → Export → glTF 2.0");
            _dir = Path.Combine(Path.GetTempPath(), "ExanimaCreationKit", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            File = Path.Combine(_dir, Path.GetFileNameWithoutExtension(file) + ".glb");
            ToGlb(exe, Path.GetFullPath(file), File);
        }

        public string File { get; }

        public void Dispose()
        {
            try
            {
                if (_dir != null)
                    Directory.Delete(_dir, recursive: true);
            }
            catch (IOException)
            {
                // the next run's temporary files are other ones
            }
        }
    }

    /// <summary>A .blend as a GLB: Blender reads and writes it in the background, with its own settings left alone. Throws when it could not.</summary>
    public static void ToGlb(string exe, string blend, string glb, TimeSpan? wait = null)
    {
        Run(exe, blend, "to_glb.py", ToGlbScript, glb, wait, glb);
    }

    /// <summary>
    /// Runs a script in Blender's background, over a .blend or over nothing: with Blender's own settings and add-ons left alone, and without the scripts the file may have in
    /// it. <paramref name="made"/> — the file it has to write; throws when it did not.
    /// </summary>
    public static void Run(string exe, string? blend, string name, string script, string made, TimeSpan? wait, params string[] args)
    {
        if (File.Exists(made))
            File.Delete(made);
        var start = Start(exe, [.. new[] { "--background", "--factory-startup", "--disable-autoexec" }, .. blend == null ? [] : new[] { blend }, "--python-exit-code", "3", "--python", Script(name, script), "--", .. args]);
        start.CreateNoWindow = true;
        string file = Path.GetFileName(blend ?? args.FirstOrDefault() ?? made);
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        using var p = Process.Start(start) ?? throw new IOException("Блендер не запустился");
        var said = p.StandardOutput.ReadToEndAsync();
        var wrong = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(wait ?? TimeSpan.FromMinutes(3)))
        {
            p.Kill(entireProcessTree: true);
            throw new IOException($"Блендер не ответил вовремя: {file}");
        }
        if (p.ExitCode != 0 || !File.Exists(made))
        {
            Log.Warn("export", $"Блендер ({p.ExitCode}): {string.Join(' ', (wrong.Result + said.Result).Split('\n').TakeLast(6)).Trim()}");
            throw new InvalidDataException((wrong.Result + said.Result) switch
            {
                var t when t.Contains("ECK: no armature") => $"в файле {file} нет скелета",
                var t when t.Contains("ECK: no movement") => $"в файле {file} нет движения",
                _ => $"Блендер не прочитал {file} (подробности в журнале)",
            });
        }
    }
}
