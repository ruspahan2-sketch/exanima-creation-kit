using System.Numerics;
using Avalonia.Controls;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// The player's character in the scene (0.9.50): it is moved and turned like any other thing — with the mouse, G, R, numbers,
/// undo — and the game started by F5 begins right there (<see cref="LevelStart"/>). The project keeps the place at once
/// (<see cref="LevelStarts"/>); without a project it holds while the level is open.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Where the character stands in the open level (null — the level has no place for it yet).</summary>
    public LevelStart? CharacterStart => _levelCharacter?.Start;

    /// <summary>The level was opened: the character stands where the project keeps it, else where the game puts it.</summary>
    private void PutCharacter(LevelView.Level level, WorldBuilder builder)
    {
        TakeHero();
        if (LevelView.Start(level) is not { } start)
            return;
        ShowCharacter(level, builder, start.Who, new LevelStart(start.Feet, BodyYawOf(start.Yaw), level.Facility != null ? null : LevelStarts.Find(_project, level.Path)));
    }

    private void ShowCharacter(LevelView.Level level, WorldBuilder builder, StartRoom.Marker who, LevelStart at)
    {
        who.Start = at;
        who.Built = who.Shown = at.Matrix;
        _levelCharacter = who;
        if (_doc != null)
            _doc.Start = at;
        FollowCharacter();
        AddHeroBody(builder, who);
        if (LevelView.IsStoryStart(level))
            MoveStartTorch(at);
    }

    /// <summary>The character camera (Num 0) looks from behind the character.</summary>
    private void FollowCharacter() => _characterPoint = _levelCharacter?.Start is { } s ? (s.Feet, CameraYawOf(s.Yaw)) : null;

    /// <summary>A body's yaw (front = (sin, 0, cos)) of a camera's (looks along (sin, 0, −cos)), and back.</summary>
    private static float BodyYawOf(float cameraYaw) => StartRoom.YawFacing(Camera.Direction(cameraYaw, 0));
    private static float CameraYawOf(float bodyYaw) => MathF.Atan2(MathF.Sin(bodyYaw), -MathF.Cos(bodyYaw));

    /// <summary>The torch the game's code lays by the character goes with it (as in the test copy, <see cref="Core.Playtest.StartPoint"/>).</summary>
    private void MoveStartTorch(LevelStart at)
    {
        foreach (var item in _world.Items.Where(i => ReferenceEquals(i.Tag, StartRoom.StartTorch)).ToList())
            MoveItem(item, item.Local * StoryStart.TorchMatrix * Matrix4x4.CreateTranslation(at.Feet - StoryStart.Player));
    }

    /// <summary>The character's place changed (moved, turned, undone): the view follows, the project keeps it.</summary>
    private void CharacterMoved(LevelStart start)
    {
        FollowCharacter();
        if (_level != null && LevelView.IsStoryStart(_level))
            MoveStartTorch(start);
        KeepCharacter();
    }

    private void KeepCharacter()
    {
        if (_doc is not { Start: { } start } doc || _project is not { } project)
            return;
        try
        {
            LevelStarts.Keep(project, doc.Source, start.Moved ? start.Now : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("project", "Место персонажа не сохранено", ex);
            _status.Text = "Место персонажа не сохранено в проект: " + ex.Message;
        }
    }

    /// <summary>
    /// The character begins at <paramref name="at"/> (null — the middle of the view), its back to the camera, as in the game.
    /// A level nobody arrives in gets the character this way. Returns why not.
    /// </summary>
    public string? PlaceCharacter(Vector3? at = null)
    {
        if (_doc is not { } doc || _level == null || _builder == null)
            return NotEditableText(null);
        var feet = at ?? DropPoint();
        var look = _view.Camera.Forward;
        float yaw = look.X * look.X + look.Z * look.Z > 0.01f ? StartRoom.YawFacing(look) : doc.Start?.Yaw ?? BodyYawOf(StartRoom.CameraYaw);
        _view.EndTool(false);
        if (doc.Start == null)
        {
            ShowCharacter(_level, _builder, new StartRoom.Marker("Персонаж (вы)", "С этого места начнётся игра по F5. Двигайте его мышью или G, поворачивайте — R."), new LevelStart(feet, yaw));
            // the game itself puts nobody here: the place is the user's from the start
            KeepNewCharacter(doc, feet, yaw);
            FillLevelList(_level);
        }
        else
            doc.PlaceStart(new StandPlace(feet, yaw), "Персонажа — сюда");
        SelectEntry(_levelCharacter!, fromList: false);
        _status.Text = "Персонаж встал здесь: F5 начнёт игру с этого места. G — двигать, R — повернуть.";
        return null;
    }

    private void KeepNewCharacter(LevelDocument doc, Vector3 feet, float yaw)
    {
        if (_project is { } project)
            LevelStarts.Keep(project, doc.Source, new StandPlace(feet, yaw));
    }

    /// <summary>The buttons of the character's properties.</summary>
    private void AddCharacterStartControls(LevelStart start)
    {
        var row = new WrapPanel();
        row.Children.Add(Ui.Button("В середину вида", () => PlaceCharacter(), "Поставить персонажа туда, куда смотрит камера редактора"));
        if (start.Moved)
            row.Children.Add(Ui.Button("Вернуть на место игры", () => _doc?.PlaceStart(start.Game, "Персонажа — на место игры"), "Туда, где его ставит сама игра"));
        foreach (var b in row.Children.OfType<Button>())
            b.Margin = new Avalonia.Thickness(0, 0, 6, 4);
        _properties.Children.Add(row);
        _properties.Children.Add(Ui.Text("F5 — игра начнётся с этого места, персонаж посмотрит туда же." +
                                         (_project == null ? " Проекта нет: место держится, пока уровень открыт." : ""), 12, Ui.Dim));
    }

    // ---------------------------------------------------------------- the start room's opponent

    /// <summary>The creatures of the open room made of the opponent's template.</summary>
    private List<RfcCreature> RoomOpponents() =>
        StartRoomOpen && _doc is { CreaturesEditable: true } doc && StartRoomLevel.OpponentTemplate(doc.File) is { } template
            ? doc.Creatures.Where(c => c.FromLevelBase && c.Template == template).ToList() : [];

    /// <summary>
    /// «Файл → Противник в стартовой комнате»: puts the zombie into the open room or takes it away (one edit); a new room is
    /// made the same way. Anyone else is put in from the library.
    /// </summary>
    private void SetOpponent(bool on)
    {
        if (_settings.StartRoomOpponent != on)
        {
            _settings.StartRoomOpponent = on;
            SaveSettings();
        }
        if (StartRoomOpen && _doc is { CreaturesEditable: true } doc)
        {
            var there = RoomOpponents();
            if (on && there.Count == 0 && StartRoomLevel.OpponentTemplate(doc.File) is { } template)
                doc.AddCreature(template, StartRoomLevel.OpponentPosition, StartRoomLevel.OpponentYaw, StartRoomLevel.OpponentName);
            else if (!on && there.Count > 0)
                ManyEdits(doc, "Убрать противника", () => there.ForEach(c => doc.Remove(c)));
        }
        ShowOpponentTick();
    }

    /// <summary>The menu item, for the self-test.</summary>
    public void ToggleOpponent(bool on) => SetOpponent(on);

    /// <summary>Chooses the character, as a click on it does.</summary>
    public void SelectCharacter()
    {
        if (_levelCharacter != null)
            SelectEntry(_levelCharacter, fromList: false);
    }

    /// <summary>The menu's tick says whether the zombie is in the open room, else whether a new room gets it.</summary>
    private void ShowOpponentTick()
    {
        if (_opponentItem != null)
            _opponentItem.IsChecked = StartRoomOpen && _doc != null ? RoomOpponents().Count > 0 : _settings.StartRoomOpponent;
    }
}
