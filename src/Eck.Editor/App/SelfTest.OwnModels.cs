using System.Numerics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Eck.Core.Assets;
using Eck.Core.Export;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Physics;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// Own models (spec §5.2, 0.9.48) in the start room: simple shapes from the menu — a stair to a slab, a wall with an arch, a
/// column; their sizes and materials in the properties, Ctrl+Z; a model file with a picture; the resources list, a level saved
/// and opened with them, what goes into the game's copy.
/// </summary>
public sealed partial class SelfTest
{
    private async Task OwnModelChecks()
    {
        if (!_window.StartRoomOpen || _window.Document is not { } doc || _window.Game is not { } game || _window.Builder is not { } builder)
        {
            Check("свои модели", false, "стартовая комната не открыта");
            return;
        }
        var before = _window.Project;
        var project = EckProject.Create(Path.Combine(_dir, "projects", "Свои модели"), "Свои модели", game.Install);
        _window.UseProject(project);
        var written = doc.Write();
        int start = doc.Edits;
        T? Field<T>(string tag) where T : Control => _window.PropertyLines.SelectMany(c => c.GetLogicalDescendants().OfType<T>().Prepend(c as T)).FirstOrDefault(c => c != null && Equals(c.Tag, tag));
        MaterialPalette? Palette(int slot) => (Field<Button>($"own-material:{slot}")?.Flyout as Flyout)?.Content as MaterialPalette;
        RenderItem? Item(RfcPlacement p) => _window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, p));
        async Task Settled()
        {
            await Until(() => !_window.OwnModelsBusy && builder.Pending == 0, 60);
            await Frames(3);
        }
        async Task<RfcPlacement?> Put(Action add, int edits)
        {
            add();
            await Until(() => doc.Edits == edits, 60);
            await Settled();
            return doc.Edits == edits ? _window.SelectedRecord as RfcPlacement : null;
        }
        Vector3 Size(RfcPlacement p) => Item(p) is { } i ? i.Model.BoundsMax - i.Model.BoundsMin : default;

        // a stair of the usual sizes
        var stair = await Put(() => _window.AddShape(ShapeKind.Stairs), start + 1);
        var model = stair == null ? null : _window.OwnModelList.Find(stair.Name.Text);
        var materials = stair == null ? [] : Item(stair)?.Model.Materials.ToList() ?? [];
        Check("«Объекты → Простая форма → Лестница»: своя модель в проекте и в комнате, выбрана, из камня игры",
            stair != null && model is { Shape.Steps: 15 } && Vector3.Distance(Size(stair), new Vector3(150, 300, 450)) < 0.1f && Item(stair)?.Model.Path.Package == GameData.OwnModels &&
            materials.Count == 1 && materials[0] is { Albedo: not null, Normal: not null } && Field<NumericUpDown>("own-height")?.Value == 300 && File.Exists(project.ScenePath(OwnModels.File)),
            $"{stair?.Name.Text}: {(stair == null ? _window.StatusText : $"{Size(stair)}")}, материалы {string.Join(", ", materials.Select(m => m.Name))}; {_window.StatusText}");
        if (stair == null || model == null)
            return;

        // lower by its field, wooden steps from the palette; both back by Ctrl+Z
        if (Field<NumericUpDown>("own-height") is { } height)
            height.Value = 200;
        await Until(() => doc.Edits == start + 2, 10);
        await Settled();
        float low = Size(stair).Y;
        bool kept = OwnModels.Load(project).Find(stair.Name.Text)?.Shape?.Height == 200;
        Palette(Shapes.Top)?.Pick("wodpl02");
        await Until(() => doc.Edits == start + 3, 10);
        await Settled();
        var two = Item(stair)?.Model.Materials.Select(m => m.Name).Order().ToList() ?? [];
        while (doc.Edits > start + 1)
            _window.UndoEdit();
        await Settled();
        Check("размер и материал своей модели — в свойствах: видно сразу и в проекте; Ctrl+Z возвращает",
            low is > 199.9f and < 200.1f && kept && two.SequenceEqual(["ub6wl01", "wodpl02"]) && Math.Abs(Size(stair).Y - 300) < 0.1f && Item(stair)?.Model.Materials.Count == 1 &&
            OwnModels.Load(project).Find(stair.Name.Text)?.Shape?.Height == 300 && ReferenceEquals(_window.SelectedRecord, stair),
            $"высота 300 → {low} → {Size(stair).Y}; материалы {string.Join(", ", two)}; в файле {OwnModels.Load(project).Find(stair.Name.Text)?.Shape?.Height}");

        // the palette itself: a picture for every material offered
        if (Field<Button>("own-material:0")?.Flyout is Flyout { Content: MaterialPalette tiles } flyout)
        {
            flyout.Content = null;
            var alone = Ui.Ui.Quiet(new Window { Content = tiles, Width = 460, Height = 660 });
            alone.Show();
            await Until(() => tiles.GetLogicalDescendants().OfType<Image>().All(i => i.Source != null), 40);
            int empty = tiles.GetLogicalDescendants().OfType<Image>().Count(i => i.Source == null);
            await Task.Delay(100);
            PlainShot(alone, "own_palette.png");
            alone.Close();
            Check("палитра материалов: у каждого своя картинка", empty == 0 && tiles.GetLogicalDescendants().OfType<Image>().Count() == GameMaterials.All.Count, $"материалов {GameMaterials.All.Count}, без картинки {empty}");
        }

        // a small second storey: a slab on the stair's height, a wall with an arch, a column — for the picture too
        var origin = StoryStart.Player;
        int edits = doc.Edits;
        async Task<RfcPlacement?> Shape(string kind, Func<ShapeSizes, ShapeSizes> sizes, string sides, string top, Vector3 at, float turn = 0)
        {
            var made = OwnModels.AddShape(game, project, sizes(ShapeSizes.Default(kind)), sides, top);
            // the window reads the project's list anew, as after its own change
            _window.UseProject(null);
            _window.UseProject(project);
            await Settled();
            var p = doc.AddPlacement(made.Name, Matrix4x4.CreateRotationY(turn * MathF.PI / 180) * Matrix4x4.CreateTranslation(at));
            edits++;
            await Settled();
            return p;
        }
        doc.Move(stair, Matrix4x4.CreateRotationY(-MathF.PI / 2) * Matrix4x4.CreateTranslation(origin + new Vector3(-190, 0, -200)), "лестница к плите");
        edits++;
        var slab = await Shape(ShapeKind.Box, s => s with { Width = 400, Height = 25, Depth = 260 }, "ub6wl01", "wodpl02", origin + new Vector3(235, 275, -200));
        var arch = await Shape(ShapeKind.Wall, s => s with { Width = 400, Height = 275, Opening = 180, OpeningHeight = 230, Round = true }, "ubbpwl01", "ubbpwl01", origin + new Vector3(235, 0, -110));
        var column = await Shape(ShapeKind.Column, s => s with { Width = 45, Height = 275 }, "gothastonesmtha", "gothastonesmtha", origin + new Vector3(410, 0, -300));

        // a model file: a crate with a picture of its own, as Blender would save it
        var crate = Path.Combine(_dir, "Ящик со знаком.obj");
        WriteCrate(crate);
        var box = await Put(() => _window.AddOwnModel(crate), edits + 1);
        var taken = box == null ? null : _window.OwnModelList.Find(box.Name.Text);
        var own = box == null ? null : Item(box)?.Model.Materials.FirstOrDefault(m => m.Albedo?.Key.StartsWith(GameData.OwnTextures) == true);
        Check("«Своя модель из файла…»: ящик OBJ с картинкой — в комнате, картинка в проекте и в 3D",
            box != null && taken is { File: not null, Title: "Ящик со знаком" } && File.Exists(project.ScenePath(taken.File!)) && own?.Albedo is { Width: 64 } &&
            taken.Materials.Any(m => m.Picture != null && File.Exists(project.ScenePath(m.Picture))) && Vector3.Distance(Size(box), new Vector3(80, 60, 50)) < 0.1f,
            $"{box?.Name.Text ?? _window.StatusText}: {(box == null ? "" : Size(box).ToString())}; материалы {(box == null ? "" : string.Join(", ", Item(box)?.Model.Materials.Select(m => $"{m.Name} ← {m.TextureName}") ?? []))}");
        if (box != null)
        {
            doc.Move(box, Matrix4x4.CreateRotationY(0.5f) * Matrix4x4.CreateTranslation(origin + new Vector3(60, 0, 40)), "ящик");
            edits++;
        }
        edits++;
        await Settled();

        // close by: the picture for the documents, the properties of the crate
        var view = _window.View;
        var c = view.Camera;
        var (position, yaw, pitch, back, free) = (c.Position, c.Yaw, c.Pitch, c.Distance, view.FreeCamera);
        _window.SetWorkLight(true);
        _window.FreeCameraHere();
        view.Camera.Position = origin + new Vector3(60, 330, 560);
        view.Camera.LookAt(origin + new Vector3(80, 140, -190));
        if (box != null)
            _window.Select(Item(box));
        await Frames(6);
        await Shot("own_models.png");
        _window.ScrollPropertiesToEnd();
        await Frames(2);
        await WindowShot("window_own_models.png");
        _window.SetWorkLight(false);
        await Frames(3);
        await Shot("own_models_dark.png");
        (view.Camera.Position, view.Camera.Yaw, view.Camera.Pitch, view.Camera.Distance) = (position, yaw, pitch, back);
        if (!free)
            view.ToCharacterCamera(false);

        // the list of resources: a package of their own, found by the Russian name
        _window.ShowAssets();
        await Until(() => _window.Assets.Catalog != null, 60);
        _window.Assets.Filter(GameData.OwnModels, null, "");
        await Frames(2);
        int listed = _window.Assets.Shown.Count;
        _window.Assets.Filter(null, null, "лестница");
        await Frames(2);
        var found = _window.Assets.Shown.ToList();
        if (found.Count > 0)
            _window.Assets.List.SelectedItem = found[0];
        await Until(() => _window.Preview.Ready && _window.Preview.Model != null, 20);
        await Frames(3);
        await WindowShot("window_own_list.png");
        bool previewed = _window.Preview.Model?.Path.Package == GameData.OwnModels;
        _window.Assets.Filter(null, null, "");
        _window.ShowAssets(false);
        Check("«Ресурсы игры»: свои модели — отдельным пакетом, находятся по русскому имени, просмотр показывает",
            listed == _window.OwnModelList.Models.Count && listed == 5 && found.Any(a => a.Title == "Лестница") && previewed,
            $"в пакете {listed}; по слову «лестница»: {string.Join(", ", found.Select(a => a.Title ?? a.Name))}; в просмотре {_window.Preview.Model?.Path}");

        // the crate can be pushed: a body with the usual mass of such a thing, one step back
        if (box != null)
        {
            _window.Select(Item(box));
            await Frames(3);
            var moves = Field<CheckBox>("own-moves");
            if (moves != null)
                moves.IsChecked = true;
            await Settled();
            var (mass, body) = (_window.OwnModelList.Find(box.Name.Text)?.Mass, OwnModels.Build(game, project, _window.OwnModelList.Find(box.Name.Text)!).File.Nodes.Single());
            bool asked = Field<NumericUpDown>("own-mass") != null;
            Check("«Подвижная»: у ящика тело с массой, как у ящиков игры, и поле «Масса»",
                mass is > 3 and < 60 && asked && body.Flags1 == GameBody.NodeFlags && body.SubChunks.Any(k => k.Type == PhysicsBody.ChunkType && Math.Abs(PhysicsBody.Parse(k.Data).Mass - mass.Value) < 0.1f),
                $"масса {mass}, узел {body.Flags1:X}/{body.Flags2:X}, поле {asked}");
            doc.Undo();
            await Settled();
            Check("Ctrl + Z: ящик снова стоит на месте", _window.OwnModelList.Find(box.Name.Text) is { Mass: null } && Field<NumericUpDown>("own-mass") == null, $"масса {_window.OwnModelList.Find(box.Name.Text)?.Mass}");
        }

        // the stairs lead to the slab: the room gets high enough to walk there
        var levels = OwnModels.BuildModels(game, project, new List<string>());
        levels.Add(LevelPlaytest.StartRoomFrom(game, LevelObjects.Globals.Load(game), project, false, doc.Write()).ToBuiltLevel());
        var heights = LevelHeights.Fit(game, levels);
        Check("второй этаж: высота уровня подобрана по плите в конце лестницы", heights.Count == 1 && LevelHeights.Read(RfcReader.Parse(levels[^1].Data)).Walkable is >= 310 and <= 330,
            string.Join("; ", heights.DefaultIfEmpty("высота не изменена")));

        // «Где можно ходить»: the slab is green while the stairs lead to it, yellow without them
        _window.ShowWalk(true);
        await Until(() => _window.Walk != null && !_window.WalkBusy, 20);
        await Frames(3);
        bool? OnSlab() => _window.Walk is { } w && slab != null && w.Map.Under(slab.LocalMatrix.Translation + new Vector3(40, 25, 0)) is { } u ? w.Reached[(u.Z * w.Map.Width + u.X) * 2 + u.Layer] : null;
        bool? OnFloor() => _window.Walk is { } w && w.Map.Under(origin + new Vector3(-300, 0, 500)) is { } u ? w.Reached[(u.Z * w.Map.Width + u.X) * 2 + u.Layer] : null;
        var (withStairs, floor, text, hatching) = (OnSlab(), OnFloor(), _window.StatusText, _window.World.WalkLines.Count);
        view.Camera.Position = origin + new Vector3(-350, 760, 620);
        view.Camera.LookAt(origin + new Vector3(80, 100, -190));
        _window.Select(null);
        _window.SetWorkLight(true);
        await Frames(4);
        await Shot("walk_map.png");
        doc.Remove(stair);
        await Until(() => !_window.WalkBusy && OnSlab() != true, 20);
        await Frames(3);
        var without = OnSlab();
        await Shot("walk_map_no_stairs.png");
        _window.SetWorkLight(false);
        doc.Undo();
        await Until(() => !_window.WalkBusy && OnSlab() == true, 20);
        var back2 = OnSlab();
        _window.ShowWalk(false);
        await Frames(2);
        Check("«Где можно ходить»: на плиту персонаж дойдёт по лестнице; без лестницы — нет; Ctrl + Z возвращает",
            withStairs == true && floor == true && without != true && back2 == true && hatching > 300 && _window.World.WalkLines.Count == 0 && _window.Walk == null,
            $"со ступенями {withStairs}, пол {floor}, без лестницы {without}, снова {back2}; линий {hatching}. {text}");

        // in use — it stays; the check of the project names nothing wrong; the game's copy gets both packages
        var stays = _window.RemoveOwnModel(_window.OwnModelList.Find(stair.Name.Text)!);
        var problems = new List<string>();
        var built = OwnModels.BuildModels(game, project, problems);
        var overrides = LevelPlaytest.Overrides(built);
        Check("в копию игры идут два своих пакета; модель, что стоит в уровне, из проекта не убрать",
            stays?.Contains("стоит в этом уровне") == true && problems.Count == 0 && overrides.Count == 2 && overrides.All(o => o.IsNew) &&
            built.Count(b => b.Target.Package == GameData.OwnModels) == 5 && built.Count(b => b.Target.Package == GameData.OwnTextures) == 1,
            $"{stays}; записей {built.Count}, замечаний {problems.Count}");

        // saved and opened anew: the room shows them again
        bool saved = _window.SaveLevel();
        _window.NewStartRoom();
        await Until(() => _window.LevelLoaded && _window.Document != null && !ReferenceEquals(_window.Document, doc), 60);
        await Until(() => !_window.OwnModelsBusy && (_window.Builder?.Pending ?? 1) == 0, 60);
        await Frames(3);
        var again = _window.World.Items.Where(i => i.Tag is RfcPlacement && i.Model.Path.Package == GameData.OwnModels).ToList();
        Check("сохранённая комната открывается со своими моделями", saved && again.Count == 5 && (_window.Builder?.Problems.Count ?? 1) == 0,
            $"сохранено {saved}, своих моделей в виде {again.Count}; не загрузилось: {string.Join("; ", _window.Builder?.Problems ?? new())}");

        // without the project the game's own room is back
        _window.UseProject(before);
        _window.NewStartRoom();
        await Until(() => _window.LevelLoaded && _window.Document != null && (_window.Builder?.Pending ?? 1) == 0, 60);
        await Until(() => !_window.OwnModelsBusy, 20);
        await Frames(3);
        Check("другой проект — своих моделей нет", game.OwnPackages.Count == 0 == (_window.OwnModelList.Models.Count == 0) && _window.Document!.Write().AsSpan().SequenceEqual(written),
            $"моделей {_window.OwnModelList.Models.Count}, пакеты {string.Join(", ", game.OwnPackages)}");
        _ = (slab, arch, column);
    }

    /// <summary>A crate 80 × 60 × 50 cm (in metres, as programs save): planks of a picture with a mark, iron at the ends.</summary>
    private static void WriteCrate(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var picture = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                bool gap = y % 16 == 0, mark = Math.Abs(x - 32) + Math.Abs(y - 32) is > 12 and < 19;
                (byte r, byte g, byte b) = gap ? ((byte)40, (byte)26, (byte)14) : mark ? ((byte)190, (byte)40, (byte)30) : ((byte)(120 + y % 16), (byte)(84 + x % 7), (byte)52);
                int i = (y * 64 + x) * 4;
                (picture[i], picture[i + 1], picture[i + 2], picture[i + 3]) = (r, g, b, 255);
            }
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file)!, "crate mark.png"), TextureExport.EncodePng(picture, 64, 64));
        File.WriteAllText(Path.ChangeExtension(file, ".mtl"), "newmtl planks\nKd 1 1 1\nmap_Kd crate mark.png\nnewmtl iron\nKd 0.35 0.34 0.33\nNs 90\n", new UTF8Encoding(false));
        var s = new StringBuilder($"mtllib {name}.mtl\n");
        foreach (var v in new[] { "-0.4 0 0.25", "0.4 0 0.25", "0.4 0.6 0.25", "-0.4 0.6 0.25", "-0.4 0 -0.25", "0.4 0 -0.25", "0.4 0.6 -0.25", "-0.4 0.6 -0.25" })
            s.AppendLine("v " + v);
        s.Append("vt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nusemtl planks\nf 1/1 2/2 3/3 4/4\nf 6/1 5/2 8/3 7/4\nf 4/1 3/2 7/3 8/4\nusemtl iron\nf 2/1 6/2 7/3 3/4\nf 5/1 1/2 4/3 8/4\nf 5/1 6/2 2/3 1/4\n");
        File.WriteAllText(file, s.ToString(), new UTF8Encoding(false));
    }
}
