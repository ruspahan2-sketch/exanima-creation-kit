using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Editor.App;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>«Расы» (spec §6, 0.9.44): the window of the races' characteristics and the race of a chosen creature.</summary>
public sealed partial class MainWindow
{
    private RacesWindow? _racesWindow;

    /// <summary>Opens (or brings forward) the «Расы» window, at a race when given; null when the game is not open or its table does not read.</summary>
    public RacesWindow? ShowRaces(int? race = null)
    {
        if (_game is not { } game)
        {
            _status.Text = "Игра не открыта — расы читаются из её файлов.";
            return null;
        }
        if (_racesWindow is not { IsVisible: true })
        {
            try
            {
                _racesWindow = new RacesWindow(game, () => _project, EnsureProject, CreaturesOfRace, text => _status.Text = text);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or KeyNotFoundException)
            {
                _status.Text = "Таблица рас не прочитана: " + ex.Message;
                Log.Error("races", "races.rdb", ex);
                return null;
            }
            if (Program.SelfTestDir != null)
            {
                _racesWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                _racesWindow.Position = new PixelPoint(-20000, -20000);
                Ui.Quiet(_racesWindow);
            }
            GameLook.Dress(_racesWindow);
            _racesWindow.Closed += (_, _) => _racesWindow = null;
            _racesWindow.Show(this);
        }
        else
        {
            _racesWindow.Refresh();
            _racesWindow.Activate();
        }
        if (race is { } id)
            _racesWindow.Choose(id);
        return _racesWindow;
    }

    /// <summary>How many creatures of a race the open level shows.</summary>
    private int CreaturesOfRace(int race) => _creatureMarkers.Values.Count(m => m.Look?.RaceId == race);

    private RaceEditSet ProjectRaces()
    {
        if (_project == null)
            return new RaceEditSet();
        try
        {
            return RaceStats.Load(_project);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            Log.Warn("races", $"{RaceStats.File} не прочитан: {ex.Message}");
            return new RaceEditSet();
        }
    }

    /// <summary>A worn thing with a cut (part 0x1000 that reads), not a crystal or a key.</summary>
    private bool HasGarment(uint reference, LevelDocument doc) =>
        reference != 0 && _globals is { } globals && LoadedPart.Of(reference, RdbPart.Apparel, doc.LevelTemplates, globals.Database) is { } part && Apparel.Read(part) != null;

    /// <summary>The race of a chosen creature: a list to give it another one (its body), its numbers in a line and a button to them.</summary>
    private void AddRaceControls(LevelView.CreatureMarker marker, RfcCreature creature, LevelDocument doc, byte[] record)
    {
        if (_game is not { } game || CharacterLook.Read(record) is not { } look)
            return;
        RaceNumbers? race;
        List<RaceNumbers> all;
        try
        {
            all = RaceStats.Read(game.Read(RaceStats.Target)).OrderBy(r => r.Id).ToList();
            race = all.FirstOrDefault(r => r.Id == look.RaceId);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
        {
            return;
        }
        if (race == null)
            return;
        var set = ProjectRaces();
        float Now(string key) => set.Get(race.Id, key) ?? race[key];
        var choice = Choice(all.Select(r => r.Title).ToList(), all.IndexOf(race),
            k => doc.SetCharacter(creature, GolemPower.WithRace(doc.CharacterOf(creature)!, all[k].Id), $"Раса «{all[k].Title}» у «{marker.Title}»"));
        choice.Tag = "body-race";
        const string tip = "Тело, движения и характеристики — этой расы; вещи, роли и поведение остаются свои. Голем получает и кристалл силы, которым живёт. " +
                           "Проверено в игре: человек стал скелетом, огром и големом";
        ToolTip.SetTip(choice, tip);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var label = Ui.Text("Раса", 12);
        label.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        ToolTip.SetTip(label, tip);
        Grid.SetColumn(choice, 1);
        grid.Children.Add(label);
        grid.Children.Add(choice);
        _properties.Children.Add(grid);
        var line = Ui.Text($"Раса: {race.Title}. Шаг {Now("walk"):0.#}, бег {Now("run"):0.#}, рывок {Now("sprint"):0.#} м/с; здоровье ×{Now("health"):0.##}, сила ×{Now("strength"):0.##}.", 12);
        line.Tag = "creature-race";
        line.Margin = new Thickness(0, 2, 0, 0);
        _properties.Children.Add(line);
        // a golem lives by its crystal: without one an alarm did not wake it in the game (0.9.49)
        if (GolemPower.Lacks(record))
        {
            var dead = Ui.Text("Кристалла силы в нём нет: тревога такого голема не разбудит (проверено в игре), а упав, он не встанет.", 12, Ui.Bad);
            dead.Tag = "creature-crystal";
            dead.Margin = new Thickness(0, 2, 0, 0);
            _properties.Children.Add(dead);
            var put = Ui.Button("Вставить кристалл", () => Later(() => doc.SetCharacter(creature, GolemPower.WithCrystal(doc.CharacterOf(creature)!), $"Кристалл силы у «{marker.Title}»")),
                                "Вещь «Power Crystal» среди надетого — так у 67 големов игры; доспех-голем exanima08 лежит без него, пока игрок не вставит");
            put.Tag = "creature-crystal-put";
            put.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            _properties.Children.Add(put);
        }
        // clothes are cut for a man's body: seen torn on an ogre in the game (0.9.49)
        if (RaceTable.Load(game).GetValueOrDefault(race.Id) is { } info && (!info.WearsThings || info.Size != 1f) &&
            CharacterRecord.Worn(record).Any(r => HasGarment(r, doc)))
        {
            var torn = Ui.Text(info.WearsThings
                ? "Одежда сшита на человека: на этом теле она рвётся на куски, в игре так же (проверено). Снимите её ниже, «Надето»."
                : "Надетое на существах этой расы игра не показывает.", 12, Ui.Accent);
            torn.Tag = "creature-race-clothes";
            torn.Margin = new Thickness(0, 2, 0, 0);
            _properties.Children.Add(torn);
        }
        var open = Ui.Button("Характеристики расы…", () => ShowRaces(race.Id), "Скорость, здоровье, сила, масса, равновесие — у всех существ этой расы (Редакторы → Расы…)");
        open.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        open.Margin = new Thickness(0, 2, 0, 4);
        _properties.Children.Add(open);
    }
}
