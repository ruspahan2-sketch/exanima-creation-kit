using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

public sealed class EditorApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
        // the scroll bars are always wide: a thin one that grows under the pointer has to be aimed at (user's point 34, 0.9.57). The lists, trees and
        // fields hand their own value to the scroller inside them, so it is told to each
        foreach (var t in new[] { typeof(ScrollViewer), typeof(ListBox), typeof(TreeView), typeof(TextBox), typeof(ComboBox) })
            Styles.Add(new Style(x => x.Is(t)) { Setters = { new Setter(ScrollViewer.AllowAutoHideProperty, false) } });
        Styles.Add(new Style(x => x.OfType<ScrollBar>()) { Setters = { new Setter(ScrollBar.AllowAutoHideProperty, false) } });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = Eck.Core.Projects.KitSettings.Load(AppPaths.SettingsFile);
            Speaking.Install();
            Tongue.Speak(settings.SpeaksEnglish && Program.SelfTestDir == null);
            // the game's look comes first: control themes and the font are in place before the first control is made
            GameLook.Apply(this, settings);
            SearchList.Install();
            desktop.MainWindow = new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
