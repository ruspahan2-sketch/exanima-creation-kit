using Avalonia;
using Eck.Core.Diagnostics;

namespace Eck.Editor.App;

internal static class Program
{
    /// <summary>Set by "--eck-selftest &lt;folder&gt;": the editor checks itself off-screen and exits.</summary>
    public static string? SelfTestDir { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // a plain space between thousands: the game's font has no no-break space ("17 870", not "17□870")
        Eck.Core.IO.KitCulture.Use();
        int i = Array.IndexOf(args, "--eck-selftest");
        if (i >= 0 && i + 1 < args.Length)
            SelfTestDir = Path.GetFullPath(args[i + 1]);
        AppPaths.Init(SelfTestDir != null ? Path.Combine(SelfTestDir, "userdata") : null);
        if (SelfTestDir != null)
            SelfTest.SeedPlugins(AppPaths.DataDir);
        Log.OpenFile(AppPaths.LogDir, "editor");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("app", "Необработанная ошибка", e.ExceptionObject as Exception);
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Log.Error("app", "Редактор упал при запуске", ex);
            return 1;
        }
        finally
        {
            Log.CloseFile();
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<EditorApp>()
        .UsePlatformDetect()
        .With(new Win32PlatformOptions
        {
            // ANGLE (OpenGL ES over Direct3D 11) first: it works on every Windows GPU; desktop OpenGL as the fallback
            RenderingMode = [Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl, Win32RenderingMode.Software],
        })
        .LogToTrace();
}
