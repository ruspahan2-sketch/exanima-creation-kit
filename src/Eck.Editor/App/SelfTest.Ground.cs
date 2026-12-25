using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Eck.Core.Assets;
using Eck.Core.Formats.Rft;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.Scene;
using Eck.Editor.Ui;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>
/// The brush of the ground (T; 0.9.70, point 52) in the start room: a hill, grass with its plants, rock with its relief, a pool of water, a hole, a floor again; the undo; what the project keeps, what a new
/// opening shows, what goes into the game.
/// </summary>
public sealed partial class SelfTest
{
    private async Task GroundChecks()
    {
        var before = _window.Project;
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Земля"), "Земля", _window.Game!.Install));
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => _window.Builder?.Pending == 0, 60);
        var view = _window.View;
        var doc = _window.Document!;
        var grid = doc.Grid!;
        view.ToCharacterCamera(animate: false);
        await Frames(4);
        await Shot("ground_before.png");

        // T, the panel, the pictures of the paints
        view.Focus();
        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.T, Source = view });
        bool on = _window.GroundOn;
        bool ready = await Until(() => _window.GroundShown?.Set != null, 60);
        await Frames(3);
        _window.SetGroundTool(GroundTool.Paint);
        await Frames(2);
        var tiles = _window.GetLogicalDescendants().OfType<Border>().Where(b => b.Tag is string t && t.StartsWith("ground-", StringComparison.Ordinal)).ToList();
        var paints = _window.GroundShown?.Palette?.Paints ?? [];
        Check("T: кисть земли включается, в списке — картинки всех красок набора", on && ready && tiles.Count == paints.Count && paints.Count >= 12 && tiles.All(t => t.IsEffectivelyVisible) && doc.Edits == 0 && doc.GroundChanges().Length == 0,
            $"включена {on}, набор прочитан {ready} ({_window.GroundShown?.Palette?.Title}), красок {paints.Count}: {string.Join(", ", paints.Select(GroundNames.OfPaint))}; картинок {tiles.Count}; правок {doc.Edits}");
        await WindowShot("window_ground_paint.png");
        var brush = _window.GroundBrush!;

        // a hill beside the character: the cell's stone floor gives way by itself, he goes up with it
        var feet = doc.Start!.Now.Feet;
        var hill = new Vector3(feet.X - 60, 0, feet.Z + 80);
        _window.SetGroundTool(GroundTool.Raise);
        _window.SetGroundRadius(320);
        _window.SetGroundStrength(0.5f);
        var times = new List<double>();
        void Stroke(Vector3 from, Vector3 to, float seconds, bool other = false)
        {
            if (!brush.Begin(from, other))
                return;
            int steps = Math.Max(1, (int)(seconds / 0.033f));
            for (int k = 1; k <= steps; k++)
            {
                brush.Rub(Vector3.Lerp(from, to, k / (float)steps), 0.033f);
                times.Add(brush.LastStep);
            }
            brush.End(true);
        }
        int edits = doc.Edits;
        Stroke(hill, hill, 1.2f);
        await Until(() => _window.Builder?.Pending == 0, 60);
        await Frames(3);
        var ground = doc.Ground!;
        float top = ground.HeightAt(hill.X, hill.Z);
        var now = doc.Start!.Now.Feet;
        int cells = Enumerable.Range(0, grid.CellCount).Count(i => (grid.Walls[i] & LevelTerrain.TerrainCell) != 0);
        bool relieved = _window.GroundShown!.HeightAt(hill.X, hill.Z) is { } seen && MathF.Abs(seen - top) < 60;
        Check("«Поднять»: холм вырос, пол под кистью стал землёй, персонаж поднялся вместе с ней; один мазок — одна правка",
            top is > 100 and < 160 && cells > 0 && _window.GroundShown.TileCount == cells && now.Y > feet.Y + 40 && relieved && doc.Edits == edits + 1 && doc.UndoText == "Земля: поднять",
            $"высота {top:0} см (в виде {_window.GroundShown.HeightAt(hill.X, hill.Z):0}), клеток земли {cells}, участков в виде {_window.GroundShown.TileCount}, персонаж {feet.Y:0} → {now.Y:0}, правок {doc.Edits - edits}, «{doc.UndoText}»");

        // grass over it, rock beside
        _window.SetGroundTool(GroundTool.Paint);
        _window.SetGroundStrength(1);
        _window.SetGroundRadius(380);
        _window.SetGroundLayer("Grass");
        Stroke(hill, hill, 0.1f);
        int planted = _window.GroundShown.PlantTriangles;
        var rock = new Vector3(feet.X + 420, 0, feet.Z + 40);
        _window.SetGroundLayer("Mat Rock");
        _window.SetGroundRadius(220);
        Stroke(rock, rock + new Vector3(120, 0, 160), 0.2f);
        await Until(() => _window.Builder?.Pending == 0, 60);
        float flat = ground.HeightAt(rock.X, rock.Z), highest = 0;
        for (int dz = -100; dz <= 100; dz += 20)
            for (int dx = -100; dx <= 100; dx += 20)
                highest = MathF.Max(highest, (_window.GroundShown.HeightAt(rock.X + dx, rock.Z + dz) ?? 0) - ground.HeightAt(rock.X + dx, rock.Z + dz));
        var at = ground.VertexAt(hill.X, hill.Z);
        Check("«Красить»: трава легла и сама выросла кустиками, скала поднялась над ровной землёй по своей картинке",
            ground.PaintOf("grass", at.X, at.Z) > 0.99f && planted > 500 && highest is > 25 and < 85 && MathF.Abs(flat) < 5,
            $"травы на вершине {ground.PaintOf("grass", at.X, at.Z):P0}, треугольников травы {planted}, скала выше земли на {highest:0} см");

        // water: a hollow and a sheet in it; the ground's own height stays at the wall
        var pool = new Vector3(feet.X - 480, 0, feet.Z - 380);
        _window.SetGroundTool(GroundTool.Water);
        _window.SetGroundRadius(260);
        _window.SetGroundStrength(0.5f);
        Stroke(pool, pool + new Vector3(60, 0, 20), 0.2f);
        await Until(() => _window.Builder?.Pending == 0, 60);
        float bottom = ground.HeightAt(pool.X, pool.Z);
        await Until(() => _window.GroundShown.WaterStands && _window.GroundShown.PoolCount == ground.Pools.Count, 30);
        float? level = ground.Pools.Values.Select(p => (float?)p.Level).FirstOrDefault();
        Check("«Вода»: ложбина вырыта и налита до краёв", level is > -16 and < -8 && bottom < level - 60 && _window.GroundShown.PoolCount == ground.Pools.Count && ground.Pools.Count >= 1,
            $"уровень {level:0} см, дно {bottom:0} см, листов воды {_window.GroundShown.PoolCount}");
        // the sea: another kind of the same brush; it goes on where it was begun, its sheet lies over the calm water, and the waves move by themselves
        _window.SetGroundSea(true);
        await Frames(2);
        await WindowShot("window_ground_sea.png");
        var shore = new Vector3(feet.X + 520, 0, feet.Z - 420);
        _window.SetGroundRadius(330);
        Stroke(shore, shore + new Vector3(-60, 0, -40), 0.2f);
        await Until(() => _window.Builder?.Pending == 0 && _window.GroundShown.WaterStands, 60);
        var seas = ground.Pools.Where(p => p.Value.Sea).ToList();
        var map = _window.World.Water;
        var deep = map?.At(shore.X, shore.Z);
        Check("«Вода» → «Морская»: море в тех же координатах, вид знает глубину, расстояние до берега и силу волн; лужа осталась стоячей",
            seas.Count > 0 && ground.Pools.Values.Any(p => !p.Sea) && map != null && deep is { X: > 40, Y: > 60, Z: > 0.15f } && map.At(pool.X, pool.Z) is { X: > 40, Z: < 0.05f } && _window.GroundShown.PoolCount == ground.Pools.Count,
            $"клеток моря {seas.Count}, стоячей воды {ground.Pools.Count - seas.Count}, у середины моря: глубина {deep?.X:0} см, до берега {deep?.Y:0} см, волны {deep?.Z:0.00}; карта воды за {_window.GroundShown.LastPour:0} мс");
        view.Frame(shore - new Vector3(420, 40, 420), shore + new Vector3(420, 120, 420), animate: false);
        await Frames(6);
        await Shot("ground_sea.png");
        await Task.Delay(900);
        await Frames(2);
        await Shot("ground_sea2.png");
        _window.SetGroundSea(false);
        _window.SetGroundTool(GroundTool.Raise);
        await Frames(4);
        view.ToCharacterCamera(animate: false);
        await Frames(4);
        await Shot("ground_brush.png");
        await WindowShot("window_ground.png");
        Note("мазок кистью земли, мс на шаг", $"в среднем {times.Average():0.0}, дольше всего {times.Max():0.0} ({times.Count} шагов)");

        // the pointer itself: the ray meets the hill, not the floor under it
        var peak = new Vector3(hill.X, _window.GroundShown.HeightAt(hill.X, hill.Z) ?? 0, hill.Z);
        var hit = view.ToScreen(peak) is { } dot ? _window.GroundShown.Hit(view.RayAt(dot).Origin, view.RayAt(dot).Direction) : null;
        Check("указатель кисти ложится на склон холма, а не на пол под ним", hit is { } h && Vector3.Distance(h, peak) < 25, $"вершина {peak:0}, указатель {hit:0}");

        // the same by day (a picture for the guide)
        var noon = LevelSky.Presets[0].Sky;
        _window.World.SetSky(noon, _window.DayColours()?.At(noon));
        _window.SetGroundTool(GroundTool.Paint);
        _window.SetGroundLayer("Mat Rock");
        _window.SetGroundRadius(150);
        brush.Hover(view.ToScreen(rock) ?? default, KeyModifiers.None);
        await Frames(8);
        await WindowShot("window_ground_day.png");
        await Shot("ground_day.png");
        _window.World.SetSky(null, null);
        _window.SetGroundTool(GroundTool.Raise);
        await Frames(4);

        // smooth, level, bumps
        float Rough() => Enumerable.Range(0, 40).Sum(k => MathF.Abs(ground.HeightOf(at.X - 20 + k, at.Z) - ground.HeightOf(at.X - 19 + k, at.Z)));
        _window.SetGroundRadius(260);
        _window.SetGroundTool(GroundTool.Rough);
        _window.SetGroundStrength(0.6f);
        float smooth0 = Rough();
        Stroke(hill, hill, 0.2f);
        float rough = Rough();
        _window.SetGroundTool(GroundTool.Smooth);
        _window.SetGroundStrength(1);
        Stroke(hill, hill, 0.8f);
        float smooth = Rough();
        _window.SetGroundTool(GroundTool.Level);
        Stroke(hill, hill, 1);
        float edge = ground.HeightAt(hill.X + 100, hill.Z), middle = ground.HeightAt(hill.X, hill.Z);
        Check("«Неровности» — бугры, «Сгладить» — ровнее, «Выровнять» — площадка на высоте начала мазка", rough > smooth0 * 1.05f && smooth < rough * 0.8f && MathF.Abs(edge - middle) < 4,
            $"сумма перепадов: была {smooth0:0}, с буграми {rough:0}, после сглаживания {smooth:0}; площадка: {middle:0} и {edge:0} см в метре от середины");

        // a hole; a floor again; the undo of everything
        _window.SetGroundTool(GroundTool.Hole);
        _window.SetGroundRadius(80);
        Stroke(rock, rock, 0.05f);
        var hole = ground.VertexAt(rock.X, rock.Z);
        bool holed = ground.IsHole(hole.X, hole.Z);
        Stroke(rock, rock, 0.05f, other: true);
        bool closed = !ground.IsHole(hole.X, hole.Z);
        _window.SetGroundTool(GroundTool.Floor);
        Stroke(rock, rock, 0.05f);
        var (gc, gr) = GridBrush.CellAt(grid, rock)!.Value;
        bool floor = !Ground.IsGround(grid, gc, gr);
        Check("«Дыра» и Ctrl — закрыта; «Снова пол» возвращает клетке каменный пол", holed && closed && floor, $"дыра {holed}, закрыта {closed}, пол в клетке {gc}, {gr}: {floor}");
        _window.UndoEdit();

        // what the project keeps, and the same after a new opening
        var kept = doc.GroundChanges();
        _window.SetGroundBrush(false);
        bool saved = _window.SaveLevel();
        cells = _window.GroundShown.TileCount;
        var file = Path.ChangeExtension(_window.Project!.LevelPath(_window.Project.FindLevel(StartRoomLevel.ProjectSource)!), LevelGrounds.Extension);
        bool there = File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(kept);
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => _window.Builder?.Pending == 0 && _window.GroundShown != null, 60);
        view.ToCharacterCamera(animate: false);
        await Frames(6);
        await Shot("ground_again.png");
        var doc2 = _window.Document!;
        Check("Ctrl+S: земля лежит в проекте рядом с уровнем; открытая снова — та же", saved && there && doc2.Ground is { } g2 && g2.SameAs(ground) && g2.Pools.Count > 0 &&
                                                                                     _window.GroundShown?.TileCount == cells && !doc2.Dirty,
            $"сохранено {saved}, файл {(File.Exists(file) ? new FileInfo(file).Length : 0):N0} байт, участков {_window.GroundShown?.TileCount} из {cells}, листов воды {_window.GroundShown?.PoolCount}");

        // what goes into the game: the whole file of the ground, the sheets of the water, their model
        var levels = new List<BuiltLevel> { LevelPlaytest.StartRoomFrom(_window.Game!, LevelObjects.Globals.Load(_window.Game!), _window.Project, false).ToBuiltLevel() };
        var problems = new List<string>();
        LevelGrounds.AddTo(_window.Game!, _window.Project, levels, problems);
        var rft = levels.Find(l => l.Target.Entry.EndsWith(".rft", StringComparison.OrdinalIgnoreCase));
        var room = levels.Find(l => l.IsLevel);
        int sheets = room == null ? 0 : new LevelDocument(StoryStart.Level, room.Data).Placements.Count(p => GroundWater.IsSea(p.Name.Text) != null);
        Check("в игру уходит земля целиком, листы воды и их модель", problems.Count == 0 && rft != null && RftFile.Read(rft.Data).Blocks.Count > 0 && sheets == doc2.Ground!.Pools.Count && levels.Any(l => l.Target.Package == GameData.OwnModels),
            $"{string.Join(", ", levels.Select(l => $"{l.Target} {l.Data.Length:N0}"))}; листов {sheets}; {string.Join("; ", problems)}");

        // the undo in the document that painted: back to the room without any ground
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Земля 2"), "Земля 2", _window.Game!.Install));
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => _window.Builder?.Pending == 0, 60);
        doc = _window.Document!;
        grid = doc.Grid!;
        _window.SetGroundBrush(true);
        await Until(() => _window.GroundShown?.Set != null, 60);
        brush = _window.GroundBrush!;
        var clean = GridState.Of(grid);
        var start = doc.Start!.Now.Feet;
        _window.SetGroundTool(GroundTool.Raise);
        _window.SetGroundRadius(300);
        Stroke(hill, hill, 0.4f);
        bool changed = doc.GroundChanges().Length > 0 && !GridState.Of(grid).SameAs(clean);
        // a stroke dropped with Esc leaves nothing either
        int edited = doc.Edits;
        brush.Begin(hill, false);
        brush.Rub(hill, 0.1f);
        brush.End(false);
        bool dropped = doc.Edits == edited;
        _window.UndoEdit();
        await Until(() => _window.Builder?.Pending == 0, 60);
        Check("Ctrl+Z: ни земли, ни холма — комната как была; мазок, брошенный клавишей Esc, не остаётся", changed && dropped && doc.GroundChanges().Length == 0 && GridState.Of(grid).SameAs(clean) && doc.Start!.Now.Feet == start && _window.GroundShown?.TileCount == 0,
            $"менялось {changed}, брошенный не остался {dropped}, участков в виде {_window.GroundShown?.TileCount}, персонаж {start.Y:0} → {doc.Start?.Now.Feet.Y:0}");
        _window.RedoEdit();
        await Frames(2);
        Check("Ctrl+Shift+Z: холм снова на месте", doc.GroundChanges().Length > 0 && _window.GroundShown?.TileCount > 0, $"участков {_window.GroundShown?.TileCount}");
        _window.SetGroundBrush(false);

        // a level of the game: its own ground, its own set; the project keeps only what was changed
        _window.OpenLevel(StoryStart.Level);
        await WaitLevel(240);
        await Until(() => _window.Builder?.Pending == 0, 120);
        doc = _window.Document!;
        view.ToCharacterCamera(animate: false);
        _window.SetGroundBrush(true);
        brush = _window.GroundBrush!;
        _window.SetGroundTool(GroundTool.Raise);
        _window.SetGroundRadius(400);
        _window.SetGroundStrength(0.5f);
        times.Clear();
        feet = doc.Start!.Now.Feet;
        var near = feet + new Vector3(-150, 0, 100);
        float lay = doc.Ground!.HeightAt(near.X, near.Z);
        Stroke(near, near + new Vector3(200, 0, 0), 1);
        await Until(() => _window.Builder?.Pending == 0, 60);
        float now2 = doc.Ground.HeightAt(near.X, near.Z);
        int kept2 = doc.GroundChanges().Length;
        _window.SetGroundTool(GroundTool.Paint);
        await Frames(4);
        await Shot("ground_exanima01.png");
        await WindowShot("window_ground_exanima01.png");
        Check("exanima01: земля игры правится своим набором, вещи поднялись вместе с ней, в проект идёт только разница",
            doc.Ground is { IsNew: false } && _window.GroundShown is { TileCount: 682 } shown01 && shown01.Palette?.Title == "UWA1" && now2 > lay + 30 && doc.Start.Now.Feet.Y > feet.Y + 15 && kept2 is > 200 and < 60_000,
            $"набор {_window.GroundShown?.Palette?.Title}, участков {_window.GroundShown?.TileCount}, высота {lay:0} → {now2:0}, персонаж {feet.Y:0} → {doc.Start.Now.Feet.Y:0}, в проект {kept2:N0} байт; {_window.StatusText}");
        // how long a view of the ground takes, the shadows made anew or not
        var still = new List<double>();
        for (int k = 0; k < 40; k++)
        {
            view.Camera.Yaw += 0.02f;
            view.Redraw();
            await Frames(1);
            still.Add(view.Renderer!.LastFrameMs);
        }
        Note("кадр exanima01 с поворотом камеры, мс", $"в среднем {still.Average():0.0}, дольше всего {still.Max():0.0}");
        Note("мазок в exanima01, мс на шаг", $"в среднем {times.Average():0.0}, дольше всего {times.Max():0.0}; кадр вида {view.Renderer!.LastFrameMs:0.0}");
        // the largest brush there is, 40 metres: does the hand still lead it
        times.Clear();
        _window.SetGroundTool(GroundTool.Raise);
        _window.SetGroundRadius(2000);
        Stroke(near, near + new Vector3(300, 0, 0), 0.6f);
        await Until(() => _window.Builder?.Pending == 0, 60);
        Note("мазок кистью в 40 м в exanima01, мс на шаг", $"в среднем {times.Average():0.0}, дольше всего {times.Max():0.0} ({times.Count} шагов)");
        _window.UndoEdit();
        int tilesOnGpu = view.Renderer!.UploadedModels;
        _window.UndoEdit();
        Check("exanima01: Ctrl+Z — земля снова игры", doc.GroundChanges().Length == 0 && !doc.Dirty, $"в проект {doc.GroundChanges().Length} байт");
        _window.SetGroundBrush(false);

        if (before != null)
            _window.UseProject(before);
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => _window.Builder?.Pending == 0, 60);
        await Frames(4);
        Check("закрытый уровень уносит свою землю и из памяти видеокарты", view.Renderer.UploadedModels < tilesOnGpu - 600, $"моделей в видеокарте {tilesOnGpu} → {view.Renderer.UploadedModels}");
    }
}
