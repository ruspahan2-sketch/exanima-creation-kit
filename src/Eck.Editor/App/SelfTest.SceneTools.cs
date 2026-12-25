using System.Numerics;
using Avalonia.Controls;
using Eck.Core.Levels;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// The scene's tools of 0.9.18 in the start room (ТЗ §4.1, §4.2, §5.4): the list's search, the filter by group and
/// a folded group; Ctrl+C / Ctrl+V; the snap step and «к узлам сетки»; the grid on the floor; the autosave — written,
/// opened back as not saved, gone after it is dropped.
/// </summary>
public sealed partial class SelfTest
{
    private async Task SceneToolChecks()
    {
        if (!_window.StartRoomOpen || _window.Document is not { } doc)
        {
            Check("список сцены: поиск", false, "стартовая комната не открыта");
            return;
        }
        _window.Select(null);
        await Frames(1);
        int all = _window.ShownRows.Count;
        static bool Header(ListRow r) => r.Text.StartsWith('▾') || r.Text.StartsWith('▸');

        // 1. the search: a word of a thing's name leaves only rows with that word (and their groups' titles)
        var thing = _window.LevelRows.Keys.OfType<LevelObject>().FirstOrDefault(o => o.Label.Split(' ', '_').Any(w => w.Length >= 4) &&
                                                                                   o.Model?.Contains("torch", StringComparison.OrdinalIgnoreCase) != true);
        string word = thing?.Label.Split(' ', '_').First(w => w.Length >= 4) ?? "—";
        _window.SceneSearch.Text = word;
        await Frames(1);
        var found = _window.ShownRows.Where(r => !Header(r)).ToList();
        bool allHave = found.Count > 0 && found.All(r => r.Text.Contains(word, StringComparison.CurrentCultureIgnoreCase));
        bool thingShown = thing != null && _window.LevelRows.TryGetValue(thing, out var thingRow) && _window.ShownRows.Contains(thingRow);
        _window.SceneSearch.Text = "";
        await Frames(1);
        Check("«Поиск по сцене»: остаются строки с этим словом (и заголовки их групп); пустой поиск — снова все",
            allHave && thingShown && found.Count < all && _window.ShownRows.Count == all,
            $"«{word}»: найдено {found.Count} из {all} строк; объект в списке {thingShown}; после очистки {_window.ShownRows.Count}");

        // 2. one group only; 3. a group folded and unfolded
        var groups = (_window.SceneGroupFilter.ItemsSource as IEnumerable<string>)?.ToList() ?? [];
        string? light = groups.FirstOrDefault(g => g == "Свет") ?? groups.Skip(1).FirstOrDefault();
        _window.SceneGroupFilter.SelectedItem = light;
        await Frames(1);
        var headers = _window.ShownRows.Where(Header).Select(r => r.Text).ToList();
        _window.SceneGroupFilter.SelectedIndex = 0;
        await Frames(1);
        int before = _window.ShownRows.Count;
        string objectsGroup = groups.FirstOrDefault(g => g == "Предметы") ?? groups.Last();
        _window.ToggleGroup(objectsGroup);
        await Frames(1);
        int folded = _window.ShownRows.Count;
        bool arrow = _window.ShownRows.Any(r => Header(r) && r.Text.StartsWith($"▸ {objectsGroup}"));
        _window.ToggleGroup(objectsGroup);
        await Frames(1);
        Check("фильтр «группа»: только она; щелчок по заголовку группы сворачивает её (▸) и разворачивает (▾)",
            light != null && headers.Count == 1 && headers[0].Contains(light) && folded < before && arrow && _window.ShownRows.Count == before,
            $"групп в фильтре {groups.Count - 1}; «{light}» → заголовки {string.Join(", ", headers)}; «{objectsGroup}»: строк {before} → {folded} → {_window.ShownRows.Count}");

        // 4. Ctrl+C, Ctrl+V: a copy of the thing (one more instance), chosen; Ctrl+Z takes it away
        int instances = doc.Instances.Count, edits = doc.Edits;
        object? pasted = null;
        if (thing != null)
        {
            _window.SetSelection([thing]);
            await Frames(1);
            _window.CopySelected();
            _window.Select(null);
            pasted = _window.PasteCopied(move: false);
            await Frames(2);
        }
        bool copied = pasted != null && doc.Instances.Count == instances + 1 && _window.SelectedRecord == pasted && _window.ClipboardCount == 1;

        // 5. the autosave: the unsaved room into userdata\autosave, offered for this project
        var file = _window.Autosave();
        var info = _window.AutosaveFor(StartRoomLevel.ProjectSource, null);
        Check("Ctrl + C, Ctrl + V — копия предмета в комнате (выбрана); автосохранение пишет несохранённую комнату в userdata\\autosave",
            copied && file != null && File.Exists(file) && file.StartsWith(AppPaths.DataDir) && info?.Edits == doc.Edits,
            $"«{thing?.Label}»: экземпляров {instances} → {doc.Instances.Count}; файл {file}; правок в нём {info?.Edits} (в комнате {doc.Edits})");

        // 6. the room opened from the autosave: the copy is there, the room counts as not saved
        _window.OpenStartRoomAutosave();
        bool loaded = await WaitLevel(90);
        var recovered = _window.Document;
        Check("«Открыть автосохранение»: комната с копией, считается несохранённой (Ctrl + S положит в проект)",
            loaded && recovered != null && recovered != doc && recovered.Instances.Count == instances + 1 && recovered.Dirty,
            $"экземпляров {recovered?.Instances.Count} (ждали {instances + 1}), несохранена {recovered?.Dirty}");

        // 7. the snap: steps from where the object was, or onto the grid's nodes; the grid on the floor
        var step = MoveTool.Snap(new Vector3(13, 0, 27), new Vector3(31, 0, -4), 25, false, '\0');
        var node = MoveTool.Snap(new Vector3(13, 0, 27), new Vector3(31, 0, -4), 25, true, '\0');
        var nodeX = MoveTool.Snap(new Vector3(13, 7, 27), new Vector3(31, 5, -4), 25, true, 'X');
        _window.SetSnap(25, true);
        _window.SetGrid(true);
        await Frames(1);
        int lines = _window.GridLines;
        float cell = _window.GridCell;
        _window.SetSnap(10, false);
        int metre = _window.GridLines;
        _window.SetGrid(false);
        await Frames(1);
        Check("«Шаг с Ctrl» 25 см: шагами — Δ (25, 0, 0); к узлам сетки — (50, 0, 25); по оси X — только X; «Сетка на полу» — клетка 25 см, без привязки 1 м",
            step == new Vector3(25, 0, 0) && node == new Vector3(37, 0, -2) && nodeX == new Vector3(37, 5, -4) && cell == 25 && lines == 2 * 81 && metre == 2 * 41 &&
            _window.GridLines == 0,
            $"шагами {step}, к узлам {node} (итог {new Vector3(13, 0, 27) + node}), по X {nodeX}; линий {lines} (клетка {cell}), по 1 м {metre}, выключена {_window.GridLines}");

        // «Справка → Горячие клавиши»: the whole table, the search finds a key
        var keys = _window.ShowHotkeys();
        await Frames(1);
        int allKeys = keys.Shown.Count;
        keys.Search("Num .");
        await Frames(1);
        var numDot = keys.Shown.ToList();
        keys.Search("");
        keys.Close();
        Check("«Справка → Горячие клавиши»: вся таблица; поиск «Num .» — «подлететь к выбранному»",
            allKeys == HotkeysWindow.Table.Count && numDot.Count >= 1 && numDot.Any(r => r.Contains("подлететь к выбранному")),
            $"строк {allKeys}; «Num .» → {string.Join(" ‖ ", numDot)}");

        // the top menus of ТЗ §4.1 (Файл, Правка, Проект, Сцена, Объекты, … Справка)
        var heads = _window.TopMenuHeaders;
        string[] wanted = ["Файл", "Правка", "Проект", "Сцена", "Объекты", "Вид", "Игра", "Редакторы", "Плагины", "Справка"];
        Check("верхние меню по ТЗ §4.1: Файл, Правка, Проект, Сцена, Объекты, Вид, Игра, Редакторы, Плагины, Справка",
            heads.SequenceEqual(wanted), string.Join(", ", heads));

        // «Игра → Журнал игры»: the game's own log of a test copy, its problem lines first (ТЗ §14)
        var copy = Path.Combine(_dir, "gamelog_copy");
        Directory.CreateDirectory(Path.Combine(copy, "Userdata"));
        File.WriteAllText(Eck.Core.Playtest.GameLog.PathOf(copy), "Version: V 0.9.5.2g\r\nAudio Device: OpenAL Soft\r\nUnknown application error\r\n");
        var logText = _window.ShowGameLog(copy);
        Check("«Игра → Журнал игры»: журнал тестовой копии, строка ошибки — первой",
            logText.StartsWith("Строки с ошибками (1):\nUnknown application error") && logText.Contains("Audio Device: OpenAL Soft"),
            logText.Replace('\n', ' '));

        // back: the autosave dropped, the room as it was
        _window.DropAutosave(StartRoomLevel.ProjectSource);
        _window.NewStartRoom();
        await WaitLevel(90);
        Check("автосохранение удаляется; комната снова как была",
            !File.Exists(MainWindow.AutosaveFile(StartRoomLevel.ProjectSource)) && _window.Document is { Dirty: false } back && back.Instances.Count == instances,
            $"файл {File.Exists(MainWindow.AutosaveFile(StartRoomLevel.ProjectSource))}; экземпляров {_window.Document?.Instances.Count}; правок {edits}");
    }
}
