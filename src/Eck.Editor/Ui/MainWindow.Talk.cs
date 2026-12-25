using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Core.Talk;
using Eck.Editor.App;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>«Разговоры» (0.9.50): the window of the project's talks and the talk of a chosen creature.</summary>
public sealed partial class MainWindow
{
    private TalkWindow? _talkWindow;
    private List<OwnTalk>? _projectTalks;
    private EckProject? _projectTalksFor;

    /// <summary>The project's talks (read again after a change).</summary>
    private List<OwnTalk> ProjectTalks()
    {
        if (_projectTalks == null || !ReferenceEquals(_projectTalksFor, _project))
        {
            _projectTalks = _project is { } p ? TalkEdits.Load(p) : [];
            _projectTalksFor = _project;
        }
        return _projectTalks;
    }

    /// <summary>The roles a creature can have now: the game's and the project's talks. Read again when a talk changed or another project is open.</summary>
    private void TalksChanged()
    {
        _projectTalks = null;
        _charRolesTried = false;
        _charRoles = null;
    }

    /// <summary>Opens (or brings forward) the window of talks, at a talk when given; null when the game is not open.</summary>
    public TalkWindow? ShowTalks(uint? talk = null)
    {
        if (_game is not { } game)
        {
            _status.Text = "Игра не открыта — разговоры читаются из её файлов.";
            return null;
        }
        if (_talkWindow is not { IsVisible: true })
        {
            var things = _globals is { } globals
                ? LevelObjects.ContainerItems(globals, int.MaxValue).Where(t => (t.Ref & RfcObjectInstance.LevelTemplateBit) == 0).Select(t => (t.Ref & 0x3FFFFFFF, t.Label)).ToList()
                : new List<(uint, string)>();
            _talkWindow = new TalkWindow(game, () => _project, EnsureProject, things, TalkSaved, GiveTalkToChosen, TalkUsers, ForgetTalk);
            if (Program.SelfTestDir != null)
            {
                _talkWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                _talkWindow.Position = new PixelPoint(-20000, -20000);
            }
            Ui.Quiet(_talkWindow);
            _talkWindow.Closed += (_, _) => _talkWindow = null;
            _talkWindow.Show(this);
        }
        else
        {
            _talkWindow.Refresh();
            _talkWindow.Activate();
        }
        if (talk is { } id)
            _talkWindow.Choose(id);
        return _talkWindow;
    }

    private void TalkSaved(uint id)
    {
        TalksChanged();
        // what the creature thinks of the player may have changed with it
        if (SelectedRecord is RfcCreature)
            Later(RefreshSelectionPanel);
    }

    private static bool SameLevel(string source, LevelDocument doc) => string.Equals(source, doc.Source.ToString(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The creatures of the open level that have a talk.</summary>
    private List<RfcCreature> WithTalk(uint id) => _doc is { } doc
        ? doc.Creatures.Where(c => doc.CharacterOf(c) is { } r && CharacterRecord.Roles(r) is { } list && TalkEdits.TalkOf(list) == id).ToList() : [];

    private string TalkUsers(uint id)
    {
        var parts = new List<string>();
        if (_doc != null && WithTalk(id) is { Count: > 0 } here)
            parts.Add($"в открытом уровне — {here.Count}");
        if (_project is { } p)
            parts.AddRange(TalkEdits.UsedIn(p, id).Where(u => _doc == null || !SameLevel(u.Level, _doc)).Select(u => $"{u.Level} — {u.Creatures}"));
        return string.Join(", ", parts);
    }

    private bool GiveTalkToChosen(uint id)
    {
        if (SelectedRecord is not RfcCreature creature || !_creatureMarkers.TryGetValue(creature, out var marker) || _doc is not { } doc || doc.CharacterOf(creature) == null)
            return false;
        SetTalk(marker, creature, doc, id);
        return true;
    }

    private void SetTalk(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, uint id)
    {
        if (GameRoles() is not { } roles || doc.CharacterOf(creature) is not { } record || CharacterRecord.Roles(record) is not { } list)
            return;
        var name = ProjectTalks().FirstOrDefault(t => t.Id == id)?.Name;
        doc.SetCharacter(creature, CharacterRecord.WithRoles(record, TalkEdits.With(roles, list, id)), id == 0 ? $"«{marker.Title}» больше не разговаривает" : $"Разговор «{name}» — «{marker.Title}»");
    }

    /// <summary>Before a talk is deleted: the creatures of the open level lose it; when other levels have it, it stays.</summary>
    private bool ForgetTalk(uint id)
    {
        if (_project is { } p && TalkEdits.UsedIn(p, id).Where(u => _doc == null || !SameLevel(u.Level, _doc)).ToList() is { Count: > 0 } others)
        {
            _status.Text = $"Разговор есть у существ в {string.Join(", ", others.Select(o => o.Level))}: откройте этот уровень и уберите его у них.";
            return false;
        }
        if (_doc is { } doc && GameRoles() is { } roles && WithTalk(id) is { Count: > 0 } here)
        {
            doc.Batch("Разговор убран у существ", () =>
            {
                foreach (var c in here)
                {
                    var r = doc.CharacterOf(c)!;
                    doc.SetCharacter(c, CharacterRecord.WithRoles(r, TalkEdits.With(roles, CharacterRecord.Roles(r)!, 0)), "Разговор убран");
                }
            });
        }
        return true;
    }

    /// <summary>«Разговор»: what the creature says and answers — a talk of the project's own.</summary>
    private void AddTalkControls(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc)
    {
        if (CharacterRecord.Roles(doc.CharacterOf(creature)!) is not { } list || GameRoles() is not { } roles || list.Any(e => !roles.Has(e.Id)))
            return;
        var talks = ProjectTalks();
        uint now = TalkEdits.TalkOf(list);
        var labels = new List<string> { "— молчит —" };
        labels.AddRange(talks.Select(t => t.Name));
        labels.Add("＋ новый разговор…");
        var choice = Choice(labels, now == 0 ? 0 : talks.FindIndex(t => t.Id == now) + 1, k =>
        {
            if (k <= talks.Count)
            {
                SetTalk(marker, creature, doc, k == 0 ? 0 : talks[k - 1].Id);
                return;
            }
            // a new one: made from the ready «здоровается», given at once, opened to be written
            if (ShowTalks() is { } window && window.New(TalkTemplates.All[0]) is { } made)
            {
                SetTalk(marker, creature, doc, made.Id);
                window.ShowUsers();
            }
            else
                RefreshSelectionPanel();
        });
        choice.Tag = "creature-talk";
        ToolTip.SetTip(choice, "Что он говорит игроку и что ему можно ответить: реплики, условия, последствия — от приветствия до «иду с тобой». В игре ответы открывает клавиша T");
        var open = Ui.Button("Изменить…", () => ShowTalks(now == 0 ? null : now), "Окно разговоров: темы, реплики, реакции на события");
        open.IsEnabled = now != 0;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 2, 0, 2) };
        var text = Ui.Text("Разговор", 12);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(choice, 1);
        Grid.SetColumn(open, 2);
        row.Children.Add(text);
        row.Children.Add(choice);
        row.Children.Add(open);
        _properties.Children.Add(row);
    }
}
