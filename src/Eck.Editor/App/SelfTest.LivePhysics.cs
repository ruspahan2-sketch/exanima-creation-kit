using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// The «Физика» mode (0.9.50) with the mouse as the user has it: turning it on moves nothing; a weapon taken from the floor and let
/// go 2 m aside falls and lies there, one edit; a thing put over a chest comes to rest on it; the zombie is lifted and stands where
/// it is let go; nothing goes through a wall; Ctrl+Z puts each back.
/// </summary>
public sealed partial class SelfTest
{
    /// <param name="game">In a level of the game too (opening it takes a while).</param>
    private async Task LivePhysicsChecks(bool game)
    {
        if (_window.Game is not { } data)
            return;
        var before = _window.Project;
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Физика мышью"), "Физика мышью", data.Install));
        _window.NewStartRoom();
        await WaitLevel(90);
        var view = _window.View;
        if (_window.Document is not { } doc)
        {
            Check("режим «Физика»", false, "нет уровня");
            return;
        }
        LevelObject Named(string name) => _window.OpenedLevel!.Objects.First(o => o.Label.Contains(name, StringComparison.OrdinalIgnoreCase));
        (Vector3 Min, Vector3 Max) Box(object entry)
        {

            var parts = _window.World.Items.Where(i => ReferenceEquals(i.Tag, entry)).ToList();
            return (parts.Select(i => i.WorldBounds.Min).Aggregate(Vector3.Min), parts.Select(i => i.WorldBounds.Max).Aggregate(Vector3.Max));
        }
        Vector3 Middle(object entry) => (Box(entry).Min + Box(entry).Max) / 2;
        static string NameOf(object entry) => entry is LevelObject o ? o.Label : entry.GetType().Name;
        // a box of the kit to put things on, beside the character
        _window.AddShape(ShapeKind.Box, StoryStart.Player + new Vector3(-230, 0, 260));
        await Until(() => doc.Placements.Any(p => p.Name.Text.StartsWith("my", StringComparison.OrdinalIgnoreCase)) && !_window.OwnModelsBusy && _window.Builder?.Pending == 0, 30);
        await Until(() => _window.SelectedRecord is RfcPlacement, 10);
        var table = _window.SelectedRecord!;
        _window.ShowAssets(false);
        await Frames(3);

        // 1. on: things and creatures can be taken, nothing has moved
        var places = doc.Instances.Cast<object>().Concat(doc.Creatures).ToDictionary(r => r, r => LevelDocument.MatrixOf(r), ReferenceEqualityComparer.Instance);
        int edits = doc.Edits;
        _window.SetPhysics(true);
        await Task.Delay(400);
        _window.RunLive(1);
        await Frames(2);
        Check("«Физика» включена: вещи и существа — тела, само ничего не сдвинулось", _window.PhysicsOn && _window.LiveThings >= 8 && !_window.LiveMoves && doc.Edits == edits &&
                                                                                    places.All(p => LevelDocument.MatrixOf(p.Key) == p.Value), $"тел {_window.LiveThings}; {_window.StatusText}");
        if (!_window.PhysicsOn)
            return;

        // a view from above and aside on the middle of the room
        _window.FreeCameraHere();
        view.Frame(StoryStart.Player - new Vector3(380, 0, 380), StoryStart.Player + new Vector3(260, 160, 260), keepAngle: true, animate: false);
        await Frames(3);
        // drags what is at a point of the scene to another one in small steps, time going on; the button let go, all comes to rest
        async Task<float> Carry(Vector3 from, Vector3 to, int wheel = 0, string? shot = null)
        {
            var (p, q) = (view.ToScreen(from) ?? default, view.ToScreen(to) ?? default);
            Raise(view, InputElement.PointerPressedEvent, p, PointerUpdateKind.LeftButtonPressed, KeyModifiers.None);
            for (int i = 1; i <= 30; i++)
            {
                Raise(view, InputElement.PointerMovedEvent, p + (q - p) * (i / 30.0), PointerUpdateKind.Other, KeyModifiers.None, MouseButton.Left);
                _window.RunLive(0.05f);
            }
            _window.RunLive(0.8f);
            if (_window.SelectedEntry is { } taken)
                Note("в руке перед тем, как отпустить", $"{NameOf(taken)} {Middle(taken)}, рука {_window.LiveHand}, цель {to}");
            if (shot != null)
            {
                await Frames(2);
                await Shot(shot);
            }
            Raise(view, InputElement.PointerReleasedEvent, q, PointerUpdateKind.LeftButtonReleased, KeyModifiers.None, MouseButton.Left);
            float took = _window.RunLive(12);
            await Frames(2);
            return took;
        }

        // 2. a hammer from the floor to another place of it; it is thin: a point a few pixels aside of it means it too
        var hammer = Named("Hammer");
        bool On(Point p) => ReferenceEquals(view.PickAt(p)?.Item.Tag, hammer);
        var middle = view.ToScreen(Middle(hammer)) ?? default;
        var beside = Enumerable.Range(0, 31 * 31).Select(k => middle + new Avalonia.Vector(2 * (k % 31) - 30, 2 * (k / 31) - 30))
            .Where(p => !On(p) && new Avalonia.Vector[] { new(5, 0), new(-5, 0), new(0, 5), new(0, -5) }.Any(v => On(p + v))).ToList();
        int meant = beside.Count(p => ReferenceEquals(_window.MeantAt(p)?.Item.Tag, hammer));
        Check("мимо молота на пять точек экрана — всё равно молот", beside.Count > 10 && meant == beside.Count, $"{meant} из {beside.Count}");
        var start = LevelDocument.MatrixOf(hammer.Instance);
        var goal = StoryStart.Player + new Vector3(120, 0, 180);
        edits = doc.Edits;
        float seconds = await Carry(Middle(hammer), goal, shot: "live_hammer_held.png");
        var (min, max) = Box(hammer);
        Check("молот взят мышью, перенесён и отпущен: упал и лежит на полу там, куда вели", Vector2.Distance(new(Middle(hammer).X, Middle(hammer).Z), new(goal.X, goal.Z)) < 70 &&
                                                                                        MathF.Abs(min.Y) < 2.5f && max.Y < 40 && doc.Edits == edits + 1 && !_window.LiveMoves,
            $"от цели {Vector2.Distance(new(Middle(hammer).X, Middle(hammer).Z), new(goal.X, goal.Z)):0} см, низ {min.Y:0.0}, верх {max.Y:0.0} см, улёгся за {seconds:0.0} с, правок {doc.Edits - edits}; {_window.StatusText}");
        await Shot("live_hammer.png");
        var blow = _window.LastBlow;
        Check("молот, упав на пол, лязгнул: звук железа, громкость и высота — от скорости и веса", blow is { Gain: > 0.05f and <= 1.5f, Pitch: > 0.3f and < 1.5f } b0 &&
                                                                                          b0.Sound.Entry.StartsWith("mt", StringComparison.OrdinalIgnoreCase), $"{blow}");

        // 3. onto the box a metre high: the pointer over its top is enough
        var top = Box(table).Max.Y;
        await Carry(Middle(hammer), new Vector3(Middle(table).X, top, Middle(table).Z));
        (min, max) = Box(hammer);
        Check("молот положен на коробку: лежит на ней", MathF.Abs(min.Y - top) < 2.5f && !_window.LiveMoves, $"верх коробки на {top:0.0} см, низ молота {min.Y:0.0}, верх {max.Y:0.0}");
        await Shot("live_on_box.png");

        // 4. the zombie: lifted, let go aside, stands upright where it was let go
        var zombie = doc.Creatures[0];
        var (zAt, zYaw) = (zombie.Position, zombie.Yaw);
        edits = doc.Edits;
        await Carry(zAt + new Vector3(0, 110, 0), zAt + new Vector3(150, 0, 90), shot: "live_zombie_held.png");
        var went = zombie.Position - zAt;
        Check("зомби взят мышью и поставлен рядом: стоит на полу, не наклонился", new Vector2(went.X, went.Z).Length() is > 90 and < 260 && MathF.Abs(zombie.Position.Y) < 3 &&
                                                                              MathF.Abs(zombie.Yaw - zYaw) < 0.02f && doc.Edits == edits + 1,
            $"сдвинут на ({went.X:0}, {went.Y:0.0}, {went.Z:0}) см, правок {doc.Edits - edits}; {_window.StatusText}");
        await Shot("live_zombie.png");

        // 5. a throw at a wall: it stays in the room
        var (roomMin, roomMax) = StartRoomLevel.Bounds;
        var shield = Named("Buckler");
        await Carry(Middle(shield), new Vector3(roomMin.X - 150, 60, Middle(shield).Z));
        var at = Middle(shield);
        Check("щит, ведомый за стену, остался в комнате", at.X > roomMin.X - 5 && at.X < roomMax.X + 5 && at.Z > roomMin.Y - 5 && at.Z < roomMax.Y + 5 && at.Y > -5, $"{at}; комната {roomMin}…{roomMax}");

        // 6. everything back by Ctrl+Z, one step each
        while (doc.CanUndo && doc.UndoText?.StartsWith("Физика", StringComparison.Ordinal) == true)
        {
            _window.UndoEdit();
            await Frames(1);
        }
        _window.RunLive(3);
        float worst = places.Max(p => Vector3.Distance(LevelDocument.MatrixOf(p.Key).Translation, p.Value.Translation));
        Check("Ctrl+Z вернул всё на места, физика ничего не сдвинула сама", worst < 0.5f && !_window.LiveMoves, $"дальше всего от своего места {worst:0.00} см");
        _window.SetPhysics(false);
        await WindowShot("window_live.png");
        Check("«Физика» выключена", !_window.PhysicsOn, _window.StatusText);

        if (!game)
        {
            _window.UseProject(before);
            // the shape of this project leaves the game's list before the next checks count it
            await Until(() => !_window.OwnModelsBusy, 20);
            _window.NewStartRoom();
            await WaitLevel(90);
            return;
        }

        // 7. a level of the game: how long it takes to get solid, how fast it goes with a barrel or a chest in the hand
        _window.OpenLevel(StoryStart.Level);
        if (await WaitLevel(240))
        {
            _window.FreeCameraHere();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _window.SetPhysics(true);
            long ready = clock.ElapsedMilliseconds;
            string told = $"тел {_window.LiveThings}, готово за {ready} мс";
            bool fine = _window.LiveThings > 10 && ready < 4000;
            // a chest or a cupboard that is seen from above: nothing between it and the eye
            LevelObject? box = null;
            foreach (var o in _window.OpenedLevel!.Objects.Where(o => o.Category is LevelObjectKind.Container && _window.CanBeTaken(o.Instance)).OrderBy(o => Vector3.Distance(o.Position, StoryStart.Player)))
            {
                var c = Middle(o);
                view.Frame(c - new Vector3(250), c + new Vector3(250), keepAngle: true, animate: false);
                await Frames(3);
                if (view.ToScreen(c) is { } on && ReferenceEquals(view.PickAt(on)?.Item.Tag, o))
                {
                    box = o;
                    break;
                }
            }
            fine &= box != null;
            if (box != null)
            {
                var where = Middle(box);
                clock.Restart();
                int steps = 0;
                var was = box.Position;
                var (p, q) = (view.ToScreen(where) ?? default, view.ToScreen(where + new Vector3(130, 0, 60)) ?? default);
                Raise(view, InputElement.PointerPressedEvent, p, PointerUpdateKind.LeftButtonPressed, KeyModifiers.None);
                for (int i = 1; i <= 20; i++)
                {
                    Raise(view, InputElement.PointerMovedEvent, p + (q - p) * (i / 20.0), PointerUpdateKind.Other, KeyModifiers.None, MouseButton.Left);
                    _window.RunLive(0.05f);
                    steps += 6;
                }
                double each = clock.Elapsed.TotalMilliseconds / steps;
                Raise(view, InputElement.PointerReleasedEvent, q, PointerUpdateKind.LeftButtonReleased, KeyModifiers.None, MouseButton.Left);
                _window.RunLive(8);
                await Frames(3);
                await Shot("live_story.png");
                told += $"; «{box.Label}» сдвинут на {Vector3.Distance(box.Position, was):0} см, шаг физики {each:0.00} мс; {_window.StatusText}";
                fine &= Vector3.Distance(box.Position, was) > 30 && each < 6;
            }
            Check("«Физика» в уровне игры (exanima01): готова быстро, сундук едет за мышью", fine, told);
            _window.SetPhysics(false);
        }
        _window.UseProject(before);
    }
}
