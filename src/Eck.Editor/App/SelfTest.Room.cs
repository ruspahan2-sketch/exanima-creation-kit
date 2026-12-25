using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// Editing the start room with the real mouse and keyboard: the clicks, the moves and the keys go to the window as
/// the Windows messages a real mouse and keyboard produce (posted to the editor's own window — the user's pointer
/// and keyboard are not touched), so the whole way from the window to the edit is checked, not only the commands.
/// Ctrl + key is raised as an Avalonia event: a held key cannot be posted.
/// </summary>
public sealed partial class SelfTest
{
    private const int VkG = 0x47, ScanG = 0x22, VkR = 0x52, ScanR = 0x13, VkDelete = 0x2E, VkDecimal = 0x6E, ScanNumDot = 0x53,
        VkNum0 = 0x60, ScanNum0 = 0x52;

    /// <summary>A scan code with the "extended key" flag (bit 24 of lParam): the Delete key, not the numpad's dot.</summary>
    private const int Extended = 0x100;

    private async Task RoomEditChecks()
    {
        var view = _window.View;
        var world = _window.World;
        var doc = _window.Document;
        var game = _window.Game;
        Check("стартовая комната открыта для правки", _window.StartRoomOpen && doc != null && !doc.Dirty &&
                                                     StartRoomLevel.IsProjectSource(doc.Source),
            doc == null ? "документа нет" : $"{doc.Source}: обстановки {doc.Placements.Count()}, объектов {doc.Instances.Count}");
        if (doc == null || game == null || _hwnd == 0)
            return;
        var before = doc.Write();
        var projectDir = Path.Combine(_dir, $"room_project_{DateTime.Now:HHmmss}");
        var project = EckProject.Create(projectDir, "Самопроверка комнаты", game.Install);
        _window.UseProject(project);
        view.ToCharacterCamera(animate: false);
        view.Focus();
        await Frames(2);

        // the things on the floor round the character whose middle the pointer hits
        // (not the torch: it leans, its middle lies under the handles of the gizmo)
        var near = ShownNearStart(world, view, t => t is LevelObject o && !StartRoom.IsTorch(o.Model), minSize: 10).ToList();
        if (near.Count < 2)
        {
            Check("предметы на полу видны и выбираются щелчком", false, $"найдено {near.Count}");
            return;
        }
        var (item, at) = near[0];
        var thing = (LevelObject)item.Tag!;
        var record = thing.Instance;

        // 1. a left click chooses it
        await Mouse(WmMouseMove, view, at);
        await Mouse(WmLeftDown, view, at, MkLeft);
        await Mouse(WmLeftUp, view, at);
        Check("щелчок выбирает предмет комнаты (сообщения Windows)", _window.SelectedRecord == record,
            $"«{thing.Label}» в ({thing.Position.X:0}, {thing.Position.Y:0}, {thing.Position.Z:0}); выбрано: {_window.SelectedRecord?.GetType().Name ?? "ничего"}");

        // 2. G, the pointer goes 60 px right, a left click keeps the new place
        var start = LevelDocument.MatrixOf(record).Translation;
        await KeyPress(VkG, ScanG);
        bool moving = view.Tool is MoveTool;
        // (posted moves do not make the view "under the pointer" while the real pointer is elsewhere: the tool starts
        // from the first move it sees, as when the pointer comes into the view — this one stands still)
        await Mouse(WmMouseMove, view, at);
        for (int i = 1; i <= 6; i++)
            await Mouse(WmMouseMove, view, at + new Point(i * 10, 0));
        await Mouse(WmLeftDown, view, at + new Point(60, 0), MkLeft);
        await Mouse(WmLeftUp, view, at + new Point(60, 0));
        var moved = LevelDocument.MatrixOf(record).Translation;
        Check("G и мышь двигают предмет, щелчок оставляет (сообщения Windows)",
            moving && view.Tool == null && Vector3.Distance(start, moved) > 20 && MathF.Abs(moved.Y - start.Y) < 0.01f && doc.Edits == 1,
            $"инструмент {(moving ? "запущен" : "не запущен")}; ({start.X:0}, {start.Z:0}) → ({moved.X:0}, {moved.Z:0}), высота та же; правок {doc.Edits}");
        await Shot("room_edit_move.png");

        // 3. a drag with the left button takes the thing along
        await Frames(2);
        if (view.ToScreen((item.WorldBounds.Min + item.WorldBounds.Max) / 2) is { } on && view.PickAt(on)?.Item == item)
        {
            var from = LevelDocument.MatrixOf(record).Translation;
            var handle = _window.Transform.HandleAt(on);
            var centre = _window.Transform.Layout()?.Centre;
            await Mouse(WmMouseMove, view, on);
            await Mouse(WmLeftDown, view, on, MkLeft);
            string tool = view.Tool switch { MoveTool m => $"двигать, ось «{m.Axis}»", { } x => x.GetType().Name, null => "нет" };
            for (int i = 1; i <= 6; i++)
                await Mouse(WmMouseMove, view, on + new Point(0, i * 8), MkLeft);
            await Mouse(WmLeftUp, view, on + new Point(0, 48));
            var dragged = LevelDocument.MatrixOf(record).Translation;
            Check("перетаскивание левой кнопкой двигает предмет (сообщения Windows)",
                view.Tool == null && Vector3.Distance(from, dragged) > 20 && doc.Edits == 2,
                $"({from.X:0}, {from.Y:0}, {from.Z:0}) → ({dragged.X:0}, {dragged.Y:0}, {dragged.Z:0}); правок {doc.Edits}; " +
                $"нажатие в ({on.X:0}, {on.Y:0}), середина гизмо {centre}, ручка {handle}, инструмент {tool}");
        }
        else
        {
            Check("перетаскивание левой кнопкой двигает предмет (сообщения Windows)", false, "предмет после переноса не под указателем");
        }

        // 4. R and a turn of the pointer round the thing turn it
        await Frames(2);
        if (view.ToScreen(LevelDocument.MatrixOf(record).Translation) is { } pivot)
        {
            float yaw = RotateTool.YawDegrees(LevelDocument.MatrixOf(record));
            var p0 = pivot + new Point(80, 0);
            await Mouse(WmMouseMove, view, p0);
            await KeyPress(VkR, ScanR);
            bool turning = view.Tool is RotateTool;
            await Mouse(WmMouseMove, view, p0);
            for (int i = 1; i <= 6; i++)
            {
                double a = i * 15 * Math.PI / 180;
                await Mouse(WmMouseMove, view, pivot + new Point(80 * Math.Cos(a), 80 * Math.Sin(a)));
            }
            var p1 = pivot + new Point(80 * Math.Cos(Math.PI / 2), 80 * Math.Sin(Math.PI / 2));
            await Mouse(WmLeftDown, view, p1, MkLeft);
            await Mouse(WmLeftUp, view, p1);
            double turned = Wrap(RotateTool.YawDegrees(LevelDocument.MatrixOf(record)) - yaw);
            Check("R и мышь поворачивают предмет (сообщения Windows)", turning && Math.Abs(Math.Abs(turned) - 90) < 8 && doc.Edits == 3,
                $"поворот {turned:F1}° (ждём ±90°); правок {doc.Edits}");
        }

        // 5. Num . brings the camera to the chosen thing (Blender's View Selected)
        await KeyPress(VkDecimal, ScanNumDot);
        await Task.Delay(500);
        var (bmin, bmax) = item.WorldBounds;
        var mid = (bmin + bmax) / 2;
        Check("Num . — камера к выбранному предмету (сообщения Windows)",
            view.FreeCamera && Vector3.Distance(view.Camera.Pivot, mid) < 2f && view.Camera.Distance < 400,
            $"центр вида в {Vector3.Distance(view.Camera.Pivot, mid):F1} от середины предмета, до него {view.Camera.Distance:F0}");
        await Shot("room_view_selected.png");
        await KeyPress(VkNum0, ScanNum0);
        await Task.Delay(300);

        // 6. Delete removes another thing (the key with its "extended" flag: the numpad's dot without NumLock is Num .)
        var other = near.Skip(1).Select(n => n.Item).FirstOrDefault(i => i != item);
        var victim = (other?.Tag as LevelObject)?.Instance;
        if (other != null && victim != null && view.ToScreen((other.WorldBounds.Min + other.WorldBounds.Max) / 2) is { } vp)
        {
            await Mouse(WmMouseMove, view, vp);
            await Mouse(WmLeftDown, view, vp, MkLeft);
            await Mouse(WmLeftUp, view, vp);
            bool chosen = _window.SelectedRecord == victim;
            await KeyPress(VkDelete, ScanNumDot | Extended);
            Check("Delete удаляет выбранный предмет (сообщения Windows)", chosen && !doc.Contains(victim) && doc.Edits == 4,
                $"выбран: {chosen}; в комнате: {doc.Contains(victim)}; правок {doc.Edits}");
        }

        // 7. Ctrl+S keeps the room in the project; F5 offers it with the edits; it opens again from the project
        var placed = LevelDocument.MatrixOf(record);
        _window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.S, KeyModifiers = KeyModifiers.Control, Source = view });
        await Task.Delay(100);
        var saved = project.FindLevel(StartRoomLevel.ProjectSource);
        Check("Ctrl+S: стартовая комната в проекте", saved != null && !doc.Dirty && File.Exists(project.LevelPath(saved)) &&
                                                    File.ReadAllBytes(project.LevelPath(saved)).AsSpan().SequenceEqual(doc.Write()) && !_window.Title!.Contains('*'),
            saved == null ? "не сохранена" : project.LevelPath(saved));
        if (_window.RunTestCopy() is { } playtest)
        {
            await Task.Delay(300);
            var radios = LaunchPlaces(playtest);
            string text = radios.Count > 0 && radios[0].Content is Avalonia.Controls.TextBlock t ? t.Text ?? "" : "";
            Check("F5 предлагает стартовую комнату с вашими правками", radios.Count == 4 && radios[0].IsChecked == true && text.Contains("правками"),
                $"«{text}», выбран {(radios.Count > 0 && radios[0].IsChecked == true ? "этот" : "другой")}");
            PlainShot(playtest, "playtest_room_edited.png");
            playtest.Close();
        }
        // what F5 builds from the saved room: the room as it is, the opponent one of its creatures (whatever the launch is asked)
        var asked = LevelPlaytest.StartRoomFrom(game, LevelObjects.Globals.Load(game), project, opponent: true);
        var notAsked = LevelPlaytest.StartRoomFrom(game, LevelObjects.Globals.Load(game), project, opponent: false);
        Check("F5 собирает комнату из правки как есть: её вещи и её существа", asked.Write().AsSpan().SequenceEqual(notAsked.Write()) && asked.Objects.Count == doc.Instances.Count &&
                                                                              LevelCreatures.Read(RfcReader.Parse(asked.Write())).Count == doc.Creatures.Count,
            $"объектов {asked.Objects.Count} (в правке {doc.Instances.Count}), существ {doc.Creatures.Count}: {asked.Opponent?.Name ?? "нет"}");

        _window.NewStartRoom();
        await Until(() => _window.LevelLoaded && view.Renderer is { PendingUploads: 0 }, 60);
        await Frames(3);
        var again = _window.Document;
        var same = again?.Instances.FirstOrDefault(i => Vector3.Distance(LevelDocument.MatrixOf(i).Translation, placed.Translation) < 0.5f);
        Check("комната открыта снова — из проекта, с правками", _window.OpenedLevel?.EditedFile != null && again != null && !again.Dirty &&
                                                                 same != null && again.Instances.Count == doc.Instances.Count,
            $"файл {_window.OpenedLevel?.EditedFile}; объектов {again?.Instances.Count}; передвинутый на месте: {same != null}");
        await Shot("room_edited.png");

        // the project's history and its archive (ТЗ §13.2): the room's save is written down; the archive has the room
        var history = _window.ShowProjectHistory();
        var zip = _window.ArchiveProject();
        var names = new List<string>();
        if (zip != null)
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
            names = archive.Entries.Select(e => e.FullName).ToList();
        }
        Check("«Проект → История проекта»: сохранение комнаты записано; «Резервная копия проекта» — архив с комнатой в backups",
            history.Contains("Уровень ECK.rpk/startroom.rfc: сохранён") && zip != null && names.Contains("levels/startroom.rfc") &&
            names.Contains("project.eck.json") && !names.Any(n => n.StartsWith("backups/")),
            $"история: {history.Split('\n').FirstOrDefault()}; архив {Path.GetFileName(zip)}: {string.Join(", ", names)}");

        // «Проект → Проверить проект» (ТЗ §13.2): the saved room has nothing wrong; the check goes into the history
        var checkWindow = await _window.ShowProjectCheck();
        var shown = checkWindow.Shown;
        Check("«Проект → Проверить проект»: стартовая комната без ошибок и предупреждений, проверка записана в историю",
            checkWindow.Result is { Errors: 0, Warnings: 0 } && shown.Any(l => l.StartsWith("Проверено | Стартовая комната |")) &&
            _window.ShowProjectHistory().Contains("Проверка проекта: Проект в порядке"),
            $"{checkWindow.SummaryText}; строк {shown.Count}: {string.Join("; ", shown.Take(4))}");
        await Frames(2);
        PlainShot(checkWindow, "project_check.png");
        checkWindow.Close();

        // back to the kit's room for the checks that follow
        project.RemoveLevel(StartRoomLevel.ProjectSource);
        _window.UseProject(null);
        _window.NewStartRoom();
        await Until(() => _window.LevelLoaded && view.Renderer is { PendingUploads: 0 }, 60);
        await Frames(3);
        Check("комната снова как новая", _window.Document?.Write().AsSpan().SequenceEqual(before) == true && _window.OpenedLevel?.EditedFile == null,
            $"объектов {_window.Document?.Instances.Count}");
        view.ToCharacterCamera(animate: false);

        // a creature of one's own in the start room (0.9.49): its body is seen, the game gets it beside the opponent
        if (_window.Document is { } room)
        {
            int had = room.Creatures.Count;
            var man = _window.AddCreature(7, "opponent01", StoryStart.Player + new Vector3(170, 0, -130));
            await Until(() => _window.OpenedLevel!.Markers.Count == had + 1 && _window.World.Items.Any(i => ReferenceEquals(i.Tag, _window.OpenedLevel!.Markers[^1])) && (_window.Builder?.Pending ?? 1) == 0, 30);
            await Frames(4);
            var marker = _window.OpenedLevel!.Markers.LastOrDefault();
            int body = _window.World.Items.Count(i => ReferenceEquals(i.Tag, marker));
            var data = room.Write();
            var globals = LevelObjects.Globals.Load(game);
            var both = LevelCreatures.Read(RfcReader.Parse(StartRoomLevel.FromFile(game, globals, data, false).Write())).Select(c => c.Name).ToList();
            await Shot("room_creature.png");
            _window.UndoEdit();
            await Frames(2);
            Check("«＋ Существо» в стартовой комнате: стоит в виде, в игру идёт рядом с противником; Ctrl+Z — комната прежняя",
                man != null && marker != null && body >= 1 && both.SequenceEqual(["Zombie01", "opponent01"]) &&
                room.Write().AsSpan().SequenceEqual(before) && _window.OpenedLevel!.Markers.Count == had,
                $"«{marker?.Title}», частей в виде {body}; в игру: {string.Join(", ", both)}; существ после отмены {_window.OpenedLevel!.Markers.Count}");
        }
    }

    /// <summary>The field of view: the free camera takes it at once, the character camera keeps the game's unless asked.</summary>
    private async Task FovChecks()
    {
        var view = _window.View;
        if (_window.FovSlider is not { } slider || _window.FovGameCheck is not { } asGame)
        {
            Check("угол обзора: ползунок есть", false, "нет ползунка");
            return;
        }
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        float gameFov = view.Camera.FovDegrees;
        var pivot = view.Camera.Pivot;
        float height = view.Camera.HeightAtPivot;

        // leaving the character camera: the free one takes its own angle, the view centre keeps its size on screen
        _window.FreeCameraHere();
        await Frames(2);
        Check("свободная камера берёт свой угол без скачка", view.FreeCamera && MathF.Abs(view.Camera.FovDegrees - MainWindow.DefaultFov) < 0.01f &&
                                                           Vector3.Distance(view.Camera.Pivot, pivot) < 0.5f && MathF.Abs(view.Camera.HeightAtPivot - height) < 1f,
            $"угол игры {gameFov:F1}° → {view.Camera.FovDegrees:F1}°; высота вида в центре {height:F0} → {view.Camera.HeightAtPivot:F0}");

        // the slider: the free camera at once, the view centre stays
        slider.Value = 80;
        await Frames(2);
        Check("ползунок угла обзора: свободная камера сразу", MathF.Abs(view.Camera.FovDegrees - 80) < 0.01f && Vector3.Distance(view.Camera.Pivot, pivot) < 0.5f,
            $"угол {view.Camera.FovDegrees:F1}°, кнопка «{_window.FovButtonText}»");
        await Shot("view_fov80.png");

        // the character camera: the game's angle, or the same one without the tick
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        bool keptGame = MathF.Abs(view.Camera.FovDegrees - gameFov) < 0.1f;
        asGame.IsChecked = false;
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        float zoom = view.CharacterView.Zoom;
        Check("камера персонажа: угол игры, без галочки — свой", keptGame && MathF.Abs(view.Camera.FovDegrees - 80 * zoom / Render.CharacterCamera.StartZoom) < 0.1f,
            $"с галочкой {gameFov:F1}°, без неё {view.Camera.FovDegrees:F1}° (зум {zoom:F0})");

        slider.Value = MainWindow.DefaultFov;
        asGame.IsChecked = true;
        view.ToCharacterCamera(animate: false);
        await Frames(2);
        Check("угол обзора вернулся", MathF.Abs(view.Camera.FovDegrees - gameFov) < 0.1f && view.FreeFov == MainWindow.DefaultFov,
            $"камера персонажа {view.Camera.FovDegrees:F1}°, свободная {view.FreeFov:F0}°");
    }
}
