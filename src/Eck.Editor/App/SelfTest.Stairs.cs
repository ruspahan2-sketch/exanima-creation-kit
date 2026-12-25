using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Levels;

namespace Eck.Editor.App;

/// <summary>
/// «Объекты → Лестницы и пандусы…» (0.9.38, ТЗ §5.3 «Лестницы»): the «Ресурсы игры» tab shows the stairs, ramps,
/// steps and ladders of Objlib.rpk; the stair exanima07 places eleven times goes into the start room as furniture,
/// as the game's levels have it; undone.
/// </summary>
public sealed partial class SelfTest
{
    private async Task StairChecks()
    {
        if (!_window.StartRoomOpen || _window.Document is not { } doc)
        {
            Check("«Лестницы и пандусы»", false, "стартовая комната не открыта");
            return;
        }
        await Until(() => _window.Assets.Catalog != null, 60);
        bool shown = _window.ShowStairs();
        await Frames(2);
        var list = _window.Assets.Shown;
        bool allStairs = list.Count >= 40 && list.All(a => a.Path.Package.Equals(LevelScene.Library, StringComparison.OrdinalIgnoreCase) &&
                                                           AssetCatalog.Matches(a, AssetCatalog.StairsSearch));
        var stair = list.FirstOrDefault(a => a.Path.Entry.Equals("stair stna a300", StringComparison.OrdinalIgnoreCase));
        if (stair != null)
            _window.Assets.List.SelectedItem = stair;
        await Frames(3);
        await WindowShot("stairs.png");

        int placements = doc.Placements.Count(), edits = doc.Edits;
        var refused = stair != null ? _window.AddToLevel(stair.Path, StoryStart.Player + new Vector3(0, 0, 250)) : "нет лестницы";
        await Until(() => doc.Placements.Count() == placements + 1, 20);
        var placed = doc.Placements.LastOrDefault();
        bool added = refused == null && doc.Placements.Count() == placements + 1 &&
                     placed?.Name.Text.Equals("stair stna a300", StringComparison.OrdinalIgnoreCase) == true && doc.Edits == edits + 1;
        if (doc.Edits == edits + 1)
            _window.UndoEdit();
        await Frames(1);
        _window.ShowAssets(false);
        await Frames(1);
        Check("«Объекты → Лестницы и пандусы…»: во вкладке «Ресурсы игры» лестницы, пандусы, ступени и приставные лестницы Objlib; " +
              "лестница exanima07 «stair stna a300» ставится в комнату обстановкой одной правкой; отмена убирает её",
            shown && allStairs && stair != null && added && doc.Placements.Count() == placements && doc.Edits == edits,
            $"показано {list.Count} ({string.Join(", ", list.Take(5).Select(a => a.Path.Entry))}…); добавлена: {refused ?? "да"}, " +
            $"обстановки {placements} → {placements + (added ? 1 : 0)}, «{placed?.Name.Text}»; после отмены {doc.Placements.Count()}, правок {doc.Edits}");
    }
}
