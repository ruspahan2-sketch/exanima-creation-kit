using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.App;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// Autosave (ТЗ §4.2): every few minutes the open level's unsaved edits are written into the editor's own folder
/// (<c>userdata\autosave</c>) — not into the project and not into the game. Ctrl+S or «Не сохранять» removes that
/// copy; after a crash the editor offers it back when the same level is opened again in the same project.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>What an autosave says about itself (next to its level file).</summary>
    public sealed class AutosaveInfo
    {
        public string Source { get; set; } = "";
        public string? Project { get; set; }
        public int Edits { get; set; }
        public DateTime Time { get; set; }
    }

    private DispatcherTimer? _autosaveTimer;
    private int _autosavedVersion = -1;
    private LevelDocument? _autosavedDoc;
    private DateTime _lastAutosave = DateTime.UtcNow;
    // a level opened from its autosave: its document counts as not saved
    private bool _recovering;

    public static string AutosaveDir => Path.Combine(AppPaths.DataDir, "autosave");

    private static string AutosaveKey(AssetPath source)
    {
        var name = $"{Path.GetFileNameWithoutExtension(source.Package)}_{source.Entry}";
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    public static string AutosaveFile(AssetPath source) => Path.Combine(AutosaveDir, AutosaveKey(source));
    private static string AutosaveInfoFile(AssetPath source) => AutosaveFile(source) + ".json";

    private void StartAutosave()
    {
        _autosaveTimer = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) =>
        {
            if (_settings.AutosaveMinutes > 0 && (DateTime.UtcNow - _lastAutosave).TotalMinutes >= _settings.AutosaveMinutes)
                Autosave();
        });
        _autosaveTimer.Start();
    }

    /// <summary>Writes the open level's unsaved state into the autosave folder (nothing to do — nothing written); returns the file.</summary>
    public string? Autosave()
    {
        _lastAutosave = DateTime.UtcNow;
        if (_doc is not { Dirty: true } doc || (ReferenceEquals(doc, _autosavedDoc) && doc.Version == _autosavedVersion))
            return null;
        try
        {
            Directory.CreateDirectory(AutosaveDir);
            var file = AutosaveFile(doc.Source);
            var bytes = doc.Write();
            var tmp = file + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, file, overwrite: true);
            // the ground lies beside its level, as in a project
            var beside = Path.ChangeExtension(file, LevelGrounds.Extension);
            if (doc.GroundChanges() is { Length: > 0 } ground)
                File.WriteAllBytes(beside, ground);
            else if (File.Exists(beside))
                File.Delete(beside);
            EckJson.Save(AutosaveInfoFile(doc.Source), new AutosaveInfo
            {
                Source = doc.Source.ToString(), Project = _project?.Directory, Edits = doc.Edits, Time = DateTime.UtcNow,
            }, null);
            _autosavedDoc = doc;
            _autosavedVersion = doc.Version;
            Log.Info("autosave", $"{doc.Source}: несохранённые правки ({doc.Edits}) записаны в {file}");
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Warn("autosave", $"Автосохранение не записано: {ex.Message}");
            return null;
        }
    }

    /// <summary>The level's autosave is gone: saved into the project, or its edits dropped on purpose.</summary>
    public void DropAutosave(AssetPath source)
    {
        try
        {
            // nothing was ever saved: there may be no folder either
            foreach (var file in new[] { AutosaveFile(source), Path.ChangeExtension(AutosaveFile(source), LevelGrounds.Extension), AutosaveInfoFile(source) })
                if (File.Exists(file))
                    File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("autosave", $"Автосохранение {source} не удалено: {ex.Message}");
        }
        _autosavedDoc = null;
    }

    /// <summary>An autosave of this level worth offering: of this project and newer than the project's own saved file.</summary>
    public AutosaveInfo? AutosaveFor(AssetPath source, string? projectLevelFile)
    {
        var file = AutosaveFile(source);
        if (!File.Exists(file) || !File.Exists(AutosaveInfoFile(source)))
            return null;
        try
        {
            var info = EckJson.Load<AutosaveInfo>(AutosaveInfoFile(source));
            bool sameProject = string.Equals(info.Project ?? "", _project?.Directory ?? "", StringComparison.OrdinalIgnoreCase);
            bool newer = projectLevelFile == null || !File.Exists(projectLevelFile) || File.GetLastWriteTimeUtc(projectLevelFile) < info.Time;
            if (sameProject && newer)
                return info;
            if (sameProject)
                DropAutosave(source);   // the project has a newer saved version: the copy is old
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Warn("autosave", $"Автосохранение {source} не прочитано: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Opening a level: its autosave (when there is one worth offering) is asked about first; <paramref name="open"/>
    /// gets the file to open — the autosave or the project's own (null — the game's level).
    /// </summary>
    private void OpenWithAutosave(AssetPath source, string? projectFile, Action<string?> open)
    {
        if (AutosaveFor(source, projectFile) is not { } info || Program.SelfTestDir != null)
        {
            open(projectFile);
            return;
        }
        _ = AskRecover(source, info, projectFile, open);
    }

    private async Task AskRecover(AssetPath source, AutosaveInfo info, string? projectFile, Action<string?> open)
    {
        var w = new Window
        {
            Title = "Автосохранение",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        bool? recover = null;
        Button Answer(string text, bool a) => Ui.Button(text, () =>
        {
            recover = a;
            w.Close();
        });
        var yes = Answer("Открыть автосохранение", true);
        yes.FontWeight = FontWeight.Bold;
        string subject = StartLevels.IsIsland(source) ? "острова" : StartRoomLevel.IsProjectSource(source) ? "стартовой комнаты" : $"уровня {Path.GetFileNameWithoutExtension(source.Entry)}";
        w.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(12,
                Ui.Text($"Есть автосохранение {subject} от {info.Time.ToLocalTime():dd.MM HH:mm} ({info.Edits} правок), которое не было " +
                        "сохранено в проект — редактор, видимо, закрылся без сохранения. Открыть его?", 13),
                Ui.Text("Открытое автосохранение считается несохранённым: Ctrl + S положит его в проект. «Нет» — открыть, как " +
                        "было сохранено, а автосохранение удалить.", 12, Ui.Dim),
                Ui.Row(yes, Answer("Нет, удалить его", false))),
        };
        await Ui.Quiet(w).ShowDialog(this);
        if (recover == true)
        {
            RecoverNext();
            open(AutosaveFile(source));
            return;
        }

        if (recover == false)
            DropAutosave(source);
        open(projectFile);
    }

    /// <summary>The next level opened is an autosave: its document counts as not saved.</summary>
    public void RecoverNext() => _recovering = true;

    /// <summary>The start room from its autosave, as «Открыть автосохранение» opens it (the self-test: no question asked).</summary>
    public void OpenStartRoomAutosave()
    {
        RecoverNext();
        var file = AutosaveFile(StartRoomLevel.ProjectSource);
        OpenLevelFrom("Стартовая комната (автосохранение)", (game, globals) => LevelView.LoadStartRoom(game, globals, file));
    }

    /// <summary>Called when a level's document is attached: a recovered autosave is marked as not saved.</summary>
    private void AfterAttach()
    {
        if (!_recovering)
            return;
        _recovering = false;
        if (_doc is { } doc)
        {
            doc.MarkUnsaved();
            _autosavedDoc = doc;
            _autosavedVersion = doc.Version;
            UpdateEditUi();
            Log.Info("autosave", $"{doc.Source}: открыто автосохранение — не сохранено в проект");
        }
    }
}
