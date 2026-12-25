using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Abilities;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Powers;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// The player's character dressed and taught as the creatures are (the user's point 24): the same controls of his properties — race, body, hands, clothes, the
/// bag (MainWindow.Creature.cs, MainWindow.Races.cs, MainWindow.Body.cs) — and what only he has: a name, powers on the bar, techniques of the skills. One for the
/// whole project (<see cref="Hero"/>); Ctrl+Z takes back, the project keeps him at once, F5 begins with him.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>What the controls of creatures speak of when it is him.</summary>
    private LevelView.CreatureMarker? _heroMarker;
    private List<LevelObjects.ItemTemplate>? _heroThings;

    /// <summary>The player's character of the open level (the self-test).</summary>
    public LevelHero? PlayerHero => _doc?.Hero;

    /// <summary>The level has just been opened: he comes from the project.</summary>
    private void TakeHero()
    {
        _heroMarker = null;
        if (_doc is not { } doc)
            return;
        doc.TakeHero(Hero.Load(_project) ?? Hero.Plain());
        _heroMarker = new LevelView.CreatureMarker(new LevelCreatureRecord(0, 0, "Персонаж", default, 0, 0, 0)) { Record = doc.Hero!.Creature };
    }

    /// <summary>Another project, a version of it put back: its character is another one too.</summary>
    private void HeroOfProject()
    {
        if (_doc?.Hero != null)
            _doc.TakeHero(Hero.Load(_project) ?? Hero.Plain());
    }

    /// <summary>His body in the view: as he is dressed.</summary>
    private void AddHeroBody(WorldBuilder builder, StartRoom.Marker who)
    {
        if (who.Start is not { } at)
            return;
        var record = _doc?.Hero?.Record ?? Hero.Plain();
        var (look, worn) = (CharacterLook.Read(record), CharacterRecord.Worn(record));
        uint[] hands = [CharacterRecord.Hand(record, 0), CharacterRecord.Hand(record, 1)];
        int version = ++who.BodyVersion;
        builder.AddCharacter(at.Feet, at.Yaw, who, worn: g => Outfit.Of(g, worn, null), look: _ => look, held: g => Outfit.InHands(g, hands, null), wanted: () => who.BodyVersion == version);
    }

    /// <summary>His record changed (an edit, undo, another project): the view and the project follow.</summary>
    private void HeroChanged(LevelHero hero)
    {
        if (_levelCharacter is { Start: { } start } who && _builder != null)
        {
            foreach (var part in _world.Items.Where(i => ReferenceEquals(i.Tag, who)).ToList())
                RemoveItem(part);
            _placedParts.RemoveWhere(i => ReferenceEquals(i.Tag, who));
            who.Built = who.Shown = start.Matrix;
            AddHeroBody(_builder, who);
            _syncEntries.Add(who);
        }
        // a new character of the game needs no project
        if (_project == null && Hero.IsPlain(hero.Record))
            return;
        try
        {
            Hero.Keep(EnsureProject(), hero.Record, _globals?.Database);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("hero", "Персонаж не сохранён", ex);
            _status.Text = "Персонаж не сохранён в проект: " + ex.Message;
        }
    }

    private void SetHero(byte[] record, string text)
    {
        if (_doc is { Hero: { } hero } doc)
            doc.SetCharacter(hero.Creature, record, text);
    }

    // ---------------------------------------------------------------- the properties

    private void AddHeroControls()
    {
        if (_doc is { Hero: { } hero } && _heroMarker is { } marker)
            AddCharacterControls(marker, hero.Creature);
    }

    private TextBox HeroName(byte[] record)
    {
        var box = new TextBox { Margin = new Thickness(8, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Stretch, Tag = "hero-name", MaxLength = Hero.NameMax };
        Fields.Committed(box, () => Hero.Name(record), text =>
        {
            if (Hero.NameProblem(text.Trim()) is { } why)
            {
                _status.Text = "Имя персонажа: " + why;
                box.Text = Hero.Name(record);
                return;
            }
            Later(() => SetHero(Hero.WithName(_doc!.Hero!.Record, text), $"Имя персонажа «{text.Trim()}»"));
        });
        return box;
    }

    /// <summary>What only the player's character has: powers, techniques; and the way back.</summary>
    private void AddHeroRest(byte[] record)
    {
        AddHeroPowers(record);
        AddHeroSkills(record);
        // (without a trader in the project money is of no use to him)
        if (Eck.Core.Trade.TradeEdits.Load(_project).Levels.Count > 0)
            AddStartMoney();
        if (!Hero.IsPlain(record))
        {
            var plain = Ui.Button("Как новый персонаж игры", () => Later(() => SetHero(Hero.Plain(), "Персонаж — как новый в игре")), "Набедренная повязка, две первые силы, без навыков. Ctrl+Z вернёт");
            plain.Tag = "hero-plain";
            plain.HorizontalAlignment = HorizontalAlignment.Left;
            plain.Margin = new Thickness(0, 6, 0, 4);
            _properties.Children.Add(plain);
        }
        _properties.Children.Add(Ui.Text("Он один на весь проект: таким начнётся игра по F5, в каком бы уровне она ни началась. В моде тело и имя игрок делает себе сам, а вещи, " +
                                         "способности и приёмы получит эти.", 12, Ui.Dim));
    }

    // ---------------------------------------------------------------- powers

    /// <summary>A power he has: of the game (its place is in his record) or of the project (its place is the ability's own); 0 — not on the bar.</summary>
    private sealed record HeroPowerRow(uint Key, int Slot, OwnAbility? Own)
    {
        public bool Passive => Own is { Kind: AbilityKind.Passive };
    }

    private List<HeroPowerRow> HeroPowerRows(byte[] record)
    {
        // (what everybody has from the kit from the beginning is not said of him)
        var rows = ProjectAbilities().Where(a => a.Slot > 0 && !KitMoves.IsAsKit(a)).Select(a => new HeroPowerRow(a.Identity, a.Kind == AbilityKind.Passive ? 0 : Math.Min(a.Slot, Hero.BarSlots), a)).ToList();
        // the project's own stands over the game's in the same place (the module puts it there)
        rows.AddRange(Hero.Powers(record).Select(p => new HeroPowerRow(p.Key, rows.Any(r => r.Slot == p.Slot) ? 0 : p.Slot, null)));
        return rows.OrderBy(r => r.Slot == 0 ? 99 : r.Slot).ToList();
    }

    private string TitleOf(HeroPowerRow row) => row.Own is { } own ? $"«{own.Name}»" : PowerCatalog.Find(row.Key)?.Title ?? $"сила {row.Key:X}";

    /// <summary>One edit of his powers: <paramref name="change"/> gets the list to change.</summary>
    private void ArrangePowers(string text, Action<List<HeroPowerRow>> change)
    {
        if (_doc is not { Hero: { } hero } doc)
            return;
        var before = HeroPowerRows(hero.Record);
        var after = before.ToList();
        change(after);
        doc.Batch(text, () =>
        {
            foreach (var own in before.Concat(after).Where(r => r.Own != null).DistinctBy(r => r.Key & 0xFFFF).ToList())
            {
                // (one that works by itself has a place without a number)
                int Place(List<HeroPowerRow> rows) => rows.FirstOrDefault(r => AbilityEdits.Same(r.Key, own.Key) && r.Own != null) is { } r ? r.Passive ? 1 : r.Slot : 0;
                var (was, now) = (Place(before), Place(after));
                if (was != now)
                    doc.Beside(text, undo => PutSlot(own.Key, undo ? was : now));
            }
            var record = Hero.WithPowers(hero.Record, after.Where(r => r.Own == null).Select(r => new HeroPower(r.Key, r.Slot)).ToList());
            // nobody holds a lasting power without the technique for it
            if (Hero.NeedsContinuity(record) && !Hero.NeedsContinuity(hero.Record) && CharacterSkills.WhyNot(record, CharacterSkills.Concentration, CharacterSkills.Continuity) == null)
                record = CharacterSkills.With(record, CharacterSkills.Concentration, CharacterSkills.Continuity);
            doc.SetCharacter(hero.Creature, record, text);
        });
    }

    private void PutSlot(uint key, int slot)
    {
        if (_project is not { } p || ProjectAbilities().FirstOrDefault(a => AbilityEdits.Same(a.Identity, key)) is not { } ability)
            return;
        ability.Slot = slot;
        try
        {
            AbilityEdits.Save(p, ability);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = "Способность не сохранена: " + ex.Message;
        }
        _projectAbilities = null;
        _abilityWindow?.Refresh();
    }

    private static string KeyOf(int slot) => slot == 0 ? "—" : (slot % 10).ToString();

    private void AddHeroPowers(byte[] record)
    {
        if (_game is not { } game)
            return;
        var rows = HeroPowerRows(record);
        var title = Ui.Text("Способности", 14, Ui.Accent, FontWeight.SemiBold);
        title.Margin = new Thickness(0, 8, 0, 0);
        _properties.Children.Add(title);
        _properties.Children.Add(Ui.Text(rows.Count == 0 ? "Нет ни одной." : "В игре: C — открыть панель, затем цифра.", 12, Ui.Dim));
        foreach (var row in rows)
        {
            var r = row;
            var off = Ui.Button("✕", () => Later(() => ArrangePowers($"Убрать способность {TitleOf(r)}", l => l.RemoveAll(x => x.Key == r.Key && x.Own?.Name == r.Own?.Name))), "Убрать: он её не знает");
            off.Padding = new Thickness(6, 0);
            var line = Ui.Row(off);
            if (!r.Passive)
            {
                // the place: another one there changes with it
                var labels = Enumerable.Range(1, Hero.BarSlots).Select(KeyOf).Concat(r.Own == null ? ["—"] : []).ToList();
                var place = Choice(labels, r.Slot == 0 ? labels.Count - 1 : r.Slot - 1, k => ArrangePowers($"{TitleOf(r)} — на {labels[k]}", l =>
                {
                    int to = k < Hero.BarSlots ? k + 1 : 0, from = r.Slot;
                    int other = to == 0 ? -1 : l.FindIndex(x => x.Slot == to);
                    if (other >= 0)
                        l[other] = l[other] with { Slot = l[other].Own != null && from == 0 ? FreePlace(l) : from };
                    l[l.FindIndex(x => x.Key == r.Key && x.Own?.Name == r.Own?.Name)] = r with { Slot = to };
                }));
                place.MinWidth = 0;
                place.Width = 58;
                place.Tag = $"hero-place:{r.Key:X}";
                ToolTip.SetTip(place, "Цифра на панели сил; «—» — знает, но на панель не поставлена");
                line.Children.Add(place);
            }
            // (the game's English name does not fit beside it: over the words)
            string called = (r.Own == null ? PowerCatalog.Find(r.Key)?.Russian : null) ?? TitleOf(r);
            var name = Ui.Text("  " + called + (r.Passive ? " — действует сама" : ""), 12);
            name.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(name, TitleOf(r));
            line.Children.Add(name);
            if (r.Own != null)
                line.Children.Add(Ui.Button("Изменить…", () => ShowAbilities(r.Key), "Окно своих способностей"));
            line.Margin = new Thickness(8, 1, 0, 1);
            _properties.Children.Add(line);
        }
        if (Hero.NeedsContinuity(record))
        {
            var why = Ui.Text("Длительную силу не удержать без приёма «Непрерывность» (навык «Сосредоточение»).", 12, Ui.Bad);
            why.Tag = "hero-continuity";
            _properties.Children.Add(why);
        }
        // the project's own first, then the game's by their trees
        var own = ProjectAbilities().Where(a => a.Slot == 0).ToList();
        var known = Hero.Powers(record);
        var powers = PowerCatalog.All.Where(p => known.All(k => !Hero.Same(k.Key, p.Identity))).ToList();
        var labels2 = own.Select(a => $"«{a.Name}» — {WhoseIs(a)}").Concat(powers.Select(p => $"{p.Title} — {PowerKey.DomainName(p.Domain).ToLowerInvariant()}")).Append("＋ своя способность…").ToList();
        var add = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420, PlaceholderText = "＋ дать способность…", ItemsSource = labels2, Margin = new Thickness(8, 2, 0, 4), Tag = "hero-power-add",
        };
        SearchList.SetView(add, new PickView(() =>
        [
            .. own.Select(a => new PickRow($"★ {a.Name}", $"{WhoseIs(a)} · " + (a.Description.Length > 60 ? a.Description[..60] + "…" : a.Description), Groups: ["Свои"], Picture: PowerPictures.Of(game, _project, a))),
            .. powers.Select(p => new PickRow(p.Title, $"{PowerKey.DomainName(p.Domain).ToLowerInvariant()} · {PowerKey.BindingName(p.Key.Binding)} · {p.Cost * 100:0} % сосредоточения" +
                                                      (p.InTree ? "" : " · в игре её знают только существа"), Groups: [PowerKey.DomainName(p.Domain)], Picture: PowerPictures.Of(game, p.Identity))),
            new PickRow("＋ своя способность…", "окно «Свои способности»", Groups: ["Свои"]),
        ], ["Свои", .. PowerKey.FileDomains.Select(PowerKey.DomainName)]));
        ToolTip.SetTip(add, "Он будет знать её с самого начала; встанет на первую свободную цифру панели");
        add.SelectionChanged += (_, _) =>
        {
            int k = add.SelectedIndex;
            if (k < 0)
                return;
            Later(() =>
            {
                if (k < own.Count)
                    ArrangePowers($"Способность «{own[k].Name}»", l => l.Add(new HeroPowerRow(own[k].Identity, own[k].Kind == AbilityKind.Passive ? 0 : Math.Max(1, FreePlace(l)), own[k])));
                else if (k - own.Count < powers.Count)
                    ArrangePowers($"Способность {powers[k - own.Count].Title}", l => l.Add(new HeroPowerRow(powers[k - own.Count].Identity, FreePlace(l), null)));
                else
                {
                    ShowAbilities();
                    RefreshSelectionPanel();
                }
            });
        };
        _properties.Children.Add(add);
    }

    /// <summary>The first place of the bar where nothing is; 0 — it is full.</summary>
    private static int FreePlace(List<HeroPowerRow> rows) => Enumerable.Range(1, Hero.BarSlots).FirstOrDefault(s => rows.All(r => r.Slot != s));

    // ---------------------------------------------------------------- techniques

    private void AddHeroSkills(byte[] record)
    {
        var title = Ui.Text("Навыки", 14, Ui.Accent, FontWeight.SemiBold);
        title.Margin = new Thickness(0, 8, 0, 0);
        _properties.Children.Add(title);
        bool any = false;
        foreach (var skill in CharacterSkills.All)
        {
            var known = CharacterSkills.Of(record, skill.Index);
            if (known.Count == 0)
                continue;
            any = true;
            _properties.Children.Add(Ui.Text($"{skill.Russian}: {known.Count} из {CharacterSkills.Most}", 12));
            foreach (int number in known)
            {
                if (skill.Find(number) is not { } t)
                    continue;
                var off = Ui.Button("✕", () => Later(() => SetHero(CharacterSkills.Without(_doc!.Hero!.Record, skill.Index, t.Number), $"Забыть приём «{t.Russian}»")), "Забыть, и то, что без него не выучить");
                off.Padding = new Thickness(6, 0);
                var name = Ui.Text("  " + t.Russian, 12);
                ToolTip.SetTip(name, $"{t.Title}: {t.About}");
                var line = Ui.Row(off, name);
                line.Margin = new Thickness(8, 1, 0, 1);
                _properties.Children.Add(line);
            }
        }
        if (!any)
            _properties.Children.Add(Ui.Text("Приёмов не знает: учится сам, в бою (в игре — окно K).", 12, Ui.Dim));
        var free = CharacterSkills.All.SelectMany(s => s.Techniques.Where(t => !CharacterSkills.Knows(record, s.Index, t.Number)).Select(t => (Skill: s, Technique: t))).ToList();
        var add = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420, PlaceholderText = "＋ научить приёму…", ItemsSource = free.Select(f => $"{f.Technique.Title} — {f.Skill.Russian.ToLowerInvariant()}").ToList(),
            Margin = new Thickness(8, 2, 0, 4), Tag = "hero-skill-add",
        };
        SearchList.SetView(add, new PickView(() => free.Select(f => new PickRow(f.Technique.Title, $"{f.Skill.Russian.ToLowerInvariant()} · {f.Technique.About}", Groups: [f.Skill.Russian],
            Faint: CharacterSkills.WhyNot(record, f.Skill.Index, f.Technique.Number) != null)).ToList(), CharacterSkills.All.Select(s => s.Russian).ToList()));
        ToolTip.SetTip(add, "Приёмы игры: он будет знать их с начала. Если приёму нужен другой, он выучит и его; в навыке — не больше пяти");
        add.SelectionChanged += (_, _) =>
        {
            int k = add.SelectedIndex;
            if (k < 0)
                return;
            var (skill, technique) = free[k];
            Later(() =>
            {
                var now = _doc!.Hero!.Record;
                if (CharacterSkills.WhyNot(now, skill.Index, technique.Number) is { } why)
                {
                    _status.Text = $"Приём «{technique.Russian}» не выучить: {why}.";
                    RefreshSelectionPanel();
                    return;
                }
                SetHero(CharacterSkills.With(now, skill.Index, technique.Number), $"Приём «{technique.Russian}»");
            });
        };
        _properties.Children.Add(add);
    }
}
