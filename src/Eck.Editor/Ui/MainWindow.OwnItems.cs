using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// Items of the project's own (spec §7.1, 0.9.49) in the library: «＋ Свой предмет из этого» makes a copy of any item
/// of the game with its own name; its description, numbers, look, kind of weapon and model are changed below. They are in the
/// lists beside the game's: lie in levels, in chests, in creatures' hands, open doors.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// The project's own items are put into the item base the editor works with (<see cref="ItemEdits.Show(GameData, ItemEdits)"/>); when
    /// something of them changed, the lists and the things of the open level follow.
    /// </summary>
    private void FollowOwnItems()
    {
        if (_game is not { } game)
            return;
        try
        {
            if (!ItemEdits.Show(game, CurrentItemEdits()))
                return;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
        {
            Log.Error("items", "Свои предметы не показаны", ex);
            _status.Text = "Свои предметы не показаны: " + ex.Message;
            return;
        }
        var globals = LevelObjects.Globals.Load(game);
        if (_globals != null)
            _globals = globals;
        // the lists of a creature's things are made of it anew when they are shown
        _weapons = _shieldsAndWeapons = _apparel = _bagThings = _heroThings = null;
        ForgetThingRows();
        if (_itemEntries != null)
        {
            _itemGlobals = globals;
            _itemEntries = ItemCatalog.List(globals);
            RefreshPalette(items: true);
        }
        if (_level is { } level)
            RedrawThings(reference => IsOwnItem(reference, level.File));
    }

    /// <summary>
    /// The things of the open level <paramref name="which"/> tells of are read and built anew: those that lie in it, those
    /// creatures wear and hold.
    /// </summary>
    private void RedrawThings(Func<uint, bool> which)
    {
        if (_level is not { } level || _globals is not { } globals)
            return;
        bool changed = false;
        foreach (var o in level.Objects.Where(o => which(o.Instance.Ref)).ToList())
        {
            o.Take(LevelObjects.Describe(level.File, o.Instance, globals));
            foreach (var item in _world.Items.Where(i => ReferenceEquals(i.Tag, o)).ToList())
                RemoveItem(item);
            if (_builder?.AddLevelObject(o, o.Matrix, LevelView.LayerOf(o)) == true)
                _syncEntries.Add(o);
            changed = true;
        }
        foreach (var marker in level.Markers.Where(m => m.Worn.Concat(m.Hands).Any(which)).ToList())
        {
            RebuildCreature(marker);
            _world.Touch();
        }
        if (changed)
        {
            FillLevelList(level);
            MarkInList(_selectedEntry);
            _world.Touch();
        }
        _view.Redraw();
        RefreshSelectionPanel();
    }

    /// <summary>The own item a thing of the level is: by its own number or the source of its template; 0 — none.</summary>
    private static uint OwnItemOf(RfcObjectInstance instance, RfcFile level)
    {
        if (instance.UsesOtherBase)
            return 0;
        uint id = instance.TemplateId;
        if (instance.UsesLevelTemplate)
        {
            if (level.ObjectDb?.Templates is not { } t)
                return 0;
            id = LoadedPart.SourceOf(id, RdbDatabase.Parse(t));
        }
        return id >= ItemEdits.FirstOwn ? id : 0;
    }

    private static bool IsOwnItem(uint reference, RfcFile level) =>
        reference != 0 && OwnItemOf(new RfcObjectInstance { Ref = reference }, level) != 0;

    /// <summary>Makes an own item of the shown one; the new item is chosen, its name ready to be typed. Null — it cannot be made.</summary>
    public OwnItem? AddOwnItem(uint from)
    {
        if (_itemGlobals is not { } globals || _game == null)
            return null;
        var project = EnsureProject();
        if (CurrentItemEdits() is not { } edits)
            return null;
        try
        {
            var title = edits.TitleOf(from) ?? ItemCatalog.Title(globals, from);
            var taken = new HashSet<string>(edits.Items.Select(i => i.Title ?? ""), StringComparer.OrdinalIgnoreCase);
            int n = 2;
            while (taken.Contains($"{title} {n}"))
                n++;
            string name = $"{title} {n}";
            if (GameText.Problem(name, ItemEdits.TitleMax, false) != null)
                name = $"Item {n}";
            var own = edits.AddOwn(project, globals, from, name);
            SaveItemEdits(edits, $"Свой предмет «{name}» (G{own.Id}) сделан из «{title}»");
            FollowOwnItems();
            ShowItem(own.Id);
            // the first thing to do with it is to name it
            if (_itemPanel.Children.OfType<StackPanel>().SelectMany(p => p.Children).OfType<TextBox>().FirstOrDefault(b => b.Tag as string == "title") is { } box)
            {
                box.Focus();
                box.SelectAll();
            }
            return own;
        }
        catch (ArgumentException ex)
        {
            _status.Text = "Свой предмет не сделан: " + ex.Message;
            return null;
        }
    }

    /// <summary>Takes an own item out of the project unless something of its levels is it. Returns why not; null — it is out.</summary>
    public string? RemoveOwnItem(uint id)
    {
        if (_project is not { } project || _game is not { } game || CurrentItemEdits() is not { } edits || edits.OwnOf(id) is not { } own)
            return null;
        string title = edits.TitleOf(id) ?? own.Name;
        var uses = ItemEdits.UsesOf(game, project, id);
        if (_doc is { Dirty: true } doc && ItemEdits.CountIn(doc.File, id) is > 0 and var here)
            uses.Add($"открытый уровень — {here}");
        if (uses.Count > 0)
        {
            _status.Text = $"«{title}» есть в уровнях: {string.Join(", ", uses.Distinct())}. Сначала уберите его оттуда.";
            return _status.Text;
        }
        edits.RemoveOwn(id);
        SaveItemEdits(edits, $"Свой предмет «{title}» убран из проекта; прежний items.json — в папке backups");
        FollowOwnItems();
        ShowItem(own.From);
        return null;
    }

    /// <summary>What only an own item has: where it is from, its model, kind and hold, look.</summary>
    private void AddOwnItemControls(uint id, OwnItem own, ItemEdits edits, LevelObjects.Globals globals, string title)
    {
        var db = globals.Database;
        void Change(string text)
        {
            SaveItemEdits(edits, $"«{title}»: {text}");
            FollowOwnItems();
            ShowItem(id);
        }
        var weapon = db.Part(id, RdbPart.Weapon);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("92,*"), Margin = new Thickness(0, 2, 0, 2) };
        void Row(string label, Control field, string tip)
        {
            var text = Ui.Text(label, 12);
            text.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(text, tip);
            ToolTip.SetTip(field, tip);
            Grid.SetRow(text, grid.RowDefinitions.Count);
            Grid.SetRow(field, grid.RowDefinitions.Count);
            Grid.SetColumn(field, 1);
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Children.Add(text);
            grid.Children.Add(field);
        }
        // a garment has its cut: the model is for the rest
        if (ItemEdits.CannotHaveModel(db, own) == null)
        {
            var models = _own.Models.OrderBy(m => m.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            var names = new List<string> { (db.Model(own.From)!.StartsWith('@') ? "из деталей, как у" : "как у") + $" «{ItemCatalog.Title(globals, own.From)}»" };
            names.AddRange(models.Select(m => $"своя: {m.Title}"));
            int at = own.Model == null ? 0 : models.FindIndex(m => m.Name.Equals(own.Model, StringComparison.OrdinalIgnoreCase)) + 1;
            var box = Choice(names, at, k =>
            {
                own.Model = k == 0 ? null : models[k - 1].Name;
                Change(k == 0 ? "модель — как в игре" : $"модель «{models[k - 1].Title}»");
            });
            box.Tag = "own-item-model";
            box.Margin = new Thickness(4, 1, 0, 1);
            Row("Модель", box, "Своя модель проекта: «Объекты → Своя модель из файла…» или «Простая форма». Оружие рисуют стоймя: ноль модели — место, за которое его держат, " +
                "клинок смотрит вверх, лезвия — влево и вправо. Докуда оно достаёт, игра считает по верху модели");
        }
        if (weapon != null)
        {
            uint now = WeaponKinds.Of(weapon);
            var kinds = WeaponKinds.All.ToList();
            int at = kinds.FindIndex(k => k.Code == now);
            var names = kinds.Select(k => k.Title).ToList();
            if (at < 0)
            {
                names.Insert(0, $"как у исходного (0x{now:X})");
                kinds.Insert(0, (now, names[0], ""));
                at = 0;
            }
            uint source = WeaponKinds.Of(db.Part(own.From, RdbPart.Weapon) ?? weapon);
            var box = Choice(names, at, k =>
            {
                own.Kind = kinds[k].Code == source ? null : kinds[k].Code;
                Change($"тип — {names[k]}");
            });
            box.Tag = "own-item-kind";
            box.Margin = new Thickness(4, 1, 0, 1);
            Row("Тип и хват", box, string.Join("\n", kinds.Where(k => k.Hint.Length > 0).Select(k => $"{k.Title}: {k.Hint}")) +
                                   "\n\nПо типу игра выбирает стойку, замахи и куда вложить вещь; одной рукой — свободна вторая для щита или факела");
        }
        if (grid.Children.Count > 0)
            _itemPanel.Children.Add(grid);
        if (HasLook(id))
        {
            _itemPanel.Children.Add(Ui.Text("Вид", 14, Ui.Accent, FontWeight.SemiBold));
            AddLookControls(_itemPanel, id, title, (record, _, text) =>
            {
                var part = weapon != null ? RdbPart.Weapon : RdbPart.Apparel;
                own.LookBytes = TemplateRecord.Part(record, part);
                // quality and wear are a part of the look here: a number set before would cover it
                edits.Set(id, title, "quality", null);
                edits.Set(id, title, "wear", null);
                SaveItemEdits(edits, text);
                FollowOwnItems();
                ShowItem(id);
            });
            if (own.Look != null)
                _itemPanel.Children.Add(Ui.Button("Вид — как у исходного", () =>
                {
                    own.Look = null;
                    Change("вид — как у исходного");
                }, "Забыть свои детали, материалы, краски и износ"));
        }
    }
}
