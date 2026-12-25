using System.Numerics;
using Eck.Core.Export;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.App;

/// <summary>Things of the view as files for Blender (user's point 38, 0.9.58): a thing, a creature in its clothes, a weapon of pieces, a wall, several at once, the whole room.</summary>
public sealed partial class SelfTest
{
    private async Task BlenderChecks()
    {
        _window.UseProject(EckProject.Create(Path.Combine(_dir, "projects", "Блендер"), "Блендер", _window.Game!.Install));
        _window.NewStartRoom();
        await WaitLevel(120);
        await Until(() => _window.Builder?.Pending == 0, 60);
        await Frames(5);
        async Task<(SceneExport.Result? Made, SourceModel? Read)> Export(Action go)
        {
            go();
            await Until(() => !_window.ExportBusy, 60);
            var r = _window.LastExport;
            return (r, r == null ? null : GltfFile.Read(r.File));
        }
        // the size of what the file holds, in centimetres of the game
        static Vector3 Size(SourceModel m)
        {
            var p = m.Positions.ToList();
            return (p.Aggregate(Vector3.Max) - p.Aggregate(Vector3.Min)) * 100;
        }
        static Vector3 SizeOf(IEnumerable<RenderItem> items, Matrix4x4 zero)
        {
            Matrix4x4.Invert(zero, out var back);
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var i in items)
            {
                var place = i.World * back;
                for (int p = 0; p < i.Model.Parts.Count; p++)
                    if (i.Part < 0 || i.Part == p)
                        foreach (var s in i.Model.Parts[p].Surfaces.Where(s => !s.Material.Hidden))
                            for (int k = s.FirstIndex; k < s.FirstIndex + s.IndexCount; k++)
                            {
                                int v = (int)i.Model.Indices[k] * CpuModel.Stride;
                                var at = Vector3.Transform(new Vector3(i.Model.Vertices[v], i.Model.Vertices[v + 1], i.Model.Vertices[v + 2]), i.Model.Parts[p].Transform * place);
                                (min, max) = (Vector3.Min(min, at), Vector3.Max(max, at));
                            }
            }
            return max - min;
        }
        string Say(SceneExport.Result? r, SourceModel? m) => r == null || m == null ? "файла нет" : $"{Path.GetFileName(r.File)}: объектов {r.Objects}, треугольников {r.Triangles}, картинок {r.Pictures}, {r.Bytes / 1024} КБ, размер {Size(m):0}";

        // 1. a thing of the room, by its button
        var shield = _window.OpenedLevel!.Objects.First(o => o.Model?.StartsWith("Shield", StringComparison.OrdinalIgnoreCase) == true);
        _window.SelectEntry(shield);
        await Frames(2);
        var button = _window.PropertyLines.OfType<Avalonia.Controls.Button>().FirstOrDefault(b => Equals(b.Tag, "to-blender"));
        var (thing, thingRead) = await Export(() => button?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)));
        var expected = SizeOf(_window.World.Items.Where(i => ReferenceEquals(i.Tag, shield)), shield.Instance.LocalMatrix);
        Check("вещь — в файл для Blender: размер, материалы с картинками", thing is { Pictures: >= 2 } && thingRead != null && Vector3.Distance(Size(thingRead), expected) < 0.5f && thingRead.Triangles.Count == thing.Triangles,
            $"{Say(thing, thingRead)}; ждали {expected:0}");
        var (again, _) = await Export(_window.SelectedToBlender);
        Check("второй раз — новый файл, прежний цел", again != null && thing != null && again.File != thing.File && File.Exists(thing.File), $"{Path.GetFileName(thing?.File)} и {Path.GetFileName(again?.File)}");

        // 2. a creature in its clothes, with what it holds
        var zombie = _window.OpenedLevel.Markers.First();
        _window.SelectEntry(zombie);
        await Until(() => _window.Builder?.Pending == 0, 60);
        await Frames(20);
        var (body, bodyRead) = await Export(_window.SelectedToBlender);
        var people = _window.World.Items.Where(i => ReferenceEquals(i.Tag, zombie)).ToList();
        Check("существо — в одежде и с оружием", body != null && bodyRead != null && body.Objects > 2 && body.Pictures >= 4 && Vector3.Distance(Size(bodyRead), SizeOf(people, zombie.Record!.Matrix)) < 1, Say(body, bodyRead));

        // 3. several at once keep their places; the whole room
        _window.SetSelection([shield, zombie]);
        await Frames(2);
        var (both, bothRead) = await Export(_window.SelectedToBlender);
        Check("несколько выбранных — вместе, на своих местах", both != null && bothRead != null && MathF.Abs(Size(bothRead).X - SizeOf(_window.World.Items.Where(i => ReferenceEquals(i.Tag, shield) || ReferenceEquals(i.Tag, zombie)), Matrix4x4.Identity).X) < 2,
            Say(both, bothRead));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (room, roomRead) = await Export(_window.SceneToBlender);
        Check("вся сцена", room != null && roomRead != null && room.Objects > 60 && room.Pictures > 20 && Size(roomRead).X > 1500, $"{Say(room, roomRead)}; {clock.Elapsed.TotalSeconds:0.0} с с чтением обратно");

        // 4. the library: a weapon the game puts together
        _window.ShowItems();
        await Until(() => _window.ItemEntries != null, 60);
        _window.ShowItems(_window.ItemEntries?.FirstOrDefault(e => e.Title.Contains("Longsword", StringComparison.OrdinalIgnoreCase) || e.Title.Contains("Long Sword", StringComparison.OrdinalIgnoreCase))?.Id);
        await Until(() => _window.Stage?.Scene != null, 30);
        await Frames(5);
        var stage = _window.ItemPanel.Children.OfType<Avalonia.Controls.WrapPanel>().SelectMany(w => w.Children.OfType<Avalonia.Controls.Button>()).FirstOrDefault(b => Equals(b.Tag, "to-blender"));
        var (sword, swordRead) = await Export(() => stage?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)));
        Check("вещь библиотеки — из правой панели", sword is { Pictures: >= 2 } && swordRead != null && sword.File != room?.File, Say(sword, swordRead));
    }
}
