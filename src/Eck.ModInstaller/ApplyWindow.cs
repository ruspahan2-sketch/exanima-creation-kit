using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Eck.Installer;

/// <summary>The small window while the copy is built anew: the game has closed, and it comes back by itself.</summary>
public sealed class ApplyWindow : Window
{
    private readonly TextBlock _step = new() { FontSize = 13, Foreground = Brushes.Gainsboro, TextWrapping = TextWrapping.Wrap };

    /// <summary>The code the program ends with.</summary>
    public event Action<int>? Done;

    /// <param name="job">Null — the window only, for the self-test.</param>
    public ApplyWindow(CopyJob? job)
    {
        Title = "Exanima: моды";
        using (var icon = AssetLoader.Open(new Uri("avares://ExanimaModInstaller/Assets/icon.ico")))
            Icon = new WindowIcon(icon);
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1D, 0x1C));
        Content = new StackPanel
        {
            Margin = new Thickness(20, 18),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Собираю игру с выбранными модами", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xA8, 0x4A)) },
                _step,
                new ProgressBar { IsIndeterminate = true, Height = 6, MinWidth = 0 },
                new TextBlock { Text = "Игра откроется сама. Сохранения не меняются.", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x96, 0x90)), TextWrapping = TextWrapping.Wrap },
            },
        };
        if (job == null)
        {
            _step.Text = "Собираю Resource.rpk…";
            return;
        }
        bool busy = true;
        // (closed in the middle it would leave the work half done: it goes when it is ready)
        Closing += (_, e) => e.Cancel = busy;
        Opened += async (_, _) =>
        {
            var progress = new Progress<string>(s => _step.Text = s);
            int code = await Task.Run(() => job.Build(progress));
            // till the window of the game is there
            await Task.Delay(code == 0 ? 1500 : 300);
            busy = false;
            Dispatcher.UIThread.Post(() => Done?.Invoke(code));
        };
    }
}
