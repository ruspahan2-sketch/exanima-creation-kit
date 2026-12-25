using System.Numerics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;

namespace Eck.Editor.App;

/// <summary>
/// What a chest holds and how a door is locked (0.9.0), in exanima01 opened from the self-test's project, through
/// the panel's own controls: the chest nearest the start loses its first thing (✕) and gets a Stage Sword from
/// «＋ положить…», then stands by the start point (the project is the one checked in the game); the nearest locked
/// door is unlocked and given another key, and Ctrl+Z puts it back; undo to the byte, redo, save.
/// </summary>
public sealed partial class SelfTest
{
    private async Task ObjectTemplateChecks()
    {
        var level = _window.OpenedLevel;
        var doc = _window.Document;
        var globals = _window.Globals;
        if (level == null || doc?.LevelTemplates is not { } db || globals == null)
        {
            Check("«Содержимое» сундука", false, "уровня нет");
            return;
        }
        var before = doc.Write();
        int edits0 = doc.Edits;
        var chest = level.Objects.Where(o => o.Instance.UsesLevelTemplate && db.Part(o.Instance.TemplateId, RdbPart.Container) != null)
            .OrderBy(o => Vector3.Distance(o.Position, StoryStart.Player)).FirstOrDefault();
        var chestPart = _window.World.Items.FirstOrDefault(i => chest != null && ReferenceEquals(i.Tag, chest));
        if (chest == null || chestPart == null)
        {
            Check("«Содержимое» сундука", false, "сундука у начала нет");
            return;
        }
        List<ContainerEntry> Entries() => ContainerPart.Entries(doc.LevelTemplates!.Part(chest.Instance.TemplateId, RdbPart.Container)!);
        List<StackPanel> Rows() => _window.PropertyLines.OfType<StackPanel>().Where(s => s.Children.OfType<Button>().Any(b => b.Content as string == "✕")).ToList();
        ComboBox? AddList() => _window.PropertyLines.OfType<ComboBox>().FirstOrDefault(c => c.PlaceholderText == "＋ положить…");
        bool Header(string text) => _window.PropertyLines.OfType<TextBlock>().Any(t => t.Text == text);

        // 1. chosen: the things it holds, each with ✕, and the list to put one more
        _window.Select(chestPart);
        await Frames(2);
        var entries0 = Entries();
        uint ref0 = chest.Instance.Ref;
        Check("«Содержимое» выбранного сундука: вещи с ✕ и список «＋ положить…»", Header("Содержимое") && Rows().Count == entries0.Count &&
                                                                                AddList()?.ItemsSource is IReadOnlyList<string> { Count: > 100 },
            $"«{chest.Label}» L{chest.Instance.TemplateId}, до начала {Vector3.Distance(chest.Position, StoryStart.Player):0} см; вещей {entries0.Count}, строк {Rows().Count}; " +
            $"в списке {(AddList()?.ItemsSource as IReadOnlyList<string>)?.Count}");

        // 2. ✕ takes the first thing out; a Stage Sword put in from the list; the chest keeps its template
        Rows().FirstOrDefault()?.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(2);
        bool out1 = Entries().SequenceEqual(entries0.Skip(1));
        bool put = false;
        if (AddList() is { ItemsSource: IReadOnlyList<string> labels } add)
        {
            int k = labels.ToList().FindIndex(l => l.StartsWith("Stage Sword"));
            if (k >= 0)
            {
                add.SelectedIndex = k;
                await Frames(2);
                put = true;
            }
        }
        var entries1 = Entries();
        string Name(uint r) => LevelObjects.DescribeRef(r, doc.File, globals).Label;
        Check("✕ вынимает вещь, «＋ положить…» кладёт Stage Sword; шаблон сундука свой, тот же",
            out1 && put && entries1.Count == entries0.Count && Name(entries1[^1].Ref).StartsWith("Stage Sword") && chest.Instance.Ref == ref0 &&
            Rows().Count == entries1.Count && _window.SelectedRecord == chest.Instance,
            $"теперь: {string.Join("; ", entries1.Select(e => e.IsEmpty ? "пусто" : Name(e.Ref)))}");

        // 3. the chest by the start point, up the screen of the game's camera (−X): the project checked in the game
        var fields = _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>()).ToList();
        var target = StoryStart.Player + new Vector3(-170, 0, 0);
        if (fields.Count >= 4)
        {
            Type(fields[0], target.X);
            Type(fields[2], target.Z);
        }
        await Frames(1);
        Check("сундук с мечом поставлен у точки начала (поля X, Z)", Vector3.Distance(chest.Position with { Y = 0 }, target with { Y = 0 }) < 0.2f,
            $"({chest.Position.X:0}, {chest.Position.Z:0})");
        _window.ScrollPropertiesToEnd();
        await Frames(2);
        await WindowShot("window_chest.png");

        // 4. the nearest locked door with a key: «Заперта» off, another key; Ctrl+Z twice puts it back
        var door = level.Objects.Where(o => o.Instance.UsesLevelTemplate && (o.Instance.Variant & 1) != 0 &&
                                            db.Part(o.Instance.TemplateId, RdbPart.Door) is { } d && DoorPart.Key(d) != 0)
            .OrderBy(o => Vector3.Distance(o.Position, StoryStart.Player)).FirstOrDefault();
        var doorPart = _window.World.Items.FirstOrDefault(i => door != null && ReferenceEquals(i.Tag, door));
        if (door != null && doorPart != null)
        {
            uint variant0 = door.Instance.Variant, doorRef0 = door.Instance.Ref;
            uint key0 = DoorPart.Key(db.Part(door.Instance.TemplateId, RdbPart.Door)!);
            var templates0 = doc.File.ObjectDb!.Templates!.ToArray();
            _window.Select(doorPart);
            await Frames(2);
            var locked = _window.PropertyLines.OfType<CheckBox>().FirstOrDefault();
            var keyList = _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<ComboBox>()).FirstOrDefault();
            string shown = keyList?.SelectedItem as string ?? "";
            bool panel = Header("Замок") && locked?.IsChecked == true && shown == Name(key0);
            if (locked != null)
                locked.IsChecked = false;
            await Frames(2);
            bool unlocked = (door.Instance.Variant & 1) == 0;
            keyList = _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<ComboBox>()).FirstOrDefault();
            string other = "";
            if (keyList?.ItemsSource is IReadOnlyList<string> keys)
            {
                int k = keys.ToList().FindIndex(l => l.StartsWith("Key (") && l != shown);
                if (k >= 0)
                {
                    other = keys[k];
                    keyList.SelectedIndex = k;
                    await Frames(2);
                }
            }
            uint key1 = DoorPart.Key(doc.LevelTemplates!.Part(door.Instance.TemplateId, RdbPart.Door)!);
            Check("«Замок» двери: галочка «Заперта» снимает запирание, список «Ключ» меняет ключ",
                panel && unlocked && other != "" && Name(key1) == other && door.Instance.Ref == doorRef0,
                $"«{door.Label}» L{door.Instance.TemplateId}, до начала {Vector3.Distance(door.Position, StoryStart.Player):0} см; " +
                $"ключ «{shown}» → «{Name(key1)}»; заперта: {(variant0 & 1) != 0} → {(door.Instance.Variant & 1) != 0}");
            _window.UndoEdit();
            _window.UndoEdit();
            await Frames(2);
            Check("Ctrl+Z дважды: дверь снова заперта, ключ прежний", door.Instance.Variant == variant0 &&
                                                                    doc.File.ObjectDb!.Templates!.AsSpan().SequenceEqual(templates0) &&
                                                                    _window.PropertyLines.OfType<CheckBox>().FirstOrDefault()?.IsChecked == true,
                $"variant 0x{door.Instance.Variant:X}, ключ «{Name(DoorPart.Key(doc.LevelTemplates!.Part(door.Instance.TemplateId, RdbPart.Door)!))}»");
        }
        else
        {
            Check("«Замок» двери", false, "запертой двери с ключом нет");
        }

        // 5. undo everything: the level byte for byte; redo; saved into the project with the sword in the chest
        int edits = doc.Edits;
        while (doc.Edits > edits0 && doc.CanUndo)
            _window.UndoEdit();
        await Frames(1);
        bool same = doc.Write().AsSpan().SequenceEqual(before);
        Check("Ctrl+Z до конца: сундук и дверь как были, байт в байт", same && Entries().SequenceEqual(entries0),
            $"правок отменено {edits - edits0}; файл {(same ? "совпадает" : "отличается")}");
        while (doc.CanRedo)
            _window.RedoEdit();
        await Frames(1);
        bool saved = _window.SaveLevel();
        var reread = RfcReader.Parse(doc.Write());
        var table = RdbDatabase.Parse(reread.ObjectDb!.Templates!);
        var inFile = ContainerPart.Entries(table.Part(chest.Instance.TemplateId, RdbPart.Container)!);
        Check("Ctrl+S: сундук с мечом в проекте", saved && !doc.Dirty && inFile.SequenceEqual(entries1) &&
                                                 reread.ObjectDb!.Instances.Any(i => i.Ref == ref0 && Vector3.Distance(i.Position with { Y = 0 }, target with { Y = 0 }) < 0.2f),
            $"в файле: {string.Join("; ", inFile.Select(e => e.IsEmpty ? "пусто" : Name(e.Ref)))}");
        _window.Select(null);
    }
}
