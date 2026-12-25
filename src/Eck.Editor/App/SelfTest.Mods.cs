using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Controls;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Mods;

namespace Eck.Editor.App;

/// <summary>
/// «Файл → Собрать мод для игроков…» (0.9.1): the dialog lists the project's saved changes (the edited exanima01 and
/// the item numbers of the earlier steps), the button makes a small mod file that reads back, holds a patch and the
/// item numbers, and fits this game (the installer's check); the mod file holds no level, only the difference. A second
/// build requires another mod (0.9.10): added by its file, written into the mod (format 2) and the project, refused alone.
/// </summary>
public sealed partial class SelfTest
{
    private async Task ModChecks()
    {
        if (_window.Project is not { } project || _window.Game is not { } game)
        {
            Check("сборка мода", false, "нет проекта или игры");
            return;
        }
        var w = _window.ShowBuildMod();
        await Frames(2);
        var parts = _window.ModDialog;
        if (w == null || parts == null)
        {
            Check("окно «Собрать мод для игроков»", false, "окно не открылось");
            return;
        }
        var file = Path.Combine(_dir, "mod", "Самопроверка 1.0" + ModManifest.Extension);
        parts.Name.Text = "Самопроверка";
        parts.Author.Text = "ECK";
        parts.File.Text = file;
        await Frames(1);
        var lines = w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        bool listsLevel = lines.Any(l => l.Contains("Уровень exanima01")), listsItems = lines.Any(l => l.Contains("Предметы:"));
        Check("окно мода: в списке правленый exanima01 и предметы проекта", listsLevel && listsItems,
            string.Join(" | ", lines.Where(l => l.StartsWith('•'))));
        parts.Build.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        bool built = await Until(() => _window.LastMod != null || parts.State.Foreground == Ui.Ui.Bad, 60);
        var result = _window.LastMod;
        Check("«Собрать мод» → файл мода", built && result != null && File.Exists(file),
            result != null ? $"{result.File}, {result.Bytes:N0} байт" : parts.State.Text ?? "");
        if (result == null)
        {
            w.Close();
            return;
        }
        // ТЗ §13.3 and §4.1 (0.9.25): the build checked the project first; «Ошибки» and «Сборка» of the bottom window show it
        var builds = _window.BuildView?.Lines ?? [];
        var checkSummary = _window.ProblemsView?.CheckSummary ?? "";
        Check("сборка мода сначала проверяет проект; «Сборка» и «Ошибки» внизу показывают итог",
            builds.Count > 0 && builds[0].Contains("мод «Самопроверка»") && builds[0].Contains("| готово |") && (builds[0].Contains("проверка проекта: Ошибок: 0") || builds[0].Contains("проверка проекта: Проект в порядке")) &&
            checkSummary.Contains("перед сборкой мода") && (checkSummary.Contains("Ошибок: 0") || checkSummary.Contains("Проект в порядке")) && _window.BuildView?.Running == false,
            $"сборка: {builds.FirstOrDefault()}; ошибки: {checkSummary}");
        var mod = ModPackage.Open(file);
        var kinds = mod.Manifest.Changes.Select(c => c.Kind).ToList();
        var level = game.FindEntry(StoryStart.Level);
        Check("мод — только разница: правка уровня и числа предметов, без файлов игры",
            kinds.Contains(ModChangeKind.Patch) && kinds.Contains(ModChangeKind.Items) && level != null && mod.Size < level.Size / 20,
            $"{string.Join(", ", mod.Lines)}; мод {mod.Size:N0} байт, уровень exanima01 {level?.Size:N0}");
        var plan = ModInstaller.Plan(game, [mod]);
        Check("мод подходит к этой игре (проверка установщика)", plan.CanInstall && plan.Overrides.Count == 1,
            plan.CanInstall ? string.Join(" | ", plan.Lines) : string.Join(" | ", plan.Problems));

        // a mod that requires another one (0.9.10): added by the other mod's file, written into the mod and the project
        var baseFile = Path.Combine(_dir, "mod", "Основа 1.2" + ModManifest.Extension);
        await Task.Run(() => ModBuilder.Build(game, "eck-selftest-base", new ModInfo("Основа", "ECK", "1.2"), ModBuilder.Collect(game, project), baseFile));
        var added = parts.AddRequirement(baseFile);
        var itself = parts.AddRequirement(file);
        var file2 = Path.Combine(_dir, "mod", "Самопроверка 1.1" + ModManifest.Extension);
        parts.Version.Text = "1.1";
        await Frames(1); // the version's change puts the default file name in (after the event), the test's file goes after it
        parts.File.Text = file2;
        await Frames(1);
        bool listed = w.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "• «Основа» 1.2 или новее");
        parts.Build.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => _window.LastMod?.File == Path.GetFullPath(file2) || parts.State.Foreground == Ui.Ui.Bad, 60);
        var dependent = File.Exists(file2) ? ModPackage.Open(file2) : null;
        var alone = dependent != null ? ModInstaller.Plan(game, [dependent]) : null;
        Check("мод, которому нужен другой мод: требование в моде и в проекте, без того мода установщик не ставит",
            added == null && itself != null && listed && dependent?.Manifest is { Format: >= ModManifest.RequiresFormat, Requires: [{ Name: "Основа", MinVersion: "1.2" }] } &&
            project.ModRequires is [{ Id: "eck-selftest-base" }] && alone is { CanInstall: false } && alone.Problems[0].Contains("требует мод «Основа» 1.2 или новее"),
            $"добавлен: {added ?? "да"}; сам себя: {itself ?? "принят"}; в окне {(listed ? "виден" : "не виден")}; " +
            $"мод: {(dependent == null ? parts.State.Text : $"формат {dependent.Manifest.Format}, требует {string.Join(", ", dependent.Manifest.Requires?.Select(r => r.Title) ?? [])}")}; " +
            $"установщик: {(alone == null ? "-" : string.Join(" | ", alone.Problems))}");
        PlainShot(w, "mod_dialog.png");

        // an error in the project (items.json does not read): the mod is not built, the error is in «Ошибки»
        var itemsFile = ItemEdits.PathIn(project);
        var keep = File.Exists(itemsFile) ? File.ReadAllBytes(itemsFile) : null;
        var file3 = Path.Combine(_dir, "mod", "Самопроверка 1.2" + ModManifest.Extension);
        try
        {
            File.WriteAllText(itemsFile, "{ не json");
            parts.Version.Text = "1.2";
            await Frames(1);
            parts.File.Text = file3;
            await Frames(1);
            parts.Build.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => parts.Build.IsEnabled && (parts.State.Text ?? "").StartsWith("Мод не собран"), 60);
            var refused = _window.BuildView?.Lines.FirstOrDefault() ?? "";
            var errors = _window.ProblemsView?.CheckLines ?? [];
            Check("ошибка в проекте — мод не собирается, ошибка во вкладке «Ошибки», «Сборка» — «не собрано»",
                !File.Exists(file3) && (parts.State.Text ?? "").StartsWith("Мод не собран: проверка проекта нашла ") && refused.Contains("| ошибка | проверка проекта нашла ошибки") &&
                errors.Any(l => l.StartsWith("Ошибка | Предметы | правки предметов не читаются")),
                $"окно: {parts.State.Text}; сборка: {refused}; ошибки: {string.Join("; ", errors.Take(3))}");
            await Frames(2);
            await WindowShot("window_problems.png");
        }
        finally
        {
            if (keep != null)
                File.WriteAllBytes(itemsFile, keep);
            else
                File.Delete(itemsFile);
        }
        project.ModRequires = null;
        project.Save();
        w.Close();
        await Frames(1);
        await GameBuildChecks();
        _window.ShowBuilds();
        await Frames(2);
        await WindowShot("window_builds.png");
    }
}
