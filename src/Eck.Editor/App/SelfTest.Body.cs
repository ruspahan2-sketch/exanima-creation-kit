using System.Numerics;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.App;

/// <summary>
/// «Внешность» (spec §6.1, 0.9.45): the people of the level drawn each with the build of its own record; a standing one
/// chosen — taller, fat, a woman, another skin, at random — the record's numbers and the body in the view follow at once,
/// other bytes of the record stay; Ctrl+Z takes everything back.
/// </summary>
public sealed partial class SelfTest
{
    /// <summary>A short run for the bodies alone (ECK_SELFTEST_ONLY=body): their checks and the sheets of hair and beards.</summary>
    public static bool BodyOnly => Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") == "body";

    /// <summary>A still shorter run: only the sheet of the people of these levels (ECK_SELFTEST_ONLY=people:exanima05,exanima06).</summary>
    public static string[] PeopleOf => Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") is { } only && only.StartsWith("people:", StringComparison.Ordinal)
        ? only["people:".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries) : [];

    private static bool IsClothes(RenderItem i) => i.Model.Path.Package.Equals(Apparel.Package, StringComparison.OrdinalIgnoreCase);

    /// <summary>A weapon, a shield or a torch in a creature's hands: assembled, or a model of the game's things.</summary>
    private static bool IsHeld(RenderItem i) => i.Model.Path.Package.Equals(FactoryRecipe.Package, StringComparison.OrdinalIgnoreCase) ||
                                                i.Model.Path.Package.Equals(LevelObjects.Library, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// One man of the level given weapons of every way to hold them, from the front and from the side: held by the grips of
    /// the game, standing in the stance for them. The picture is to look at; checked — each thing is there, near a hand.
    /// </summary>
    private async Task HeldSheet()
    {
        if (_window.Document is not { } doc || _window.Builder is not { } builder || _window.Game is not { } game)
            return;
        var marker = _window.OpenedLevel!.Markers.FirstOrDefault(m => m.Look?.RaceId == 1 && m.Record is { HasPose: false } r && doc.CharacterOf(r) is { } rec &&
                                                                      CharacterRecord.Type(rec) == CharacterRecord.Version7);
        if (marker?.Record is not { } creature)
            return;
        var db = LevelObjects.Globals.Load(game).Database;
        uint Id(string name) => db.Entries.FirstOrDefault(e => db.Name(e.Id) == name).Id;
        uint shield = Id("HeatShield HCG");
        var sets = new (string Title, uint Right, uint Left)[]
        {
            ("пустые руки", 0, 0), ("фальшион", Id("Falchion A"), 0), ("двуручный меч", Id("Sword 2hA"), 0), ("алебарда", Id("Halberd A"), 0),
            ("меч и щит", Id("Falchion A"), shield), ("топор и факел", Id("Hatchet A01"), StoryStart.TorchTemplate), ("два клинка", Id("Falchion A"), Id("Longknife A")),
        };
        _window.SetWorkLight(true);
        int edits = doc.Edits;
        const int w = 300, h = 520;
        var sheet = new byte[sets.Length * w * 2 * h * 4];
        var said = new List<string>();
        bool all = true;
        for (int k = 0; k < sets.Length; k++)
        {
            var (title, right, left) = sets[k];
            var rec = CharacterRecord.WithHand(CharacterRecord.WithHand(doc.CharacterOf(creature)!, 0, right), 1, left);
            int version = marker.BodyVersion;
            doc.SetCharacter(creature, rec, "лист оружия");
            await Until(() => marker.BodyVersion != version || k == 0, 5);
            await Until(() => builder.Pending == 0 && _window.World.Items.Any(i => ReferenceEquals(i.Tag, marker) && !IsHeld(i)), 20);
            _window.Select(null);
            var held = _window.World.Items.Where(i => ReferenceEquals(i.Tag, marker) && IsHeld(i)).ToList();
            int expected = (right != 0 ? 1 : 0) + (left != 0 ? 1 : 0);
            var feet = creature.Position;
            bool near = held.All(i => i.World.Translation is var at && at.Y - feet.Y is > 50 and < 190 && Vector2.Distance(new(at.X, at.Z), new(feet.X, feet.Z)) < 75);
            all &= held.Count == expected && near;
            said.Add($"{title}: {held.Count} ({string.Join(", ", held.Select(i => $"{i.Model.Path.Entry} {i.World.Translation.Y - feet.Y:0} см"))})");
            for (int side = 0; side < 2; side++)
            {
                float turn = marker.Yaw + (side == 0 ? 0.35f : 1.75f);
                var target = feet + new Vector3(0, 95, 0);
                _window.FreeCameraHere();
                _window.View.Camera.Position = target + new Vector3(MathF.Sin(turn), 0.12f, MathF.Cos(turn)) * 330;
                _window.View.Camera.LookAt(target);
                await Frames(4);
                if (await Shot("held_last.png") is not var (sw, sh, rgba))
                    continue;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int sx = Math.Clamp((int)(sw / 2.0 + (x - w / 2.0) * sh / h), 0, sw - 1), sy = y * sh / h;
                        System.Buffer.BlockCopy(rgba, (sy * sw + sx) * 4, sheet, (((side * h + y) * sets.Length * w) + k * w + x) * 4, 4);
                    }
            }
        }
        SavePng(Path.Combine(_dir, "held.png"), sets.Length * w, 2 * h, sheet);
        while (doc.Edits > edits && doc.CanUndo)
            _window.UndoEdit();
        await Until(() => builder.Pending == 0, 20);
        _window.SetWorkLight(false);
        Check("оружие, щит и факел — в руках, в стойке под них; по одному на вещь, у кистей", all, string.Join("; ", said));
    }

    /// <summary>Every weapon the game assembles, put together and painted by the kit: a picture to look at, its scale the same for all.</summary>
    private async Task WeaponSheet()
    {
        if (_window.Game is not { } game)
            return;
        var db = LevelObjects.Globals.Load(game).Database;
        var ids = db.Entries.Select(e => e.Id).Where(id => FactoryRecipe.EntryOf(db.Model(id)) != null).ToList();
        _window.SetWorkLight(true);
        const int w = 130, h = 420, columns = 17;
        const float tall = 230;
        int rows = (ids.Count + columns - 1) / columns;
        var sheet = new byte[columns * w * rows * h * 4];
        var at = new Vector3(0, 6000, 0);
        var missing = new List<string>();
        int painted0 = _window.View.Renderer?.PaintedWeapons ?? 0;
        for (int k = 0; k < ids.Count; k++)
        {
            uint id = ids[k];
            var model = await Task.Run(() => _window.Library.Weapon(game, db.Model(id)!, db.Part(id, RdbPart.Weapon), WorldBuilder.ExampleSeed(id)));
            if (model == null || model.Materials[0].Albedo == null)
                missing.Add($"{id} {db.Name(id)}");
            if (model == null)
                continue;
            var item = new RenderItem(model, Matrix4x4.CreateTranslation(at - model.Center));
            _window.World.Items.Add(item);
            _window.World.Touch();
            _window.FreeCameraHere();
            var camera = _window.View.Camera;
            float back = tall / 2 / MathF.Tan(camera.FovDegrees * MathF.PI / 360);
            camera.Position = at + new Vector3(0.25f, 0, 1) * back;
            camera.LookAt(at);
            await Frames(3);
            if (await Shot("weapon_last.png") is var (sw, sh, rgba))
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int sx = Math.Clamp((int)(sw / 2.0 + (x - w / 2.0) * sh / h), 0, sw - 1), sy = y * sh / h;
                        System.Buffer.BlockCopy(rgba, (sy * sw + sx) * 4, sheet, (((k / columns * h + y) * columns * w) + k % columns * w + x) * 4, 4);
                    }
            _window.World.Items.Remove(item);
            _window.World.Touch();
        }
        SavePng(Path.Combine(_dir, "weapons.png"), columns * w, rows * h, sheet);
        _window.SetWorkLight(false);
        var renderer = _window.View.Renderer;
        Check("все сборные оружия игры собраны из своих деталей и раскрашены", missing.Count == 0 && ids.Count >= 98 && renderer?.ClothErrors.Count == 0,
            $"оружий {ids.Count}, раскрашено {renderer?.PaintedWeapons - painted0}; не вышло: {string.Join(", ", missing)}; ошибки программ: {string.Join(" | ", renderer?.ClothErrors ?? [])}");
    }

    /// <summary>The standing people of the level from the front in the work light — how they are dressed, a picture to look at.</summary>
    /// <summary>A still shorter run: creatures of these races as «Библиотека» makes them, from three sides (ECK_SELFTEST_ONLY=races:4,5).</summary>
    public static int[] RacesOf => Environment.GetEnvironmentVariable("ECK_SELFTEST_ONLY") is { } only && only.StartsWith("races:", StringComparison.Ordinal)
        ? only["races:".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray() : [];

    /// <summary>The same view as a picture of the game: ECK_SELFTEST_CAMERA="x,y,z,to x,to y,to z,vertical angle" of its camera (0.9.49; work/trig/cam_read.py).</summary>
    private async Task GameView(string name)
    {
        if (Environment.GetEnvironmentVariable("ECK_SELFTEST_CAMERA") is not { Length: > 0 } seen ||
            seen.Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray() is not { Length: 7 } c)
            return;
        _window.FreeCameraHere();
        _window.View.Camera.FovDegrees = c[6];
        _window.View.Camera.Position = new(c[0], c[1], c[2]);
        _window.View.Camera.LookAt(new(c[3], c[4], c[5]));
        await Frames(6);
        await Shot($"camera_{name}.png");
    }

    private async Task FileShot(Eck.Core.Assets.AssetPath path)
    {
        var (browser, preview) = (_window.Assets, _window.Preview);
        _window.ShowAssets();
        await Until(() => !browser.Loading, 60);
        if (await Preview(path.Package, null, path.Entry, a => a.Path.Equals(path)) == null)
        {
            Check($"{path}: есть в списке файлов", false, "");
            return;
        }
        await Until(() => preview.Model?.Path == path && preview.View.Renderer is { LastVisibleItems: > 0 }, 20);
        await Frames(20, preview.View);
        await Shot($"file_{path.Entry}.png", preview.View);
        await WindowShot($"window_{path.Entry}.png");
        Check($"{path}: показан", preview.Model != null, string.Join(" | ", preview.InfoLines.Take(8)) + "; " + string.Join(", ", preview.Model?.Materials.Select(m => $"{m.Name}→{m.Albedo?.Key ?? "нет"} {m.Albedo?.Width}") ?? []));
    }

    private async Task RaceSheet(int race)
    {
        if (_window.Document is not { } doc || _window.Game is not { } game)
            return;
        var numbers = Eck.Core.Characters.RaceStats.Read(game.Read(Eck.Core.Characters.RaceStats.Target)).First(r => r.Id == race);
        var feet = StoryStart.Player + new Vector3(-250, 0, -60);
        string? why = _window.AddRace(race, numbers.Title, feet with { Y = 0 });
        await Until(() => _window.Builder?.Pending == 0, 60);
        await Frames(6);
        _window.Select(null);
        const int w = 460, h = 700;
        var sheet = new byte[4 * w * h * 4];
        for (int k = 0; k < 4; k++)
        {
            float turn = k switch { 0 => 0.35f, 1 => 0.35f, 2 => 1.7f, _ => 3.3f };
            _window.SetWorkLight(k > 0);
            var made = doc.Creatures.Last();
            var side = new Vector3(MathF.Sin(made.Yaw + turn), 0, MathF.Cos(made.Yaw + turn));
            var target = made.Position + new Vector3(0, 120, 0);
            _window.FreeCameraHere();
            _window.View.Camera.Position = target + side * 420 + new Vector3(0, 60, 0);
            _window.View.Camera.LookAt(target);
            await Frames(4);
            if (await Shot("race_last.png") is not var (sw, sh, rgba))
                continue;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int sx = Math.Clamp((int)(sw / 2.0 + (x - w / 2.0) * sh / h), 0, sw - 1), sy = y * sh / h;
                    System.Buffer.BlockCopy(rgba, (sy * sw + sx) * 4, sheet, (y * 4 * w + k * w + x) * 4, 4);
                }
        }
        // the head and the shoulders near by, from six sides
        var near = new byte[6 * w * w * 4];
        for (int k = 0; k < 6; k++)
        {
            float turn = k * MathF.PI / 3;
            var made = doc.Creatures.Last();
            var bounds = _window.World.Items.Where(i => i.Tag is Eck.Editor.Scene.LevelView.CreatureMarker m && ReferenceEquals(m.Record, made)).Select(i => i.WorldBounds).ToList();
            var side = new Vector3(MathF.Sin(made.Yaw + turn), 0, MathF.Cos(made.Yaw + turn));
            var target = made.Position with { Y = bounds.Max(b => b.Max.Y) - 35 };
            _window.FreeCameraHere();
            _window.View.Camera.Position = target + side * 170 + new Vector3(0, 40, 0);
            _window.View.Camera.LookAt(target);
            await Frames(4);
            if (await Shot("race_last.png") is not var (sw, sh, rgba))
                continue;
            for (int y = 0; y < w; y++)
                for (int x = 0; x < w; x++)
                {
                    int sx = Math.Clamp((int)(sw / 2.0 + (x - w / 2.0) * sh / w), 0, sw - 1), sy = y * sh / w;
                    System.Buffer.BlockCopy(rgba, (sy * sw + sx) * 4, near, (y * 6 * w + k * w + x) * 4, 4);
                }
        }
        SavePng(Path.Combine(_dir, $"race_{race}_head.png"), 6 * w, w, near);
        _window.SetWorkLight(false);
        SavePng(Path.Combine(_dir, $"race_{race}.png"), 4 * w, h, sheet);
        var parts = _window.World.Items.Where(i => i.Tag is Eck.Editor.Scene.LevelView.CreatureMarker m && ReferenceEquals(m.Record, doc.Creatures.Last())).ToList();
        Check($"раса {race} ({numbers.Title}) снята", why == null && _window.Builder?.Problems.Count == 0,
            $"{why}; частей {parts.Count}: {string.Join(", ", parts.SelectMany(p => p.Model.Materials).Distinct().Select(m => $"{m.Name}→{m.Albedo?.Key ?? "нет"}"))}; {string.Join("; ", _window.Builder?.Problems ?? [])}");
        doc.Undo();
        await Frames(2);
    }

    private async Task PeopleSheet(bool everyone = false, string file = "people.png")
    {
        var level = _window.OpenedLevel;
        if (level == null)
            return;
        _window.SetWorkLight(true);
        const int w = 300, h = 520, columns = 7;
        // everyone: other races and lying ones too, a few of each kind
        var people = everyone
            ? level.Markers.Where(m => m.Look != null).GroupBy(m => (m.Look!.RaceId, Lying: (m.Record ?? m.PoseRecord)?.HasPose == true)).OrderBy(g => g.Key.RaceId)
                .SelectMany(g => g.OrderByDescending(m => m.Worn.Count + m.Hands.Count(x => x != 0)).Take(g.Key.RaceId == 1 ? 4 : 6)).Take(4 * columns).ToList()
            : level.Markers.Where(m => m.Look != null && (m.Record ?? m.PoseRecord)?.HasPose != true && m.Worn.Count > 0).Take(3 * columns).ToList();
        if (people.Count == 0)
            return;
        int rows = (people.Count + columns - 1) / columns;
        var sheet = new byte[columns * w * rows * h * 4];
        for (int k = 0; k < people.Count; k++)
        {
            var m = people[k];
            var forward = Vector3.Normalize(new Vector3(MathF.Sin(m.Yaw + 0.4f), 0, MathF.Cos(m.Yaw + 0.4f)));
            bool lies = (m.Record ?? m.PoseRecord)?.HasPose == true;
            var target = m.Position + new Vector3(0, lies ? 15 : 95, 0);
            _window.FreeCameraHere();
            _window.View.Camera.Position = target + (lies ? new Vector3(0, 300, 60) : forward * (everyone && m.Look!.RaceId != 1 ? 340 : 260) + new Vector3(0, 60, 0));
            _window.View.Camera.LookAt(target);
            await Frames(4);
            if (await Shot("person_last.png") is not var (sw, sh, rgba))
                continue;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int sx = Math.Clamp((int)(sw / 2.0 + (x - w / 2.0) * sh / h), 0, sw - 1), sy = y * sh / h;
                    System.Buffer.BlockCopy(rgba, (sy * sw + sx) * 4, sheet, ((k / columns * h + y) * columns * w + k % columns * w + x) * 4, 4);
                }
        }
        SavePng(Path.Combine(_dir, file), columns * w, rows * h, sheet);
        _window.SetWorkLight(false);
        var renderer = _window.View.Renderer;
        if (everyone)
        {
            Check($"{file}: существа сняты", _window.Builder?.Problems.Count == 0,
                $"{string.Join("; ", people.Select((m, k) => $"{k + 1} раса {m.Look!.RaceId} {m.Title}"))}; не вышло: {string.Join("; ", _window.Builder?.Problems.Take(8) ?? [])}");
            return;
        }
        Check("лист людей уровня снят, одежда раскрашена программами игры", people.Count > 5 && renderer?.ClothErrors.Count == 0 && renderer.PaintedGarments > 5,
            $"людей {people.Count}; одето {_window.Builder?.DressedBodies}, вещей раскрашено {renderer?.PaintedGarments}; ошибки: {string.Join(" | ", renderer?.ClothErrors ?? [])}; " +
            $"не вышло: {string.Join("; ", _window.Builder?.Problems.Take(6) ?? [])}");
    }

    /// <summary>Every style of hair from two sides and every beard on one man, in the work light — pictures to look at.</summary>
    private async Task HairSheets()
    {
        if (_window.Document is not { } doc || _window.Builder is not { } builder || _window.Game is not { } game)
            return;
        var marker = _window.OpenedLevel!.Markers.FirstOrDefault(m => m.Look?.RaceId == 1 && m.Record is { HasPose: false } r && doc.CharacterOf(r) is { } rec &&
                                                                      CharacterRecord.Type(rec) == CharacterRecord.Version7);
        if (marker?.Record is not { } creature)
            return;
        _window.SetWorkLight(true);
        var living = (BodyBuild.Plain with { Female = false }).Write(CharacterLook.WithTone(doc.CharacterOf(creature)!, 0.5f, 0.3f));
        var camera = _window.View.Camera;
        const int cell = 360;
        async Task<byte[]> Head(HairLook hair, float turn)
        {
            var before = marker.Look;
            doc.SetCharacter(creature, hair.Write(living), "лист причёсок");
            await Until(() => marker.Look != before, 3);
            await Until(() => builder.Pending == 0 && _window.World.Items.Any(i => ReferenceEquals(i.Tag, marker)), 20);
            _window.Select(null);
            var feet = creature.Position;
            // the camera before the face (or beside it), a little above
            var forward = Vector3.Normalize(new Vector3(MathF.Sin(marker.Yaw + turn), 0, MathF.Cos(marker.Yaw + turn)));
            var eye = feet + new Vector3(0, 166, 0) + forward * 95 + new Vector3(0, 12, 0);
            camera.Position = eye;
            camera.LookAt(feet + new Vector3(0, 160, 0));
            _window.FreeCameraHere();
            _window.View.Camera.Position = eye;
            _window.View.Camera.LookAt(feet + new Vector3(0, 160, 0));
            await Frames(3);
            var shot = await Shot("hair_last.png");
            var crop = new byte[cell * cell * 4];
            if (shot is var (w, h, rgba))
                for (int y = 0; y < cell; y++)
                    for (int x = 0; x < cell; x++)
                    {
                        int side = Math.Min(w, h);
                        int sx = (w - side) / 2 + x * side / cell, sy = (h - side) / 2 + y * side / cell;
                        System.Buffer.BlockCopy(rgba, (sy * w + sx) * 4, crop, (y * cell + x) * 4, 4);
                    }
            return crop;
        }
        async Task Sheet(string name, IReadOnlyList<HairLook> looks, float[] turns)
        {
            const int columns = 6;
            int rows = (looks.Count * turns.Length + columns - 1) / columns;
            var sheet = new byte[columns * cell * rows * cell * 4];
            for (int k = 0; k < looks.Count * turns.Length; k++)
            {
                var c = await Head(looks[k % looks.Count], turns[k / looks.Count]);
                for (int y = 0; y < cell; y++)
                    System.Buffer.BlockCopy(c, y * cell * 4, sheet, ((k / columns * cell + y) * columns * cell + k % columns * cell) * 4, cell * 4);
            }
            SavePng(Path.Combine(_dir, name), columns * cell, rows * cell, sheet);
        }
        int styles = HairLook.Styles(game).Count;
        await Sheet("hair_styles.png", Enumerable.Range(1, styles).Select(i => new HairLook(i, i % 2 == 0, (byte)(i * 60 % 256), 150, 0, 0)).ToList(), [0.35f, 1.9f]);
        await Sheet("beards.png", Enumerable.Range(1, HairLook.Beards).Select(i => new HairLook(0, false, 40, 60, 0, i)).ToList(), [0.35f]);
        await Sheet("hair_colours.png", new[] { (0, 0), (0, 128), (0, 255), (85, 0), (85, 128), (85, 255), (170, 0), (170, 128), (170, 255) }
            .Select(p => new HairLook(9, false, (byte)p.Item1, (byte)p.Item2, 0, 1)).Append(new HairLook(9, false, 0, 128, 128, 1)).Append(new HairLook(9, false, 0, 128, 255, 1))
            .Append(new HairLook(3, true, 85, 200, 0, 0)).ToList(), [0.35f]);
        Check("листы причёсок и бород сняты", builder.Haircuts > styles, $"причёсок надето {builder.Haircuts}, стилей {styles}");
        _window.SetWorkLight(false);
    }

    private async Task BodyChecks()
    {
        if (_window.Document is not { } doc || _window.Builder is not { } builder)
        {
            Check("«Внешность» существа", false, "нет уровня");
            return;
        }
        var level = _window.OpenedLevel!;
        int people = level.Markers.Count(m => m.Look?.RaceId == 1);
        int own = level.Markers.Count(m => m.Look is { RaceId: 1 } l && l.Build != BodyBuild.Plain);
        // the zombie the other steps moved near the start: standing, whole
        var marker = level.Markers.FirstOrDefault(m => m.Look?.RaceId == 1 && m.Record is { HasPose: false } r && doc.CharacterOf(r) is { } rec &&
                                                       CharacterRecord.Type(rec) == CharacterRecord.Version7);
        if (marker?.Record is not { } creature)
        {
            Check("«Внешность» существа", false, "нет стоящего человека");
            return;
        }
        bool IsHair(RenderItem i) => i.Model.Path.Package.Equals(HairLook.Package, StringComparison.OrdinalIgnoreCase);
        List<RenderItem> Parts() => _window.World.Items.Where(i => ReferenceEquals(i.Tag, marker) && i.Visible && !IsHair(i) && !IsClothes(i) && !IsHeld(i)).ToList();
        List<RenderItem> Hairs() => _window.World.Items.Where(i => ReferenceEquals(i.Tag, marker) && IsHair(i)).ToList();
        // the body's height (cm) and its volume (litres)
        (float Tall, float Litres) Size()
        {
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            double volume = 0;
            foreach (var p in Parts())
            {
                min = Vector3.Min(min, p.Model.BoundsMin);
                max = Vector3.Max(max, p.Model.BoundsMax);
                var t = p.Model.Triangles;
                for (int i = 0; i + 2 < t.Length; i += 3)
                    volume += Vector3.Dot(t[i], Vector3.Cross(t[i + 1], t[i + 2])) / 6;
            }
            return (max.Y - min.Y, (float)(Math.Abs(volume) / 1000));
        }
        async Task Drawn(CharacterLook before)
        {
            await Until(() => marker.Look != before, 5);
            await Until(() => builder.Pending == 0 && Parts().Count > 0, 20);
            await Frames(2);
        }
        _window.Select(Parts().FirstOrDefault());
        await Frames(2);
        T? Field<T>(string tag) where T : Control => _window.PropertyLines.SelectMany(c => c.GetLogicalDescendants().OfType<T>().Prepend(c as T))
                                                                         .FirstOrDefault(c => c != null && Equals(c.Tag, tag));
        var before = doc.CharacterOf(creature)!;
        int edits0 = doc.Edits;
        var build = BodyBuild.Read(before)!.Value;
        var palette = Field<StackPanel>("skin-palette");
        int swatches = palette?.GetLogicalDescendants().OfType<Border>().Count() ?? 0;
        Check("люди уровня нарисованы каждый со своим телосложением из записи; у выбранного — блок «Внешность» и 21 цвет кожи",
            people > 20 && own == people && builder.ShapedBodies >= people && Field<NumericUpDown>("body-height") is { } h0 &&
            MathF.Abs((float)h0.Value!.Value - Ui.MainWindow.HeightCm(build.Height)) <= 0.5f && swatches == 21,
            $"людей {people}, со своим телом {own}, тел построено {builder.ShapedBodies}; «{marker.Title}»: рост {Field<NumericUpDown>("body-height")?.Value} см, цветов {swatches}");

        // taller and fat: the numbers of the record, the body in the view
        var size0 = Size();
        var look = marker.Look!;
        if (Field<NumericUpDown>("body-height") is { } height)
            height.Value = 193;
        await Drawn(look);
        var size1 = Size();
        look = marker.Look!;
        if (Field<NumericUpDown>("body-fat") is { } thin)
            thin.Value = 0;
        await Drawn(look);
        var size2 = Size();
        look = marker.Look!;
        if (Field<NumericUpDown>("body-fat") is { } fat)
            fat.Value = 100;
        await Drawn(look);
        var size4 = Size();
        var tall = BodyBuild.Read(doc.CharacterOf(creature)!)!.Value;
        float expected = Ui.MainWindow.HeightCm(-1) - Ui.MainWindow.HeightCm(build.Height);
        Check("«Рост» 193 см и «Полнота» 0, потом 100 % — в записи −1 и 1, тело в виде сразу выше, тоньше и толще",
            tall.Height == -1 && tall.Fat == 1 && MathF.Abs(size1.Tall - size0.Tall - expected) < 3 && size4.Litres > size2.Litres * 1.15f && Parts().Count == 1,
            $"рост записи {build.Height:0.00} → {tall.Height}; тело {size0.Tall:0.0} → {size1.Tall:0.0} см (ждали +{expected:0.0}); худой {size2.Litres:0.0} л, толстый {size4.Litres:0.0} л");

        // a woman: the sex bit and nothing else of that field
        look = marker.Look!;
        uint sexField = BitConverter.ToUInt32(doc.CharacterOf(creature)!, BodyBuild.SexAt);
        var sex = _window.PropertyLines.SelectMany(c => c.GetLogicalDescendants().OfType<ComboBox>())
            .FirstOrDefault(b => b.ItemsSource is IReadOnlyList<string> l && l.Contains("Женщина"));
        if (sex != null)
            sex.SelectedIndex = build.Female ? 0 : 1;
        await Drawn(look);
        uint sexNow = BitConverter.ToUInt32(doc.CharacterOf(creature)!, BodyBuild.SexAt);
        bool other = marker.Look!.Female == !build.Female && sexNow == (sexField ^ 1);
        await KeepShot("body_changed.png");

        // another skin colour, then everything at random
        look = marker.Look!;
        _window.RandomBody(marker, creature, doc, 7);
        await Drawn(look);
        var random = BodyBuild.Read(doc.CharacterOf(creature)!)!.Value;
        bool tone = marker.Look!.Tone != look.Tone && marker.Look.Shade != look.Shade;
        await KeepShot("body_random.png");
        Check("«Пол» меняет один бит записи; «Случайная внешность» — рост, полноту, мускулы, возраст и цвет кожи одной правкой",
            other && random.Female == marker.Look.Female && tone && doc.Edits == edits0 + 5,
            $"пол {look.Female}, поле 0x{sexField:X8} → 0x{sexNow:X8}; случайная: {random}; цвет кожи другой: {tone}; правок {doc.Edits - edits0}");

        // a ponytail: the model of the style on the head, the tail behind the back — so the man faces where his record says
        async Task Pick(string tag, int index)
        {
            var was = marker.Look!;
            if (Field<ComboBox>(tag) is { } box)
                box.SelectedIndex = index;
            await Drawn(was);
        }
        int styles = Field<ComboBox>("body-hair")?.ItemCount ?? 0;
        if (marker.Look!.Female)
            await Pick("body-sex", 0);
        await Pick("body-hair", 0);
        int bald = Hairs().Count;
        await Pick("body-hair", 3);
        await Until(() => Hairs().Count > 0, 10);
        var front = new Vector3(MathF.Sin(marker.Yaw), 0, MathF.Cos(marker.Yaw));
        float tail = 0, up = 0;
        if (Hairs().FirstOrDefault() is { } hair)
        {
            var points = hair.Model.Parts[hair.Part].Surfaces.SelectMany(s => Enumerable.Range(s.FirstIndex, s.IndexCount)).Select(i => (int)hair.Model.Indices[i] * CpuModel.Stride)
                .Select(o => Vector3.Transform(new Vector3(hair.Model.Vertices[o], hair.Model.Vertices[o + 1], hair.Model.Vertices[o + 2]), hair.Model.Parts[hair.Part].Transform * hair.World)).ToList();
            var middle = points.Aggregate(Vector3.Zero, (a, p) => a + p) / points.Count;
            tail = Vector3.Dot(points.MinBy(p => p.Y) - middle, front);
            up = points.Max(p => p.Y) - Parts()[0].WorldBounds.Max.Y;
        }
        await Pick("body-beard", 2);
        var bearded = _window.World.Items.FirstOrDefault(i => ReferenceEquals(i.Tag, marker) && !IsHair(i) && !IsClothes(i) && !IsHeld(i))?.MaterialOverride?.Source ?? "";
        await KeepShot("body_hair.png");
        Field<StackPanel>("hair-palette")?.BringIntoView();
        await Frames(2);
        await WindowShot("window_body.png");
        Check("«Причёска»: у «Нет» волос нет, хвост — сзади (значит, существо стоит лицом туда, куда смотрит его запись); «Борода» — в краске кожи; 21 цвет волос",
            styles == HairLook.Styles(_window.Game!).Count + 1 && bald == 0 && tail < -8 && MathF.Abs(up) < 6 && marker.Look!.Hair is { Style: 3, Beard: 2 } &&
            bearded.Contains("борода 2") && Field<StackPanel>("hair-palette")?.GetLogicalDescendants().OfType<Border>().Count() == 21 && Hairs()[0].MaterialOverride?.Hair == true,
            $"причёсок в списке {styles - 1}, при «Нет» моделей {bald}; конец хвоста в {-tail:0} см за головой, верх волос {up:+0.0;-0.0} см от макушки; кожа: {bearded}");

        // another race: the body of skeletons, one byte of the record
        var human = doc.CharacterOf(creature)!;
        int[] ids = RaceTable.Load(_window.Game!).Keys.OrderBy(id => id).ToArray();
        await Pick("body-race", Array.IndexOf(ids, 2));
        var bony = doc.CharacterOf(creature)!;
        var bones = Parts();
        await KeepShot("body_race.png");
        Check("«Раса» — «Скелет»: тело скелета из его частей, без волос и блока «Внешность»; в записи изменился один байт",
            marker.Look!.RaceId == 2 && bones.Count >= 10 && bones.All(p => p.Model.Path.Entry.StartsWith("skel", StringComparison.OrdinalIgnoreCase)) && Hairs().Count == 0 &&
            Field<NumericUpDown>("body-height") == null && Enumerable.Range(0, human.Length).Count(i => human[i] != bony[i]) == 1,
            $"раса {marker.Look!.RaceId}, частей {bones.Count} ({bones.FirstOrDefault()?.Model.Path.Entry}), причёсок {Hairs().Count}; " +
            $"байтов изменилось {Enumerable.Range(0, human.Length).Count(i => human[i] != bony[i])}");

        // an ogre in a man's clothes: they tear in the game (0.9.49), the panel says so; on a skeleton they hold
        bool quiet = Field<TextBlock>("creature-race-clothes") == null;
        await Pick("body-race", Array.IndexOf(ids, 4));
        await Until(() => Field<TextBlock>("creature-race-clothes") != null, 5);
        Check("«Раса» — «Огр» у одетого человека: предупреждение, что одежда на этом теле рвётся; у скелета его нет",
            marker.Look!.RaceId == 4 && marker.Worn.Count > 0 && quiet && Field<TextBlock>("creature-race-clothes")?.Text?.Contains("рвётся") == true,
            $"раса {marker.Look!.RaceId}, надето {marker.Worn.Count}; «{Field<TextBlock>("creature-race-clothes")?.Text}»");

        // back
        while (doc.Edits > edits0 && doc.CanUndo)
            _window.UndoEdit();
        await Until(() => marker.Look!.Build == build && builder.Pending == 0 && Parts().Count > 0, 20);
        await Frames(2);
        var size3 = Size();
        Check("Ctrl+Z подряд до начала — запись и тело как были, тело одно (опоздавшие не встали рядом)",
            doc.CharacterOf(creature)!.SequenceEqual(before) && marker.Look!.Build == build && MathF.Abs(size3.Tall - size0.Tall) < 0.1f && Parts().Count == 1 && Hairs().Count <= 1,
            $"запись прежняя: {doc.CharacterOf(creature)!.SequenceEqual(before)}; тело {size3.Tall:0.0} см, частей {Parts().Count}, причёсок {Hairs().Count}");

        // the camera close to the chosen body, a picture, the camera back
        async Task KeepShot(string name)
        {
            var view = _window.View;
            var c = view.Camera;
            var (position, yaw, pitch, distance, free) = (c.Position, c.Yaw, c.Pitch, c.Distance, view.FreeCamera);
            var feet = creature.Position;
            view.Frame(feet + new Vector3(-60, 0, -60), feet + new Vector3(60, 195, 60), animate: false);
            await Frames(4);
            await Shot(name);
            (c.Position, c.Yaw, c.Pitch, c.Distance) = (position, yaw, pitch, distance);
            if (!free)
                view.ToCharacterCamera(false);
            await Frames(1);
        }
    }
}
