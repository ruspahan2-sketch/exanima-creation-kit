using Avalonia;
using Avalonia.Controls;
using Eck.Core.Projects;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>The «Проект» menu (ТЗ §4.1, §13.2): the project's folder, check, history, backup, versions and the mod build.</summary>
public partial class MainWindow
{
    private ProjectCheckWindow? _checkWindow;

    private MenuItem ProjectMenu() => Ui.Menu("Проект",
        Ui.Item("Открыть проект…", () => _ = OpenProjectDialog()),
        Ui.Item("Папка проекта", OpenProjectFolder),
        new Separator(),
        Ui.Item("Проверить проект", () => _ = ShowProjectCheck()),
        Ui.Item("История проекта", () => ShowProjectHistory()),
        Ui.Item("Резервная копия проекта", () => ArchiveProject()),
        Ui.Item("Версии проекта (снимки)…", () => ShowSnapshots()),
        new Separator(),
        Ui.Item("Сборка игры…", () => ShowGameBuild()),
        Ui.Item("Собрать мод для игроков…", () => ShowBuildMod()));

    /// <summary>
    /// The project check as it is saved now (null: no project yet); noted in the project's history and shown in «Ошибки»
    /// of the bottom window (<paramref name="why"/> — who asked: the menu, the mod build…).
    /// </summary>
    public async Task<ProjectCheckResult?> CheckProject(string why = "«Проект → Проверить проект»")
    {
        if (_project is not { } p || _game is not { } game)
        {
            _problems?.ShowCheck(null, why);
            return null;
        }
        var r = await Task.Run(() => ProjectCheck.Run(game, p));
        if (_doc is { Dirty: true })
            r.Issues.Insert(0, new ProjectIssue(CheckSeverity.Warning, "Открытый уровень",
                "есть несохранённые правки — они не проверены; сохраните (Ctrl + S) и проверьте снова"));
        p.Note($"Проверка проекта: {r.Summary}");
        _problems?.ShowCheck(r, why);
        return r;
    }

    /// <summary>«Проект → Проверить проект»: the window with the check's lines.</summary>
    public async Task<ProjectCheckWindow> ShowProjectCheck()
    {
        if (_checkWindow is not { IsVisible: true })
        {
            _checkWindow = new ProjectCheckWindow(_project?.Name ?? "—", () => CheckProject());
            if (Program.SelfTestDir != null)
            {
                _checkWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                _checkWindow.Position = new PixelPoint(-20000, -20000);
                Ui.Quiet(_checkWindow);
            }
            GameLook.Dress(_checkWindow);
            _checkWindow.Closed += (_, _) => _checkWindow = null;
            _checkWindow.Show(this);
        }
        else
            _checkWindow.Activate();
        var w = _checkWindow;
        await w.Refresh();
        _status.Text = "Проверка проекта: " + w.SummaryText;
        return w;
    }
}
