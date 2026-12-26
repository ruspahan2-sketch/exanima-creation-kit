using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rpk;
using Eck.Core.Language;
using Eck.Core.Levels;
using Eck.Core.Mods;
using Eck.Core.Projects;

namespace Eck.Installer;

/// <summary>
/// "--selftest &lt;folder&gt; [mod.eckmod]": the window off-screen does what a player does — the mod is added and checked
/// against the game, «Установить» builds the copy in &lt;folder&gt;\copy (it must be on the game's drive for hard links),
/// the copy's level is the mod's, the copy shows in the list, a picture of the window is saved, the copy is removed.
/// Without a mod file one is built first: the kit's start room in place of the first level. report.json like the
/// editor's; exit code 0 — all checks passed.
/// </summary>
public sealed class InstallerSelfTest(InstallerWindow window, string dir)
{
    private readonly List<(string Name, bool Ok, string Details)> _checks = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private void Check(string name, bool ok, string details)
    {
        _checks.Add((name, ok, details));
        Log.Write(ok ? LogLevel.Info : LogLevel.Error, "selftest", $"{(ok ? "OK  " : "FAIL")} {name}: {details}");
    }

    public async Task<int> Run()
    {
        Directory.CreateDirectory(dir);
        try
        {
            await Steps();
        }
        catch (Exception ex)
        {
            Check("самопроверка без исключений", false, ex.ToString());
        }
        int passed = _checks.Count(c => c.Ok);
        var report = new
        {
            passed,
            total = _checks.Count,
            seconds = Math.Round(_clock.Elapsed.TotalSeconds, 1),
            checks = _checks.Select(c => new { name = c.Name, ok = c.Ok, details = c.Details }),
        };
        await File.WriteAllTextAsync(Path.Combine(dir, "report.json"), JsonSerializer.Serialize(report, EckJson.Options));
        return passed == _checks.Count ? 0 : 1;
    }

    private async Task Steps()
    {
        await Wait(0.3);
        Check("окно самопроверки — вне экранов пользователя", Eck.Editor.App.OffScreen.IsOff(window),
            $"окно {Eck.Editor.App.OffScreen.Where(window)?.ToString() ?? "?"}");
        var game = window.Game;
        Check("игра найдена", game != null, game?.Install.Directory ?? "нет");
        if (game == null)
            return;

        // a mod: given, else the kit's start room in place of the first level
        var file = Program.Files.FirstOrDefault(f => f.EndsWith(ModManifest.Extension, StringComparison.OrdinalIgnoreCase));
        if (file == null)
        {
            var projectDir = Path.Combine(dir, "project");
            if (Directory.Exists(projectDir))
                Directory.Delete(projectDir, true);
            var project = EckProject.Create(projectDir, "Самопроверка установщика", game.Install);
            file = Path.Combine(dir, "Стартовая комната 1.0" + ModManifest.Extension);
            var content = await Task.Run(() => ModBuilder.Collect(game, project, startRoom: true));
            await Task.Run(() => ModBuilder.Build(game, project.Id, new ModInfo("Стартовая комната", "ECK", "1.0",
                "Новая игра начинается в стартовой комнате редактора."), content, file));
        }
        // what every copy had before is there as mods from the beginning
        bool usual = KitMods.Usual.All(f => window.Mods.Any(m => ModShelf.FeatureOf(m.Manifest) == f));
        Check("сетевая игра, сохранение и загрузка — отдельные моды, они в списке сразу", usual && window.Plan is { CanInstall: true }, string.Join(" | ", window.Mods.Select(m => m.Title)));
        if (window.Mods.All(m => ModShelf.FeatureOf(m.Manifest) != null))
            window.AddMod(file);
        await Wait(0.2);
        var mod = window.Mods.FirstOrDefault(m => ModShelf.FeatureOf(m.Manifest) == null);
        Check("мод добавлен и проверен: подходит к игре", mod != null && window.Plan is { CanInstall: true },
            mod == null ? "не открылся: " + window.Status.Text
                : $"{mod.Title}, {mod.Size:N0} байт: {string.Join(" | ", mod.Lines)}; " +
                  (window.Plan?.CanInstall == true ? "подходит" : string.Join("; ", window.Plan?.Problems ?? [])));
        if (mod == null)
            return;

        // the views of the kit are a mod of their own, and the installer has it in itself
        int listedBefore = window.Mods.Count;
        bool views = window.AddKitMod(KitMods.Views) && window.Mods.Count == listedBefore + 1 && window.Plan is { CanInstall: true };
        window.GetLogicalDescendants().OfType<Button>().Where(b => b.Content as string == "✕").Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(0.1);
        Check("виды из-за плеча и из глаз — мод самого установщика: встаёт рядом и убирается", views && window.Mods.Count == listedBefore && window.Mods.All(m => ModShelf.FeatureOf(m.Manifest) != KitMods.Views), $"{window.Mods.Count} в списке; {window.Status.Text}");

        // the copy: on the game's drive (hard links), inside the self-test folder
        var copy = Path.Combine(dir, "copy");
        if (ModInstaller.ReadCopy(copy) != null)
            ModInstaller.Remove(copy, keepSaves: false);
        window.Folder.Text = copy;
        await Wait(0.1);
        var gamePackage = new FileInfo(Path.Combine(game.Install.Directory, "Resource.rpk"));
        (long Size, DateTime Time) before = (gamePackage.Length, gamePackage.LastWriteTimeUtc);
        var install = window.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Установить");
        install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => window.Busy, 2);
        bool done = await Until(() => !window.Busy, 300);
        var info = ModInstaller.ReadCopy(copy);
        Check("«Установить» → копия игры с модом", done && info?.Mods.Count == 1 + KitMods.Usual.Count && window.Status.Foreground != null,
            $"{window.Status.Text}");
        if (info == null)
            return;

        var patch = mod.Manifest.Changes.First(c => c.Kind == ModChangeKind.Patch);
        string? sha = null;
        bool removedGone = true;
        using (var a = RpkArchive.Open(Path.Combine(copy, patch.Package)))
        {
            if (a.Find(patch.Entry) is { } e)
                sha = Hashes.Sha256(a.Read(e));
            foreach (var r in mod.Manifest.Changes.Where(c => c.Kind == ModChangeKind.Remove))
                removedGone &= a.Find(r.Entry) == null;
        }
        gamePackage.Refresh();
        Check("в копии — уровень мода (сумма как у автора), старый рельеф убран; файлы игры не изменились",
            sha == patch.ResultSha256 && removedGone && gamePackage.Length == before.Size && gamePackage.LastWriteTimeUtc == before.Time,
            $"{patch.Entry}: {sha?[..12]} ← ждём {patch.ResultSha256?[..12]}; убранное {(removedGone ? "нет в копии" : "осталось")}; " +
            $"Resource.rpk игры {gamePackage.Length:N0} байт, {gamePackage.LastWriteTimeUtc:u}");

        var shelf = ModShelf.Read(copy);
        Check("мод лежит в папке Mods копии, включён и стоит: его переключают в меню игры", shelf?.Mods.SingleOrDefault(m => m.Feature == null) is { On: true, In: true } one && KitMods.Usual.All(f => shelf.Mods.Any(m => m.Feature == f && m is { On: true, In: true })) && File.Exists(Path.Combine(copy, ModShelf.Folder, one.File)) && shelf.Print != 0,
            $"{shelf?.Mods.Count} в списке, отпечаток {shelf?.Print:x8}; программа сборки: {shelf?.Helper ?? "нет (установщик разработчика)"}");
        bool offered = File.Exists(Path.Combine(copy, Eck.Core.Playtest.TogetherFile.FileName));
        Check("в главном меню копии есть сетевая игра", offered, offered ? Eck.Core.Playtest.TogetherFile.FileName : "файла сети нет");

        bool listed = window.CopyList.Children.OfType<Border>().Any(b => string.Equals(b.Tag as string, copy, StringComparison.OrdinalIgnoreCase));
        Check("копия в списке «Копии игры с модами»", listed,
            string.Join(" | ", window.CopyList.Children.OfType<Border>().Select(b => b.Tag as string)));

        Shot("window.png", window);

        // the same window in English: what is left in Russian is only what the author of the mod has written, and that whole
        window.Speak(english: true);
        await Wait(0.3);
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(b => b.Text ?? "").Where(s => s.Length > 0).ToList();
        var left = texts.Where(s => Tongue.HasRussian(s) && s != "Русский" && !s.Contains(mod.Manifest.Name) && s != mod.Manifest.Description).Distinct().ToList();
        bool whole = texts.Any(s => s.Contains("“" + mod.Manifest.Name + "”")) && texts.Contains(mod.Manifest.Description) && texts.Any(s => s.Contains("“Multiplayer”")) &&
                     texts.Count(s => s.Contains("host a game or join a friend")) == 1 && !texts.Any(s => s.Contains("host a game or join a friend") && s.Contains('\n'));
        Check("English: окно по-английски, имя и слова автора мода остались его словами", texts.Count > 20 && left.Count == 0 && whole, $"надписей {texts.Count}, русских осталось {left.Count}: {string.Join(" | ", left.Take(6))}");
        Shot("window_english.png", window);
        window.Speak(english: false);
        await Wait(0.2);

        // the small window of a copy that is being built anew out of its game
        var building = new ApplyWindow(null) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(Eck.Editor.App.OffScreen.Far, Eck.Editor.App.OffScreen.Far) };
        Eck.Editor.App.OffScreen.Keep(building);
        building.Show();
        await Wait(0.4);
        Shot("building.png", building);
        building.Close();

        // the same without mods: the button is there, the copy is the game as it is
        foreach (var x in window.GetLogicalDescendants().OfType<Button>().Where(b => b.Content as string == "✕").ToList())
            x.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(0.2);
        window.Folder.Text = copy;
        await Wait(0.1);
        bool may = install.IsEnabled && window.Mods.Count == 0;
        install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => window.Busy, 2);
        await Until(() => !window.Busy, 300);
        string? Of(string folder)
        {
            using var a = RpkArchive.Open(Path.Combine(folder, patch.Package));
            return a.Find(patch.Entry) is { } e ? Hashes.Sha256(a.Read(e)) : null;
        }
        string? own = Of(copy), games = Of(game.Install.Directory);
        shelf = ModShelf.Read(copy);
        Check("«Установить» без модов → игра как есть, прежние моды остались на полке выключенными", may && own != null && own == games && shelf is { Print: 0, Mods.Count: 3 } && shelf.Mods.All(m => m is { On: false, In: false }),
            $"{window.Status.Text} {string.Join(" | ", shelf?.Mods.Select(m => $"{m.Title} {(m.On ? "включён" : "выключен")}") ?? [])}");

        // a game marked «read-only», a file somebody holds: told in words, the log at hand, and what has stopped halfway is not offered to play (0.9.81)
        var held = Directory.EnumerateFiles(copy, "*.dll").Order(StringComparer.OrdinalIgnoreCase).Last();
        string? told;
        (bool Shown, bool Play, string? Row) broken;
        using (File.Open(held, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => window.Busy, 2);
            await Until(() => !window.Busy, 60);
            told = window.Status.Text;
            var row = window.CopyList.Children.OfType<Border>().First(b => string.Equals(b.Tag as string, copy, StringComparison.OrdinalIgnoreCase));
            var labels = row.GetLogicalDescendants().OfType<TextBlock>().Select(b => b.Text ?? "").ToList();
            broken = (window.GetLogicalDescendants().OfType<Button>().Any(b => b.Content as string == "Показать журнал" && b.IsVisible),
                      window.GetLogicalDescendants().OfType<Button>().Any(b => b.Content as string == "Играть" && b.IsVisible), labels.FirstOrDefault(s => s.Contains("не доделана")));
            Shot("window_stopped.png", window);
        }
        Check("файл копии занят → сказано какой и что делать, журнал под рукой; недоделанная копия так и названа, «Играть» у неё нет",
            told != null && told.Contains(Path.GetFileName(held)) && !told.Contains("denied") && broken is { Shown: true, Play: false, Row: not null } && ModInstaller.ReadCopy(copy) is { Unfinished: true },
            $"{told}; {broken}");
        foreach (var f in Directory.EnumerateFiles(copy).Where(f => Eck.Core.IO.SafeFiles.GetLinkCount(f) == 1))
            File.SetAttributes(f, FileAttributes.ReadOnly);
        install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => window.Busy, 2);
        await Until(() => !window.Busy, 300);
        Check("ещё раз «Установить» — копия снова цела, хотя её файлы помечены «Только чтение»", ModInstaller.ReadCopy(copy) is { Unfinished: false } && Of(copy) == games && window.Status.Text?.StartsWith("Готово") == true, window.Status.Text ?? "");

        window.RemoveCopy(copy, keepSaves: false);
        await Wait(0.2);
        bool gone = !Directory.Exists(copy) && !window.CopyList.Children.OfType<Border>().Any(b => string.Equals(b.Tag as string, copy, StringComparison.OrdinalIgnoreCase));
        Check("«Удалить» убирает копию; игра на месте", gone && File.Exists(gamePackage.FullName), window.Status.Text ?? "");
    }

    private void Shot(string name, Window what)
    {
        try
        {
            var size = new PixelSize(Math.Max(1, (int)what.Bounds.Width), Math.Max(1, (int)what.Bounds.Height));
            using var bmp = new RenderTargetBitmap(size, new Vector(96, 96));
            bmp.Render(what);
            using (var fs = File.Create(Path.Combine(dir, name)))
            {
#pragma warning disable CS0618 // the newer overload wants encoder options; a PNG with defaults is all that is needed
                bmp.Save(fs);
#pragma warning restore CS0618
            }
            Check("снимок окна " + name, true, $"{size.Width}×{size.Height}");
        }
        catch (Exception ex)
        {
            Check("снимок окна " + name, false, ex.Message);
        }
    }

    private static async Task Wait(double seconds)
    {
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }

    private static async Task<bool> Until(Func<bool> done, double seconds)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            if (done())
                return true;
            await Task.Delay(50);
        }
        return done();
    }
}
