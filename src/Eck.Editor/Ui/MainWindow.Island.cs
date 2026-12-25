using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>A project whose room was changed before there was an island goes on with that room (<see cref="StartLevels.Of"/>): who opens it is told of the island once and decides (0.9.75, the user's point 59).</summary>
public sealed partial class MainWindow
{
    private async Task OfferIsland()
    {
        if (_settings.IslandOffered || _game == null || _project is not { } project || !StartLevels.NobodyAsked(project))
            return;
        _settings.IslandOffered = true;
        _settings.Save(AppPaths.SettingsFile);
        Log.Info("island", $"Проекту «{project.Name}» предложен остров");
        bool go = false;
        var w = IslandOffer(project.Name, () => go = true);
        await Ui.Quiet(w).ShowDialog(this);
        if (go)
            LeaveLevel("открыть остров", () => ChooseStart(StartLevels.Island));
    }

    /// <summary>The window itself (the self-test looks at it).</summary>
    public static Window IslandOffer(string project, Action yes)
    {
        var w = new Window
        {
            Title = "Начальный уровень: остров",
            Width = 600,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        var go = Ui.Button("Открыть остров", () =>
        {
            yes();
            w.Close();
        });
        go.FontWeight = FontWeight.Bold;
        var row = Ui.Row(go, Ui.Button("Остаться в своей комнате", w.Close));
        row.HorizontalAlignment = HorizontalAlignment.Center;
        w.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(12,
                Ui.Text("Теперь комплект начинается с острова", 14),
                Ui.Text("Заброшенный город за стеной, скелеты на улицах, дома с комнатами и сундуками, часовня и склеп, фермы, лес, гавань, торговец в своём доме — и берег, на который вас выбросило море.", 12),
                Ui.Text($"В проекте «{project}» уже есть ваша правленая комната, поэтому он остался с ней. Она никуда не денется: «Файл → Стартовая комната» вернёт её в любой момент, а остров — «Файл → Начальный уровень: остров».",
                    12, Ui.Dim),
                row),
        };
        return w;
    }
}
