using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>
/// Two people on one project (ТЗ §13.2 «совместная работа», 0.9.41): the editor marks the project it works in
/// (<see cref="ProjectLock"/>) and says when another editor has it open; a level another editor saved after it was
/// opened here is not overwritten without a second Ctrl+S (that version goes to the project's backups anyway); the
/// project file merges what both save (<see cref="EckProject.Refresh"/>).
/// </summary>
public sealed partial class MainWindow
{
    private string? _lockedDir;
    private (LevelDocument Doc, string Dir, FileStamp? Stamp)? _openedLevel;
    private FileStamp? _overwriteAsked;

    /// <summary>The last «another editor has this project open» said (null — none since the start).</summary>
    public string? LockWarning { get; private set; }

    /// <summary>The project this editor has marked as open (null — none).</summary>
    public string? LockedProject => _lockedDir;

    /// <summary>The editor works in <paramref name="p"/>: the previous project's mark goes, this one's is left; another editor holding it is reported.</summary>
    private void TakeProjectLock(EckProject? p)
    {
        var dir = p?.Directory;
        if (string.Equals(dir, _lockedDir, StringComparison.OrdinalIgnoreCase))
            return;
        if (_lockedDir != null)
            ProjectLock.Release(_lockedDir);
        _lockedDir = dir;
        if (p == null || dir == null || ProjectLock.Take(dir) is not { } other)
            return;
        var text = $"Проект «{p.Name}» открыт и в другом редакторе: {ProjectLock.Describe(other)}. Работайте в разных уровнях: " +
                   "уровень, который другой сохранил после того, как вы его открыли, комплект перезапишет только после второго Ctrl+S " +
                   "(та версия останется в backups проекта).";
        LockWarning = text;
        _status.Text = text;
        if (Program.SelfTestDir == null)
            ShowNotice("Проект открыт в другом редакторе", text);
    }

    /// <summary>The editor closes: its mark leaves the project (another editor's stays).</summary>
    private void ReleaseProjectLock()
    {
        if (_lockedDir != null)
            ProjectLock.Release(_lockedDir);
        _lockedDir = null;
    }

    /// <summary>The open level's project file as it was when the level was opened or last saved here.</summary>
    private void RememberLevelStamp()
    {
        _overwriteAsked = null;
        _openedLevel = _doc != null && _project != null ? (_doc, _project.Directory, _project.LevelStamp(_doc.Source)) : null;
    }

    /// <summary>
    /// Ctrl+S over a level another editor saved since it was opened here: the first time it is refused with the reason
    /// (true), the next Ctrl+S for that same file goes over it.
    /// </summary>
    private bool LevelChangedElsewhere(LevelDocument doc, EckProject project)
    {
        if (_openedLevel is not { } opened || !ReferenceEquals(opened.Doc, doc) ||
            !string.Equals(opened.Dir, project.Directory, StringComparison.OrdinalIgnoreCase) ||
            project.LevelStamp(doc.Source) is not { } now || now == opened.Stamp || now == _overwriteAsked)
            return false;
        _overwriteAsked = now;
        _status.Text = $"{LevelSubject(doc)}: файл уровня в проекте изменён в {now.WriteUtc.ToLocalTime():HH:mm:ss} — после того как вы его открыли " +
                       "(другим редактором или программой). Ctrl+S ещё раз — сохранить поверх; та версия останется в backups проекта.";
        Log.Warn("level", $"{doc.Source}: файл проекта изменён после открытия ({now.WriteUtc:O}, {now.Length} байт) — сохранение ждёт второго Ctrl+S");
        return true;
    }

    private void ShowNotice(string title, string text)
    {
        var w = new Window
        {
            Title = title,
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        var body = Ui.Text(text, 13);
        body.TextWrapping = TextWrapping.Wrap;
        var ok = Ui.Button("Понятно", () => w.Close());
        ok.HorizontalAlignment = HorizontalAlignment.Right;
        w.Content = new Border { Padding = new Thickness(16), Child = Ui.Column(12, body, ok) };
        Ui.Quiet(w).Show(this);
    }
}
