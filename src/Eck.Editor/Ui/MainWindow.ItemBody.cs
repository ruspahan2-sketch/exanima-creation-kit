using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Items;
using Eck.Core.Levels;

namespace Eck.Editor.Ui;

/// <summary>
/// What a garment covers on the body (spec §7.3, 0.9.49) in the «Предметы» tab: the parts of the body in rows, the right and
/// the left side apart; and who can wear it.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>«Что закрывает на теле, %» of a garment: a box for every part of the body (tags — the keys of the numbers).</summary>
    private void AddBodyCovers(uint id, string title, byte[] record, ItemEdits edits)
    {
        var stats = ItemStats.Of(record).Where(s => s.IsBodyPart).ToDictionary(s => s.Key);
        if (stats.Count == 0 || _game is not { } game)
            return;
        var head = Ui.Text(stats.Values.First().Group, 14, Ui.Accent, FontWeight.SemiBold);
        head.Margin = new Thickness(0, 6, 0, 0);
        _itemPanel.Children.Add(head);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,64,64,Auto") };
        void Put(Control c, int row, int column)
        {
            Grid.SetRow(c, row);
            Grid.SetColumn(c, column);
            grid.Children.Add(c);
        }
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Put(Ui.Text("справа", 11, Ui.Dim), 0, 1);
        Put(Ui.Text("слева", 11, Ui.Dim), 0, 2);
        foreach (var (name, right, left) in ItemStats.BodyParts)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = Ui.Text(name, 12);
            label.VerticalAlignment = VerticalAlignment.Center;
            Put(label, row, 0);
            var sides = (left == 0 ? new[] { right } : [right, left]).Select(p => stats.GetValueOrDefault($"part_{p}")).OfType<ItemStat>().ToList();
            for (int k = 0; k < sides.Count; k++)
                Put(CoverBox(id, title, sides[k], ItemStats.ReadShown(record, sides[k])!.Value, edits), row, 1 + k);
            if (sides.All(s => edits.Get(id, s.Key) == null))
                continue;
            var reset = new Button { Content = "↺", Padding = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            ToolTip.SetTip(reset, "Вернуть как в игре: " + string.Join(" и ", sides.Select(s => ItemStats.ReadShown(record, s))));
            reset.Click += (_, _) => Later(() =>
            {
                foreach (var s in sides)
                    edits.Set(id, title, s.Key, null);
                SaveItemEdits(edits, $"«{title}»: {name.ToLowerInvariant()} — как в игре");
                ShowItem(id);
            });
            Put(reset, row, 3);
        }
        _itemPanel.Children.Add(grid);
        var wear = RaceTable.Load(game).Values.Where(r => r.WearsThings).OrderBy(r => r.Id).ToList();
        var fits = Ui.Text("Число — с какой вероятностью удар в это место встретит защиту вещи; вещи одна поверх другой складываются. " +
                           $"Носят: {string.Join(", ", wear.Where(r => r.Size == 1f).Select(r => RaceStats.TitleOf(r.Id, r.Name).Split(" (")[0].ToLowerInvariant()))}; " +
                           "по мужской, женской, полной и худой фигуре вещь подгоняет игра. На теле огра она рвётся (проверено в игре).", 11, Ui.Dim);
        fits.Tag = "item-wearers";
        _itemPanel.Children.Add(fits);
    }

    private TextBox CoverBox(uint id, string title, ItemStat stat, int game, ItemEdits edits)
    {
        int? mine = edits.Get(id, stat.Key);
        var box = new TextBox
        {
            Text = (mine ?? game).ToString(CultureInfo.InvariantCulture), Width = 58, Margin = new Thickness(0, 1), Tag = stat.Key,
            HorizontalContentAlignment = HorizontalAlignment.Right, HorizontalAlignment = HorizontalAlignment.Left,
        };
        if (mine != null)
            box.Foreground = Ui.Accent;
        ToolTip.SetTip(box, $"{stat.Label}. {stat.Tip}. В игре — {game}. Enter — записать в проект.");
        void Apply()
        {
            if (!int.TryParse((box.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) || v < stat.Min || v > stat.Max)
            {
                _status.Text = $"{stat.Label}: нужно целое число {stat.Min}…{stat.Max}";
                box.Text = (edits.Get(id, stat.Key) ?? game).ToString(CultureInfo.InvariantCulture);
                return;
            }
            int? value = v == game ? null : v;
            if (edits.Get(id, stat.Key) == value)
                return;
            edits.Set(id, title, stat.Key, value);
            SaveItemEdits(edits, $"«{title}»: {stat.Label.ToLowerInvariant()} — {v} %" + (value == null ? " (как в игре)" : $" (в игре {game})"));
            Later(() => ShowItem(id));
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            Apply();
            e.Handled = true;
        };
        box.LostFocus += (_, _) => Apply();
        return box;
    }

    /// <summary>The model of an item as it lies, in «Физика предметов»: its mass and material; null — it has no file of the game.</summary>
    private AssetPath? ItemBodyPath(uint id, LevelObjects.Globals globals) =>
        globals.Database.Model(id) is { Length: > 0 } model && !model.StartsWith('@') && _game?.FindEntry(new AssetPath(LevelObjects.Library, model)) != null
            ? new AssetPath(LevelObjects.Library, model) : null;
}
