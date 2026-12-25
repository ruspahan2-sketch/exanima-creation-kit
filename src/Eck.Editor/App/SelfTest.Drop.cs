using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;

namespace Eck.Editor.App;

/// <summary>
/// «Объекты → Уронить по физике (приближённо)» (0.9.31, ТЗ §10.2): a thing of the open level lifted 60 cm falls back by
/// the kit's calculation, lands, and the new place is one edit (Ctrl + Z — back to the lifted place, again — to the
/// game's); the fall is played in the view and ends where the level says; a door on its hinges is not dropped.
/// </summary>
public sealed partial class SelfTest
{
    private async Task DropChecks()
    {
        if (_window.Document is not { } doc)
        {
            Check("«Уронить по физике»", false, "уровень не открыт");
            return;
        }
        string? hinged = null;
        int tried = 0;
        var why = new List<string>();
        // things first (the level's objects), then the placed decor (a loose stone has a body too)
        var entries = _window.LevelRows.Keys.OfType<LevelObject>().Where(o => doc.Contains(o.Instance)).Select(o => (Entry: (object)o, Record: (object)o.Instance))
            .Concat(_window.LevelRows.Keys.OfType<RfcPlacement>().Where(doc.Contains).Select(p => (Entry: (object)p, Record: (object)p))).ToList();
        foreach (var (thing, record) in entries)
        {
            _window.SetSelection([thing]);
            await Frames(1);
            if (!_window.CanDropSelected)
                continue;
            tried++;
            var game = LevelDocument.MatrixOf(record);
            int edits = doc.Edits;
            bool dirty = doc.Dirty;
            var lifted = game * Matrix4x4.CreateTranslation(0, 60, 0);
            doc.Move(record, lifted, "проверка: поднять на 60 см");
            await Frames(1);
            _window.View.FrameSelection();
            await Frames(20);
            var outcomes = _window.DropSelected();
            var o = outcomes.FirstOrDefault();
            if (o is not { Moved: true, Result: { } r })
            {
                if (o?.Skipped?.Contains("связ") == true)
                    hinged ??= $"«{o.Name}»: {o.Skipped}";
                else if (why.Count < 6)
                    why.Add(o == null ? "ничего" : $"«{o.Name}»: {o.Skipped ?? "не опёрся"} ({o.Result?.Seconds:0.0} с, {o.Result?.Fell:0} см)");
                doc.Undo();
                await Frames(1);
                continue;
            }
            bool playing = _window.DropPlaying;
            await Frames(14);
            await Shot("physics_drop.png");
            await Until(() => !_window.DropPlaying, 20);
            await Frames(1);
            var now = LevelDocument.MatrixOf(record);
            var items = _window.World.Items.Where(i => ReferenceEquals(i.Tag, thing)).ToList();
            bool shown = items.Count > 0 && items.All(i => Near(i.World, i.Local * now));
            float fell = lifted.Translation.Y - now.Translation.Y;
            Check("«Уронить по физике»: предмет уровня, поднятый на 60 см, падает по своим шарам и центру масс и ложится; новое место — одна правка; падение показано в виде и кончается там, где запись",
                playing && shown && fell > 30 && r.Supported && Near(now, r.Final) && doc.Edits == edits + 2 && doc.UndoText?.StartsWith("Уронить по физике") == true &&
                _window.StatusText.Contains("приближённый расчёт комплекта"),
                $"«{o.Name}»: упал на {fell:0.#} см (от места в игре {now.Translation.Y - game.Translation.Y:+0.#;-0.#;0} см), за {r.Seconds:0.00} с, " +
                $"лёг: {r.Settled}, кадров {r.Frames.Count}; проигрывалось: {playing}; правок {doc.Edits - edits}, «{doc.UndoText}»; {_window.StatusText}");

            doc.Undo();
            await Frames(1);
            bool backLifted = Near(LevelDocument.MatrixOf(record), lifted);
            doc.Undo();
            await Frames(1);
            bool backGame = Near(LevelDocument.MatrixOf(record), game) && doc.Edits == edits && doc.Dirty == dirty;
            Check("Ctrl + Z — предмет снова в поднятом месте, ещё раз — на месте из игры",
                backLifted && backGame, $"поднятое: {backLifted}, как в игре: {backGame}; правок {doc.Edits} (было {edits})");
            if (hinged == null)
            {
                // a door: its body hangs on links — not dropped, nothing changes
                foreach (var door in _window.LevelRows.Keys.OfType<LevelObject>().Where(x => doc.Contains(x.Instance) &&
                             x.Model?.Contains("door", StringComparison.OrdinalIgnoreCase) == true).Take(10))
                {
                    _window.SetSelection([door]);
                    await Frames(1);
                    if (_window.CanDropSelected)
                        continue;
                    int before = doc.Edits;
                    var d = _window.DropSelected().FirstOrDefault();
                    if (d?.Skipped?.Contains("связ") == true && doc.Edits == before)
                    {
                        hinged = $"«{d.Name}»: {d.Skipped}";
                        break;
                    }
                }
            }
            Check("дверь на петлях не роняется: её тело висит на связях — уровень не меняется", hinged != null, hinged ?? "двери с телом на связях не нашлось");
            _window.Select(null);
            return;
        }
        _window.Select(null);
        Check("«Уронить по физике»", false, $"в уровне не нашлось предмета, который падает (с телом без связей {tried}): {string.Join("; ", why)}; {hinged}");
    }

    private static bool Near(Matrix4x4 a, Matrix4x4 b)
    {
        for (int i = 0; i < 4; i++)
        for (int j = 0; j < 4; j++)
        {
            if (Math.Abs(a[i, j] - b[i, j]) > 0.01f)
                return false;
        }
        return true;
    }
}
