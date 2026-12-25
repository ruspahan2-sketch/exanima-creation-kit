using System.Numerics;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Assets;
using Eck.Core.Mods;
using Eck.Core.Physics;

namespace Eck.Editor.App;

/// <summary>
/// «Физика предметов» (spec §10, 0.9.15): the list of the game's models with physics bodies; the arena door shown
/// front and side (943 spheres, its hinge and its stop); mass typed in, the centre of mass moved (and refused outside
/// the particles), the physical material changed, undone — each in the project at once; the parts F5 and a mod are
/// built from; the marks over a chosen object of the level; «Как в игре».
/// </summary>
public sealed partial class SelfTest
{
    private async Task PhysicsChecks()
    {
        if (_window.Project is not { } project || _window.Game is not { } game)
        {
            Check("окно «Физика предметов»", false, "нет проекта или игры");
            return;
        }
        var door = new AssetPath("Objects.rpk", "arenadoor01");
        var menu = _window.GetLogicalDescendants().OfType<MenuItem>().FirstOrDefault(m => m.Header as string == "Редакторы");
        var w = _window.ShowPhysics(door);
        if (w == null)
        {
            Check("окно «Физика предметов»", false, "не открылось");
            return;
        }
        await Until(() => w.Scanned, 180);
        await Frames(3);
        var body = w.Bodies.Count > 0 ? w.Bodies[0] : null;
        Check("меню «Редакторы» → «Физика предметов»: модели с телами из пакетов игры; дверь арены — 48,8 кг, 943 шара, шарнир и трос, рамка тела, вид спереди и сбоку",
            menu?.Items.Count >= 2 && w.Models.Count >= 2400 && w.Model?.Parts.Count == 1 && body != null && Math.Abs(body.Mass - 48.841f) < 0.01f &&
            body.Spheres.Count == 943 && body.Links.Count == 2 && w.Canvas.Panels == 2 && w.Canvas.DrawnSpheres == 943 * 2 && w.Canvas.DrawnTriangles > 100 &&
            w.Canvas.DrawnFrames == 2,
            $"пунктов меню {menu?.Items.Count}; моделей {w.Models.Count}; тел {w.Model?.Parts.Count}, масса {body?.Mass:0.###}, шаров {body?.Spheres.Count}, " +
            $"связей {body?.Links.Count}; нарисовано шаров {w.Canvas.DrawnSpheres}, треугольников {w.Canvas.DrawnTriangles}, рамок {w.Canvas.DrawnFrames}");
        if (body == null)
            return;
        PlainShot(w, "physics_door.png");

        // 1. mass typed into the field goes into the project at once
        T? Field<T>(string tag) where T : Control => w.Properties.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        if (Field<NumericUpDown>("mass") is { } mass)
            mass.Value = 12m;
        await Until(() => PhysicsEdits.Load(project).Find(door)?.Bodies.FirstOrDefault()?.Mass == 12f, 5);
        var saved = PhysicsEdits.Load(project).Find(door);
        Check("масса 12 кг в поле — сразу в проекте (physics/edits.json), вид и подпись пересчитаны",
            saved?.Bodies.Single().Mass == 12f && Math.Abs(w.Bodies[0].Mass - 12f) < 0.001f && w.StateText.Contains("Сохранено"),
            $"в файле {saved?.Bodies.FirstOrDefault()?.Mass}; тело {w.Bodies[0].Mass:0.###}; {w.StateText}");

        // 2. the centre of mass: into the middle of the particles; a point outside them is refused
        var middle = w.Bodies[0].ParticleMiddle;
        w.SetCentre(middle);
        await Frames(1);
        bool moved = Vector3.Distance(w.Bodies[0].CentreOfMass, middle) < 0.01f && PhysicsEdits.Load(project).Find(door)?.Bodies.Single().Factors != null;
        var factors = w.Bodies[0].Factors.ToArray();
        w.SetCentre(middle + new Vector3(5000, 0, 0));
        await Frames(1);
        Check("центр масс — в середину частиц (доли 25 %); точка вне тетраэдра частиц не принимается",
            moved && w.Bodies[0].Factors.SequenceEqual(factors) && w.StateText.Contains("только внутри"),
            $"центр {w.Bodies[0].CentreOfMass}, середина {middle}; {w.StateText}");

        // 3. the physical material of the door's surface: none → wood; the list of changed models
        w.SetCode(0, "wod");
        await Frames(1);
        saved = PhysicsEdits.Load(project).Find(door);
        w.SetFilter(4);
        await Frames(1);
        int changedListed = w.ListCount;
        w.SetFilter(0);
        Check("физический материал «door wdlaq a01»: «нет» → «дерево (wod)»; звуков удара wod в Sound.rpk есть; в списке «изменённые» — одна модель",
            saved?.Materials.SingleOrDefault()?.Code == "wod" && w.Codes[0] == "wod" && w.SoundsOf("wod") >= 3 && changedListed == 1,
            $"в файле {saved?.Materials.FirstOrDefault()?.Code}; звуков wod {w.SoundsOf("wod")}, stn {w.SoundsOf("stn")}; изменённых {changedListed}");
        PlainShot(w, "physics_door_edited.png");

        // 4. undo: the material back
        int undo = w.UndoCount;
        w.Undo();
        await Frames(1);
        saved = PhysicsEdits.Load(project).Find(door);
        Check("Ctrl+Z — материал снова «нет», масса и центр масс остались",
            undo >= 3 && saved?.Materials.Count == 0 && saved.Bodies.Single().Mass == 12f && w.Codes[0] == "",
            $"отмен было {undo}; материалов в правке {saved?.Materials.Count}, масса {saved?.Bodies.FirstOrDefault()?.Mass}");

        // 5. what F5 and a mod take: a copy of the model that differs only in the changed bytes
        var problems = new List<string>();
        var built = PhysicsEdits.BuildModels(game, project, problems);
        var original = game.Read(door);
        int differing = built.Count == 1 && built[0].Data.Length == original.Length
            ? Enumerable.Range(0, original.Length).Count(i => original[i] != built[0].Data[i]) : -1;
        var content = ModBuilder.Collect(game, project);
        Check("F5 и мод: копия модели arenadoor01 отличается от игры только байтами массы и долей частиц",
            built.Count == 1 && built[0].Target.Equals(door) && differing is > 0 and <= 20 && problems.Count == 0 &&
            content.Levels.Any(l => l.Target.Equals(door) && l.Title!.StartsWith("Физика модели")),
            $"моделей {built.Count}, отличающихся байт {differing}; в моде: {string.Join(", ", content.Levels.Select(l => l.Title ?? l.SceneFile))}; {string.Join("; ", problems)}");

        // 5b. the door's stop: its rope longer in the field, a shorter one refused, the zone drawn, back to the game's
        int rope = w.Bodies[0].Links.FindIndex(l => l.IsRope);
        w.SelectLink(rope);
        await Frames(2);
        int zones = w.Canvas.DrawnRopeZones;
        if (Field<NumericUpDown>("ropeLength") is { } ropeBox)
            ropeBox.Value = 140m;
        await Until(() => PhysicsEdits.Load(project).Find(door)?.Bodies.FirstOrDefault()?.Links?.FirstOrDefault()?.Length == 140f, 5);
        saved = PhysicsEdits.Load(project).Find(door);
        var builtRope = PhysicsEdits.BuildModels(game, project);
        float builtLength = builtRope.Count == 1 ? PhysicsModel.Read(builtRope[0].Data).Parts[0].Body.Links[rope].MaxDistance : -1;
        await Frames(2);
        PlainShot(w, "physics_rope.png");
        w.SetLink(rope, length: 0.5f);
        await Frames(1);
        string refused = w.StateText;
        bool stillLong = Math.Abs(w.Bodies[0].Links[rope].MaxDistance - 140f) < 0.001f;
        // shorter than the game's: the leaf would not shut, and the window says so (0.9.50)
        w.SetLink(rope, length: 60);
        await Frames(2);
        bool ajar = w.Properties.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.StartsWith("С такой длиной створка не закроется") == true);
        w.ResetLink(rope);
        await Frames(1);
        var afterReset = PhysicsEdits.Load(project).Find(door);
        Check("связи: трос двери арены (упор, 122 см) — длина 140 в поле сразу в проекте и в копии модели; полсантиметра — отказ; 60 см — сказано, что створка не закроется; «Связь как в игре» убирает только её",
            rope >= 0 && zones == 2 && saved?.Bodies.Single().Links?.Single().Length == 140f && Math.Abs(builtLength - 140f) < 0.001f &&
            refused.Contains("Длина троса") && stillLong && ajar && afterReset != null && afterReset.Bodies.Single().Links == null && afterReset.Bodies.Single().Mass == 12f &&
            PhysicsEdits.Describe(saved!).Contains("связи: 1"),
            $"трос — связь {rope + 1}; зон троса нарисовано {zones}; в файле {saved?.Bodies.FirstOrDefault()?.Links?.FirstOrDefault()?.Length}; в копии модели {builtLength}; " +
            $"0,5 см: «{refused}»; 60 см — не закроется: {ajar}; после «как в игре»: связей в правке {afterReset?.Bodies.FirstOrDefault()?.Links?.Count ?? 0}, масса {afterReset?.Bodies.FirstOrDefault()?.Mass}");

        // 6. another model: a light sword, no links
        w.ShowModel(new AssetPath("Objects.rpk", "swordex01"));
        await Frames(2);
        Check("меч swordex01: 245 г, 104 шара, связей нет (свободное тело)",
            w.Bodies.Count == 1 && Math.Abs(w.Bodies[0].Mass - 0.2455f) < 0.001f && w.Bodies[0].Spheres.Count == 104 && w.Bodies[0].Links.Count == 0,
            $"тел {w.Bodies.Count}, масса {w.Bodies.FirstOrDefault()?.Mass:0.####}");

        // 7. the marks over a chosen object of the level
        var item = _window.World.Items.FirstOrDefault(i => i.Visible && _window.HasPhysics(i));
        if (item != null)
        {
            _window.SetPhysicsMarks(false);
            _window.Select(item);
            await Frames(2);
            int off = _window.World.OverlayLines.Count;
            _window.SetPhysicsMarks(true);
            await Frames(2);
            int on = _window.World.OverlayLines.Count;
            int frames = _window.PhysicsFrames;
            _window.View.FrameSelection();
            await Frames(30);
            await Shot("physics_marks.png");
            _window.SetPhysicsMarks(false);
            await Frames(1);
            Check("«Вид → Физика выбранного»: над выбранным объектом уровня — шары, центр масс, связи, рамка тела; выключено — их нет",
                off == 0 && on > 50 && frames >= 1 && _window.World.OverlayLines.Count == 0 && _window.PhysicsFrames == 0 && !_window.PhysicsMarksOn,
                $"объект {item.Model.Path}; линий без физики {off}, с физикой {on} (рамок тел {frames}), снова {_window.World.OverlayLines.Count}");
            _window.Select(null);
        }
        else
        {
            Check("«Вид → Физика выбранного»", false, "в сцене нет объекта с физическим телом");
        }

        // 7b. the density (0.9.49): the mass by the volume of the mesh, the field follows the mass
        w.ShowModel(door);
        await Frames(1);
        var litres = PhysicsVolume.Of(Eck.Core.Formats.Rfc.RfcReader.Parse(game.Read(door)), w.Model!.Parts[0])?.Litres ?? 0;
        float was = w.Bodies[0].Mass;
        if (Field<NumericUpDown>("density") is { } density)
            density.Value = 1000;
        await Until(() => Math.Abs(w.Bodies[0].Mass - litres) < 0.5f, 5);
        await Frames(1);
        var again = Field<NumericUpDown>("density")?.Value;
        Check("«Плотность» 1000 кг/м³ (вода) у двери — масса стала равна объёму сетки в литрах, поле массы и плотности сходятся",
            litres > 10 && Math.Abs(w.Bodies[0].Mass - litres) < 0.5f && Math.Abs((double)(again ?? 0) - 1000) < 5 && Math.Abs((double)(Field<NumericUpDown>("mass")?.Value ?? 0) - litres) < 0.5,
            $"объём {litres:0.0} л; масса {was:0.0} → {w.Bodies[0].Mass:0.0} кг; плотность в поле {again}");

        // 7c. «Физика мира» (0.9.49): gravity, resistance, friction — into the project at once, changes of the copy's exe that fit the game's
        w.ShowWorld();
        await Frames(1);
        if (Field<NumericUpDown>("world-gravity") is { } gravity)
            gravity.Value = 1.62m;
        await Until(() => w.World.Gravity == 1.62f, 5);
        if (Field<NumericUpDown>("world-friction") is { } friction)
            friction.Value = 0.1m;
        await Until(() => w.World.Friction == 0.1f, 5);
        await Frames(1);
        PlainShot(w, "physics_world.png");
        var patches = WorldPhysics.Build(project);
        var fits = Eck.Core.Playtest.ExePatching.Check(File.ReadAllBytes(game.Install.ExePath), patches);
        string told = w.StateText;
        while (w.Properties.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.IsEnabled && b.Content is string t && t.StartsWith("Как в игре (")) is { } usual)
        {
            usual.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Frames(1);
        }
        Check("«Физика мира»: тяжесть 1,62 и трение 0,1 — сразу в проекте; две правки exe копии сходятся с байтами игры; «Как в игре» убирает файл",
            patches.Count == 2 && fits == null && told.Contains("тяжесть 1,62") && w.World.IsEmpty && !File.Exists(project.ScenePath(WorldPhysics.File)) && WorldPhysics.Build(project).Count == 0,
            $"{told}; правок {patches.Count}: {string.Join("; ", patches.Select(p => p.What))}; {fits ?? "байты на месте"}; после «Как в игре» — {WorldPhysics.Describe(w.World)}");

        // 8. «Как в игре»: the door's changes leave the project
        w.ShowModel(door);
        await Frames(1);
        w.ResetModel();
        await Frames(1);
        Check("«Как в игре»: правки двери убраны, файла physics/edits.json нет, в моде физики нет",
            w.EditSet.Models.Count == 0 && !File.Exists(project.ScenePath(PhysicsEdits.File)) && PhysicsEdits.BuildModels(game, project).Count == 0 &&
            Math.Abs(w.Bodies[0].Mass - 48.841f) < 0.01f,
            $"правок {w.EditSet.Models.Count}, файл {File.Exists(project.ScenePath(PhysicsEdits.File))}, масса {w.Bodies[0].Mass:0.###}");
        w.Close();
        await Frames(1);
    }
}
