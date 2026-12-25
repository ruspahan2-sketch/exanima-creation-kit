using System.Diagnostics;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Eck.Core.Diagnostics;
using Eck.Core.Export;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Editor.App;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// Anything the editor shows goes to Blender (user's point 38, 0.9.58): the chosen object or objects, a thing of the library, a file of the game, the whole
/// scene — as a GLB with its materials, in the project's folder «exports», opened in Blender at once. What was modelled comes back through «Своя модель»,
/// which reads .blend files too.
/// </summary>
public sealed partial class MainWindow
{
    private const string BlenderTip = "Модель с материалами — в файл GLB (папка exports проекта) и сразу в Blender. Назад: «Библиотека → Своё → Своя модель» берёт .blend, .glb, .fbx, .obj";

    /// <summary>The last export (the self-test).</summary>
    public SceneExport.Result? LastExport { get; private set; }
    public bool ExportBusy { get; private set; }

    private Button BlenderButton(Action go)
    {
        var b = Ui.Button("В Blender", go, BlenderTip);
        b.Tag = "to-blender";
        return b;
    }

    /// <summary>What stands behind an entry of the scene, with its own zero; null — nothing with a model.</summary>
    private ExportThing? ThingOf(object entry)
    {
        var items = entry is RenderItem one && one.Tag is null ? Related(one).ToList()
            : _world.Items.Where(i => ReferenceEquals(i.Tag, entry) || entry is RenderItem r && (ReferenceEquals(i, r) || r.Tag != null && ReferenceEquals(i.Tag, r.Tag))).ToList();
        items.RemoveAll(i => i.Model.Parts.Count == 0);
        if (items.Count == 0)
            return null;
        var record = EditableRecord(entry is RenderItem { Tag: { } tag } ? tag : entry);
        var zero = record != null && record is not RfcNode ? LevelDocument.MatrixOf(record)
            : entry is StartRoom.Marker && _characterPoint is { } p ? Matrix4x4.CreateTranslation(p.Feet) : items[0].World;
        var name = record != null ? NameOfRecord(record) : null;
        return new ExportThing(string.IsNullOrWhiteSpace(name) ? EntryTitle(entry) is { Length: > 0 } t ? t : Label(items[0]) : name, zero, items);
    }

    /// <summary>«Объекты → Выбранное в Blender» (Ctrl + E).</summary>
    public void SelectedToBlender()
    {
        if (ManySelected)
        {
            var things = SelectionEntries.Select(ThingOf).OfType<ExportThing>().ToList();
            var pivot = GroupPivot();
            _ = ToBlender(things, $"{things.Count} вместе", Matrix4x4.CreateTranslation(pivot));
            return;
        }
        if (_selected is not { } item || ThingOf(_selectedEntry ?? item) is not { } thing)
        {
            _status.Text = "Для Blender сначала выберите объект с моделью: щёлкните по нему в 3D-виде или в списке.";
            return;
        }
        // one object stands at Blender's zero, straight, of its own size
        _ = ToBlender([thing], thing.Name, thing.Zero);
    }

    /// <summary>What turns on the right: a thing of the library.</summary>
    private void StageToBlender(string name)
    {
        if (_stage?.Scene is { } scene)
            _ = ToBlender([new ExportThing(name, Matrix4x4.Identity, scene.Items)], name, Matrix4x4.Identity);
        else
            _status.Text = "Модель ещё читается — попробуйте через секунду.";
    }

    /// <summary>«Объекты → Вся сцена в Blender».</summary>
    public void SceneToBlender()
    {
        if (_level == null)
        {
            _status.Text = "Сцена ещё не открыта.";
            return;
        }
        var things = new List<ExportThing>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var i in _world.Items.Where(i => i.Visible && _world.LayerVisible(i.Layer)))
        {
            if (i.Tag is LevelView.GridEntry or null)
                things.Add(new ExportThing(i.Part >= 0 ? i.Model.Parts[i.Part].Name.Trim() : i.Model.Path.Name, i.World, [i]));
            else if (seen.Add(i.Tag) && ThingOf(i.Tag) is { } thing)
                things.Add(thing);
        }
        _ = ToBlender(things, _sceneTitle, Matrix4x4.Identity);
    }

    /// <summary>The file, then Blender with it.</summary>
    public async Task<SceneExport.Result?> ToBlender(IReadOnlyList<ExportThing> things, string name, Matrix4x4 origin)
    {
        if (things.Count == 0 || ExportBusy)
            return null;
        ExportBusy = true;
        LastExport = null;
        try
        {
            var dir = _project is { } p ? Path.Combine(p.Directory, "exports") : Path.Combine(AppPaths.DataDir, "exports");
            Directory.CreateDirectory(dir);
            var stem = SafeFiles.SafeFileName(name.Trim());
            var file = Path.Combine(dir, stem + ".glb");
            // a file of that name may have been worked on: it is left alone
            for (int n = 2; File.Exists(file); n++)
                file = Path.Combine(dir, $"{stem} {n}.glb");
            _status.Text = $"Готовлю «{name}» для Blender: материалы…";
            var scene = new SceneForExport(things);
            foreach (var t in scene.Textures)
                scene.Give(t, await ReadPicture(t));
            _status.Text = $"Готовлю «{name}» для Blender: пишу файл…";
            var result = LastExport = await Task.Run(() =>
            {
                var back = Matrix4x4.Invert(origin, out var inverse) ? inverse : Matrix4x4.Identity;
                var roots = scene.Build().Select(r => r with { Place = r.Place * back }).ToList();
                return roots.Count > 0 ? SceneExport.SaveGlb(roots, file) : null;
            });
            if (result == null)
            {
                _status.Text = $"У «{name}» нет модели.";
                return null;
            }
            _project?.Note($"Для Blender: {Path.GetFileName(file)}");
            var said = $"«{name}» → {file} ({result.Triangles:N0} треугольников, картинок {result.Pictures})";
            if (Program.SelfTestDir != null)
                return result;
            if (await FindBlender() is { } exe)
            {
                BlenderApp.Open(exe, file);
                _status.Text = $"{said}. Открываю в Blender. Назад: «Библиотека → Своё → Своя модель» — берёт и .blend.";
            }
            else
            {
                _status.Text = $"{said}. Blender не найден — откройте файл сами: File → Import → glTF 2.0.";
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = false });
            }
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            _status.Text = $"В Blender не вышло: {ex.Message}";
            Log.Error("export", $"«{name}» в Blender не вышло", ex);
            return null;
        }
        finally
        {
            ExportBusy = false;
        }
    }

    private Task<(int, int, byte[])?> ReadPicture(CpuTexture t)
    {
        var done = new TaskCompletionSource<(int, int, byte[])?>();
        _view.RunOnGl(_ =>
        {
            try
            {
                done.TrySetResult(_view.Renderer?.ReadPicture(t));
            }
            catch (Exception ex)
            {
                Log.Warn("export", $"Картинка {t.Key} не прочитана: {ex.Message}");
                done.TrySetResult(null);
            }
        });
        return done.Task;
    }

    /// <summary>blender.exe: where it was, where it usually is, else the user shows it (once).</summary>
    private async Task<string?> FindBlender()
    {
        if (BlenderApp.Find() is { } found)
            return found;
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T("Где Blender? Укажите blender.exe (отмена — только сохранить файл)"), AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Blender (blender.exe)")) { Patterns = [BlenderApp.Exe] }],
        });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is not { } exe)
            return null;
        _settings.BlenderPath = BlenderApp.Chosen = exe;
        SaveSettings();
        return exe;
    }
}
