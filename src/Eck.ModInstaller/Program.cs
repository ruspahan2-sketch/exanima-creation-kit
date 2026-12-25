using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Eck.Core.Diagnostics;

namespace Eck.Installer;

/// <summary>
/// «Установщик модов Exanima»: the player's side of the kit's mods. Mod files can be given on the command line (a file
/// dropped onto the exe) or added in the window. "--selftest &lt;folder&gt;" checks the window off-screen and exits.
/// <para>A copy of it lies beside the mods of every copy of the game (<c>Mods\</c>): the game's menu «Моды» calls it (<see cref="CopyJob"/>) — "--list &lt;copy&gt;" and
/// "--apply &lt;copy&gt; [--ready &lt;event&gt;] [--wait &lt;pid&gt;] [--run] [--quiet]", each with "--language ru|en".</para>
/// </summary>
internal static class Program
{
    public static string? SelfTestDir { get; private set; }
    public static List<string> Files { get; } = new();

    /// <summary>The game of a copy has called: this is to be done, and no window of the installer is shown.</summary>
    public static CopyJob? Job { get; private set; }

    /// <summary>Folder of the installer's log (per user; the self-test uses its own).</summary>
    public static string DataDir { get; private set; } = "";

    [STAThread]
    public static int Main(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--selftest" && i + 1 < args.Length)
                SelfTestDir = Path.GetFullPath(args[++i]);
            else if (args[i] is "--list" or "--apply")
            {
                Job = CopyJob.Parse(args[i..]);
                if (Job == null)
                    return 2;
                break;
            }
            else if (File.Exists(args[i]))
                Files.Add(Path.GetFullPath(args[i]));
        }
        DataDir = SelfTestDir != null
            ? Path.Combine(SelfTestDir, "userdata")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Exanima Mod Installer");
        try
        {
            Log.OpenFile(Path.Combine(DataDir, "logs"), "installer");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // no log file: the window still works
        }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("app", "Необработанная ошибка", e.ExceptionObject as Exception);
        if (Job != null)
            Eck.Core.Language.Tongue.Speak(Job.English);
        try
        {
            if (Job != null)
            {
                if (Job.Begin() is { } code)
                    return code;
                if (!Job.Shown)
                    return Job.Build(null);
            }
            return AppBuilder.Configure<InstallerApp>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Log.Error("app", "Установщик упал при запуске", ex);
            return 1;
        }
        finally
        {
            Log.CloseFile();
        }
    }
}

public sealed class InstallerApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Eck.Editor.App.Speaking.Install();
            if (Program.Job is { } job)
            {
                var a = new ApplyWindow(job);
                desktop.MainWindow = a;
                a.Done += code => desktop.Shutdown(code);
                base.OnFrameworkInitializationCompleted();
                return;
            }
            Eck.Core.Language.Tongue.Speak(Program.SelfTestDir == null && InstallerWindow.EnglishChosen());
            var w = new InstallerWindow(Program.Files);
            desktop.MainWindow = w;
            if (Program.SelfTestDir != null)
            {
                w.ShowActivated = false;
                w.ShowInTaskbar = false;
                w.WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.Manual;
                w.Position = new PixelPoint(Eck.Editor.App.OffScreen.Far, Eck.Editor.App.OffScreen.Far);
                Eck.Editor.App.OffScreen.Keep(w);
                w.Opened += async (_, _) =>
                {
                    int code = await new InstallerSelfTest(w, Program.SelfTestDir).Run();
                    desktop.Shutdown(code);
                };
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
