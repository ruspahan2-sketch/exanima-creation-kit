using Avalonia;
using Avalonia.Controls;
using Eck.Core.Abilities;
using Eck.Core.Ai;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.App;

namespace Eck.Editor.Ui;

/// <summary>«Свои способности» (0.9.52): their window and the creatures that have them.</summary>
public sealed partial class MainWindow
{
    private AbilityWindow? _abilityWindow;
    private List<OwnAbility>? _projectAbilities;
    private EckProject? _projectAbilitiesFor;

    /// <summary>The project's abilities (read again after a change), and after them the kit's moves of close combat its game has (0.9.77).</summary>
    private List<OwnAbility> ProjectAbilities()
    {
        if (_projectAbilities == null || !ReferenceEquals(_projectAbilitiesFor, _project))
        {
            _projectAbilities = _project is { } p ? AbilityEdits.Load(p) : [];
            _projectAbilities.AddRange(KitMoves.Of(_project, _projectAbilities));
            _projectAbilitiesFor = _project;
        }
        return _projectAbilities;
    }

    private void AbilitiesChanged()
    {
        _projectAbilities = null;
        _powers?.OwnChanged();
        // (a ready technique brings its movement with it)
        _motionWindow?.Refresh();
        if (SelectedRecord is RfcCreature)
            Later(RefreshSelectionPanel);
    }

    /// <summary>Opens (or brings forward) the window of the project's abilities, at one when its key is given; null when the game is not open.</summary>
    public AbilityWindow? ShowAbilities(uint? key = null)
    {
        if (_game is not { } game)
        {
            _status.Text = "Игра не открыта — значки, звуки и деревья сил читаются из её файлов.";
            return null;
        }
        if (_abilityWindow is not { IsVisible: true })
        {
            _abilityWindow = new AbilityWindow(game, () => _project, EnsureProject,
                new AbilityLinks(AbilitiesChanged, GiveAbilityToChosen, AbilityUsers, ForgetAbility, AbilityRenumbered, PlayNow, a => ShowPowers()?.ShowOwn(a), CarriedThings())) { Motions = MotionField() };
            if (Program.SelfTestDir != null)
            {
                _abilityWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                _abilityWindow.Position = new PixelPoint(-20000, -20000);
            }
            Ui.Quiet(_abilityWindow);
            _abilityWindow.Closed += (_, _) => _abilityWindow = null;
            _abilityWindow.Show(this);
        }
        else
            _abilityWindow.Activate();
        if (key is { } k)
            _abilityWindow.Choose(k);
        return _abilityWindow;
    }

    /// <summary>The things of the game a character can carry, by their numbers (with the project's own ones).</summary>
    private IReadOnlyList<(uint Id, string Label)> CarriedThings() => _globals is not { } globals ? []
        : LevelObjects.ContainerItems(globals, int.MaxValue).Where(t => (t.Ref & RfcObjectInstance.LevelTemplateBit) == 0).Select(t => (t.Ref & 0x3FFFFFFF, t.Label)).ToList();

    /// <summary>What to press in the started game: «Способности: C, затем 3 — «Рывок», 4 — «Аура». ».</summary>
    private string AbilityKeys()
    {
        var ready = AbilityEdits.Ready(ProjectAbilities());
        var there = ready.Where(a => a.OnBar && a.Slot > 0).OrderBy(a => a.Slot).Take(4).ToList();
        return (there.Count == 0 ? "" : $"Способности: C, затем {string.Join(", ", there.Select(a => $"{a.Slot % 10} — «{a.Name}»"))}. ") +
               (ready.Any(a => a.IsMove) ? "Приёмы ближнего боя: K. " : "");
    }

    /// <summary>What a power on a creature's bar is called; <paramref name="there"/> — the game or the project has it.</summary>
    private string PowerName(uint key, out bool there)
    {
        if (!AbilityEdits.IsOwn(key))
        {
            there = CreatureAi.IsCastable(key);
            return CreatureAi.PowerTitle(key);
        }
        var own = ProjectAbilities().FirstOrDefault(a => AbilityEdits.Same(a.Identity, key));
        there = own != null;
        return own != null ? $"«{own.Name}» — {WhoseIs(own)}" : CreatureAi.PowerTitle(key) + " — в проекте её нет";
    }

    /// <summary>Whose an ability is, in a list: the author's own, or a move the kit brings.</summary>
    private static string WhoseIs(OwnAbility a) => KitMoves.IsAsKit(a) ? "приём" : "своя";

    /// <summary>The creatures of the open level that have an ability.</summary>
    private List<RfcCreature> WithAbility(uint key) => _doc is { } doc
        ? doc.Creatures.Where(c => doc.CharacterOf(c) is { } r && CreatureAi.Powers(r)?.Keys.Any(k => AbilityEdits.Same(k, key)) == true).ToList() : [];

    private string AbilityUsers(uint key)
    {
        var parts = new List<string>();
        if (_doc != null && WithAbility(key) is { Count: > 0 } here)
            parts.Add($"в открытом уровне — {here.Count}");
        if (_project is { } p)
            parts.AddRange(AbilityEdits.UsedIn(p, key).Where(u => _doc == null || !SameLevel(u.Level, _doc)).Select(u => $"{u.Level} — {u.Creatures}"));
        return string.Join(", ", parts);
    }

    private string? GiveAbilityToChosen(uint key)
    {
        if (SelectedRecord is not RfcCreature creature || !_creatureMarkers.TryGetValue(creature, out var marker) || _doc is not { } doc || doc.CharacterOf(creature) is not { } record)
            return "Сначала выберите существо в уровне (щелчок по нему в 3D-виде).";
        if (CreatureAi.WhyNoPowers(record) is { } why)
            return $"«{marker.Title}» её не получит: {why}.";
        var bar = CreatureAi.Powers(record)?.Keys.ToList() ?? [];
        if (bar.Any(k => AbilityEdits.Same(k, key)))
            return $"У «{marker.Title}» она уже есть.";
        if (bar.Count >= NpcPowers.BarSlots)
            return $"У «{marker.Title}» занята вся панель: {NpcPowers.BarSlots} сил. Уберите одну в его свойствах.";
        doc.SetCharacter(creature, CreatureAi.WithBar(record, [.. bar, key]), $"Способность {PowerName(key, out _)}: «{marker.Title}»");
        return null;
    }

    /// <summary>Before an ability is deleted: the creatures of the open level lose it, those of other levels are named.</summary>
    private bool ForgetAbility(uint key)
    {
        if (_project is { } p && AbilityEdits.UsedIn(p, key).Where(u => _doc == null || !SameLevel(u.Level, _doc)).ToList() is { Count: > 0 } others)
            _status.Text = $"Способность осталась в списке сил у существ в {string.Join(", ", others.Select(o => o.Level))}: в игре она ничего не сделает.";
        ChangeAbilityKeys(key, 0, "Способность убрана у существ");
        return true;
    }

    private void AbilityRenumbered(uint old, uint now)
    {
        if (_project is { } p && AbilityEdits.UsedIn(p, old).Where(u => _doc == null || !SameLevel(u.Level, _doc)).ToList() is { Count: > 0 } others)
            _status.Text = $"У существ в {string.Join(", ", others.Select(o => o.Level))} осталась прежняя способность: дайте им её заново.";
        ChangeAbilityKeys(old, now, "Способность существ — под новым номером");
    }

    private void ChangeAbilityKeys(uint old, uint now, string text)
    {
        if (_doc is not { } doc || WithAbility(old) is not { Count: > 0 } here)
            return;
        doc.Batch(text, () =>
        {
            foreach (var c in here)
            {
                var r = doc.CharacterOf(c)!;
                var bar = CreatureAi.Powers(r)!.Keys.Select(k => AbilityEdits.Same(k, old) ? now : k).ToList();
                doc.SetCharacter(c, CreatureAi.WithBar(r, bar), text);
            }
        });
    }
}
