using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.Scene;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// The character and the opponent of the start room moved by the user (0.9.50): dragged with the left button, turned, moved
/// by numbers, taken back; the project keeps the character's place at once and the room opens with it again.
/// </summary>
public sealed partial class SelfTest
{
    private void LeftDrag(SceneViewport view, Point from, Point to)
    {
        Raise(view, InputElement.PointerPressedEvent, from, PointerUpdateKind.LeftButtonPressed, KeyModifiers.None);
        for (int i = 1; i <= 8; i++)
            Raise(view, InputElement.PointerMovedEvent, from + (to - from) * (i / 8.0), PointerUpdateKind.Other, KeyModifiers.None, MouseButton.Left);
        Raise(view, InputElement.PointerReleasedEvent, to, PointerUpdateKind.LeftButtonReleased, KeyModifiers.None, MouseButton.Left);
    }

    private async Task CharacterChecks()
    {
        if (_window.Game is not { } game)
            return;
        var before = _window.Project;
        var project = EckProject.Create(Path.Combine(_dir, "projects", "Место персонажа"), "Место персонажа", game.Install);
        _window.UseProject(project);
        _window.NewStartRoom();
        await WaitLevel(90);
        var view = _window.View;
        var doc = _window.Document;
        if (doc == null || _window.CharacterStart is not { } start || doc.Creatures.Count != 1)
        {
            Check("персонаж и противник стартовой комнаты", false, $"персонаж {_window.CharacterStart != null}, существ {doc?.Creatures.Count}");
            _window.UseProject(before);
            return;
        }
        view.ToCharacterCamera(animate: false);
        await Frames(3);

        // 1. the character goes with the mouse: pressed on the body, let go 1.5 m aside
        var feet = start.Feet;
        Vector3 Body() => Centre(i => i.Layer == "character");
        var body = Body();
        var chest = view.ToScreen(feet + new Vector3(0, 100, 0)) ?? default;
        var there = view.ToScreen(feet + new Vector3(0, 100, 0) + new Vector3(-120, 0, 150)) ?? default;
        LeftDrag(view, chest, there);
        await Frames(3);
        var moved = start.Feet - feet;
        var kept = LevelStarts.Find(project, StartRoomLevel.ProjectSource);
        Check("персонаж едет за мышью, как любой предмет: потянуть и отпустить", moved.Length() > 80 && MathF.Abs(moved.Y) < 0.5f && Vector3.Distance(Body() - body, moved) < 2 &&
                                                                               ReferenceEquals(_window.SelectedRecord, start),
            $"сдвинут на ({moved.X:0}, {moved.Y:0}, {moved.Z:0}) см, тело — на ({(Body() - body).X:0}, {(Body() - body).Z:0}); {_window.StatusText}");
        Check("место персонажа сразу в проекте (levels/starts.json), правкой уровня не считается", kept != null && Vector3.Distance(kept.Feet, start.Feet) < 0.01f && !doc.Dirty && doc.CanUndo,
            $"в проекте {kept?.Feet}; несохранённых правок уровня: {(doc.Dirty ? "есть" : "нет")}");

        // 2. a turn by the number field: the front follows, the body stands turned
        TextBox? Field(int k) => _window.PropertyLines.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>()).Skip(k).FirstOrDefault();
        if (Field(3) is { } turn)
        {
            turn.Text = "0";
            turn.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = turn });
        }
        await Frames(2);
        bool turned = Vector3.Distance(start.Now.Front, Vector3.UnitZ) < 0.01f;
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        bool behind = Vector3.Dot(Vector3.Normalize(view.Camera.Forward with { Y = 0 }), Vector3.UnitZ) > 0.95f;
        await WindowShot("window_character.png");
        Check("поворот персонажа — полем «Поворот», камера персонажа (Num 0) встаёт за его спиной", turned && behind,
            $"смотрит по {start.Now.Front}, камера по ({view.Camera.Forward.X:0.00}, {view.Camera.Forward.Z:0.00})");

        // 3. neither a copy nor a removal of oneself
        int edits = doc.Edits;
        _window.DeleteSelected();
        var copy = _window.DuplicateSelected(move: false);
        Check("себя не удалить и не скопировать — с объяснением", doc.Edits == edits && copy == null && doc.Start == start, _window.StatusText);

        // 4. what F5 writes into the copy's exe: the same point and turn
        var patches = Eck.Core.Playtest.StartPoint.TestLevel(kept!.Feet);
        Check("F5: в копию игры идёт эта точка", patches.Count == 5 && patches.Any(p => p.What.StartsWith("start x")), string.Join("; ", patches.Select(p => p.What)));

        // 5. the opponent: a creature of the room, dragged the same way
        var zombie = doc.Creatures[0];
        var stood = zombie.Position;
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        _window.FreeCameraHere();
        view.Frame(stood - new Vector3(120, 0, 120), stood + new Vector3(120, 200, 120), keepAngle: true, animate: false);
        await Frames(3);
        LeftDrag(view, view.ToScreen(stood + new Vector3(0, 110, 0)) ?? default, view.ToScreen(stood + new Vector3(100, 110, 60)) ?? default);
        await Frames(3);
        var gone = zombie.Position - stood;
        Check("противник едет за мышью: он — существо комнаты", gone.Length() > 60 && ReferenceEquals(_window.SelectedRecord, zombie) && doc.Dirty,
            $"сдвинут на ({gone.X:0}, {gone.Y:0}, {gone.Z:0}) см; {_window.StatusText}");
        await WindowShot("window_opponent.png");
        _window.UndoEdit();
        await Frames(2);
        Check("Ctrl+Z возвращает противника", Vector3.Distance(zombie.Position, stood) < 0.01f && !doc.Dirty, $"{zombie.Position}");

        // 6. the menu's tick: the zombie leaves the room and comes back, one edit each
        _window.ToggleOpponent(false);
        await Frames(2);
        int without = doc.Creatures.Count;
        _window.UndoEdit();
        await Frames(2);
        Check("«Противник в стартовой комнате»: убран одной правкой, Ctrl+Z вернул", without == 0 && doc.Creatures.Count == 1, $"без него {without}, после отмены {doc.Creatures.Count}");
        _window.ToggleOpponent(true);

        // 7. opened again: the character is where it was left
        var place = start.Now;
        _window.NewStartRoom();
        await WaitLevel(90);
        var again = _window.CharacterStart;
        Check("комната открыта снова: персонаж там, где его оставили", again != null && Vector3.Distance(again.Feet, place.Feet) < 0.01f && MathF.Abs(again.Yaw - place.Yaw) < 1e-3f && again.Moved,
            $"{again?.Feet} (было {place.Feet})");
        // back to where the game has it: the button
        _window.SelectCharacter();
        await Frames(2);
        _window.PropertyLines.SelectMany(p => p.GetLogicalDescendants()).OfType<Button>().FirstOrDefault(b => b.Content as string == "Вернуть на место игры")
            ?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Frames(2);
        Check("«Вернуть на место игры» — персонаж на прежнем месте, в проекте ничего не осталось",
            again is { Moved: false } && Vector3.Distance(again.Feet, StoryStart.Player) < 0.01f && LevelStarts.Find(project, StartRoomLevel.ProjectSource) == null, $"{again?.Feet}");
        _window.Select(null);
        _window.UseProject(before);
        _window.NewStartRoom();
        await WaitLevel(90);

        Vector3 Centre(Func<Render.RenderItem, bool> which)
        {
            var parts = _window.World.Items.Where(which).ToList();
            return parts.Count == 0 ? default : (parts.Select(i => i.WorldBounds.Min).Aggregate(Vector3.Min) + parts.Select(i => i.WorldBounds.Max).Aggregate(Vector3.Max)) / 2;
        }
    }
}
