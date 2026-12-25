using System.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;
using Eck.Core.Assets;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>The resource browser: the list of everything, search, the preview of each kind, thumbnails, extraction.</summary>
public sealed partial class SelfTest
{
    private static async Task<bool> Until(Func<bool> done, double seconds)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed.TotalSeconds > seconds)
                return false;
            await Task.Delay(100);
        }
        return true;
    }

    /// <summary>Chooses the first shown resource that matches and waits for its preview.</summary>
    private async Task<AssetInfo?> Preview(string? package, string? group, string search, Func<AssetInfo, bool>? pick = null)
    {
        var browser = _window.Assets;
        browser.Filter(package, group, search);
        var item = browser.Shown.FirstOrDefault(pick ?? (_ => true));
        if (item == null)
            return null;
        browser.List.SelectedItem = item;
        await Until(() => _window.Preview.Asset == item && _window.Preview.Ready, 30);
        return item;
    }

    private async Task AssetChecks()
    {
        var browser = _window.Assets;
        var preview = _window.Preview;
        var thumbs = _window.Thumbs;
        _window.ShowAssets();
        var clock = Stopwatch.StartNew();
        await Until(() => !browser.Loading, 60);
        var catalog = browser.Catalog;
        // the project's own models (a shape dragged in by an earlier check) are a package of their own
        var files = catalog?.Items.Where(a => !GameData.IsOwn(a.Path.Package)).ToList() ?? [];
        var groups = files.GroupBy(AssetCatalog.KindGroup).ToDictionary(g => g.Key, g => g.Count());
        int packages = files.Select(a => a.Path.Package).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Check("ресурсы игры: весь список", files.Count > 17000 && packages == 12,
            $"за {clock.Elapsed.TotalSeconds:F1} с: {files.Count} ресурсов в {packages} пакетах; " +
            string.Join(", ", groups.Select(g => $"{g.Key} {g.Value}")));
        if (catalog == null)
            return;
        Check("ресурсы игры: уровни отмечены", groups.GetValueOrDefault("Уровни") >= 20, $"уровней {groups.GetValueOrDefault("Уровни")}");

        // a model: search, choose, the 3D preview draws it
        var torch = await Preview(null, null, "torcha02");
        Check("поиск находит факел", torch?.Path.ToString().Equals("Objects.rpk/torcha02", StringComparison.OrdinalIgnoreCase) == true,
            "найдено: " + string.Join(", ", browser.Shown.Take(5).Select(a => a.Path)));
        await Until(() => preview.View.Renderer is { } r && r.LastVisibleItems > 0, 15);
        var modelShot = await Shot("preview_model.png", preview.View);
        bool modelDrawn = modelShot is { } ms && !new Picture(ms.Item1, ms.Item2, ms.Item3).IsFlat();
        Check("просмотр модели (3D)", preview.Model != null && modelDrawn,
            $"модель {preview.Model?.Path}, частей {preview.Model?.Parts.Count}, кадр {(modelShot is { } m ? $"{m.Item1}×{m.Item2}" : "нет")}, " +
            $"на GPU моделей {preview.View.Renderer?.UploadedModels}; " + string.Join(" | ", preview.InfoLines.Take(3)));

        // «В уровнях игры»: where the torch stands (ТЗ §12.1, поиск зависимостей)
        await Until(() => preview.UsageText.Length > 0, 20);
        Check("«В уровнях игры»: факел TorchA02 найден на аренах, а в exanima01 его нет (факел начала ставит код игры)",
            preview.UsageText.Contains("arena3 ×2") && !preview.UsageText.Contains("exanima01") && !preview.UsageText.StartsWith("Ни в одном"),
            preview.UsageText);

        // the preview keeps only what it shows on the GPU: another model replaces the torch there
        var chair = await Preview("Objlib.rpk", "Модели", "chair");
        await Until(() => preview.View.Renderer is { } r && r.LastVisibleItems > 0 && preview.Model?.Path == chair?.Path, 10);
        await Frames(3, preview.View);
        Check("просмотр не копит модели на видеокарте", preview.View.Renderer?.UploadedModels == 1,
            $"{chair?.Path}: на GPU моделей {preview.View.Renderer?.UploadedModels}, текстур {preview.View.Renderer?.UploadedTextures}");

        // a texture
        var skin = await Preview(null, "Текстуры", "humandifm");
        Check("просмотр текстуры", preview.ShownPicture is { } p && !p.IsFlat(),
            $"{skin?.Path}: {preview.ShownPicture?.Width}×{preview.ShownPicture?.Height}; " + string.Join(" | ", preview.InfoLines.Take(3)));
        if (preview.ShownPicture is { } pic)
            SavePng(Path.Combine(_dir, "preview_texture.png"), pic.Width, pic.Height, pic.Rgba);

        // a sound: its header is read (nothing is played in the self-test)
        var sound = await Preview("Sound.rpk", "Звуки", "");
        Check("просмотр звука", preview.Sound is { Seconds: > 0 }, $"{sound?.Path}: {preview.Sound?.Describe() ?? "заголовок не прочитан"}");

        // who uses a sound and where a thing lies or is held (0.9.30, ТЗ §12.1 поиск зависимостей)
        var hit = await Preview("Sound.rpk", "Звуки", "wh_sworda01");
        await Until(() => preview.UsageText.StartsWith("Набор звуков удара"), 20);
        string hitText = preview.UsageText;
        var crystal = await Preview("Objects.rpk", null, "powercrystala");
        await Until(() => preview.UsageText.Contains("у существ"), 20);
        Check("«Кто использует» у звука удара — оружие этого набора; «В уровнях игры» у вещи — хранилища и существа",
            hit != null && hitText.Contains("WH_SwordA") && hitText.Contains("у 74 шаблонов") && crystal != null &&
            preview.UsageText.Contains("лежит в хранилищах: 3 из") && preview.UsageText.Contains("у существ (в руках, надето, в сумке): 2 из"),
            $"{hit?.Path}: {hitText[..Math.Min(hitText.Length, 120)]}… | {crystal?.Path}: {preview.UsageText.Replace('\n', ' ')}");

        // a material of a library: its layers and its colour texture
        var material = await Preview(null, "Материалы", "uw01");
        Check("просмотр материала", material != null && preview.InfoLines.Any(l => l.StartsWith("Слои")),
            $"{material?.Path}: картинка {(preview.ShownPicture != null ? "есть" : "нет")}; " + string.Join(" | ", preview.InfoLines.Take(6)));

        // a level: what it holds
        var level = await Preview(null, "Уровни", "menuscene");
        Check("сведения об уровне", level != null && preview.InfoLines.Any(l => l.StartsWith("Объектов уровня")),
            $"{level?.Path}: " + string.Join(" | ", preview.InfoLines.Take(8)));

        // thumbnails of the rows on screen (drawn in the main view's GL context), first models, then textures
        await ThumbnailCheck("Objects.rpk", "миниатюры моделей на экране", "thumbs_objects.png");
        await ThumbnailCheck("Textures.rpk", "миниатюры текстур на экране", "thumbs_textures.png");

        // the browser in the window, with the preview of a model
        browser.Filter("Objects.rpk", null, "");
        await Until(() => thumbs.Queued == 0, 30);
        await Preview("Objects.rpk", null, "", a => a.Name.Equals("torcha02", StringComparison.OrdinalIgnoreCase));
        await Until(() => preview.View.Renderer is { } r && r.LastVisibleItems > 0, 10);
        await WindowShot("browser.png");

        // extraction: a model as GLB, a texture as PNG, into the self-test's folder
        var outDir = Path.Combine(_dir, "extracted");
        await Preview(null, null, "torcha02");
        var glb = await preview.ExtractTo(outDir);
        await Preview(null, "Текстуры", "humandifm");
        var png = await preview.ExtractTo(outDir);
        Check("извлечение: модель в GLB, текстура в PNG",
            glb.Any(f => f.EndsWith(".glb") && new FileInfo(f).Length > 1000) && png.Any(f => f.EndsWith(".png") && new FileInfo(f).Length > 1000),
            string.Join(", ", glb.Concat(png).Select(f => $"{Path.GetFileName(f)} {(File.Exists(f) ? new FileInfo(f).Length / 1024 : 0)} КБ")));

        // own pictures in place of game textures (0.9.21)
        await TextureChecks();
        // own sounds in place of the game's (0.9.42)
        await SoundChecks();
        _window.ShowAssets(false);
    }

    /// <summary>Every row on screen of a package gets its picture; a contact sheet of them is saved.</summary>
    private async Task ThumbnailCheck(string package, string name, string sheet)
    {
        var browser = _window.Assets;
        var thumbs = _window.Thumbs;
        browser.Filter(package, null, "");
        browser.List.ScrollIntoView(0);
        var clock = Stopwatch.StartNew();
        int before = thumbs.Made, disk = thumbs.FromDisk;
        List<AssetInfo> Rows() => browser.List.GetRealizedContainers().Select(c => c.DataContext).OfType<AssetInfo>()
            .Where(Thumbnails.Supports).ToList();
        bool done = await Until(() => Rows() is { Count: >= 4 } rows && rows.All(a => thumbs.TryGet(a) != null), 60);
        var rows = Rows();
        Check(name, done, $"строк на экране {rows.Count}, с картинкой {rows.Count(a => thumbs.TryGet(a) != null)} за {clock.Elapsed.TotalSeconds:F1} с " +
                          $"(нарисовано {thumbs.Made - before}, с диска {thumbs.FromDisk - disk}), в очереди {thumbs.Queued}, папка {thumbs.DiskDirectory}");
        ContactSheet(rows, sheet);
    }

    /// <summary>The thumbnails of some rows in a grid (6 across): to judge them by eye.</summary>
    private void ContactSheet(List<AssetInfo> items, string name)
    {
        const int cell = Thumbnails.Size, across = 6;
        int rows = Math.Max(1, (items.Count + across - 1) / across);
        int w = cell * across, h = cell * rows;
        var sheet = new byte[w * h * 4];
        for (int i = 0; i < items.Count; i++)
        {
            if (_window.Thumbs.TryGet(items[i]) is not { } bitmap)
                continue;
            var px = Pixels(bitmap);
            if (px == null)
                continue;
            var (bw, bh, rgba) = px.Value;
            int ox = i % across * cell, oy = i / across * cell;
            for (int y = 0; y < Math.Min(bh, cell); y++)
                Buffer.BlockCopy(rgba, y * bw * 4, sheet, ((oy + y) * w + ox) * 4, Math.Min(bw, cell) * 4);
        }
        for (int i = 3; i < sheet.Length; i += 4)
            sheet[i] = 255;
        SavePng(Path.Combine(_dir, name), w, h, sheet);
    }

    private static (int W, int H, byte[] Rgba)? Pixels(Bitmap bitmap)
    {
        try
        {
            int w = bitmap.PixelSize.Width, h = bitmap.PixelSize.Height;
            var data = new byte[w * h * 4];
            unsafe
            {
                fixed (byte* p = data)
                    bitmap.CopyPixels(new PixelRect(0, 0, w, h), (nint)p, data.Length, w * 4);
            }
            // pictures loaded from PNG come as BGRA, the ones made in memory as RGBA
            if (bitmap.Format is { } f && f.ToString().StartsWith("Bgra", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < data.Length; i += 4)
                    (data[i], data[i + 2]) = (data[i + 2], data[i]);
            }
            return (w, h, data);
        }
        catch
        {
            return null;
        }
    }
}
