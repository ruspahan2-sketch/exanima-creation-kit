namespace Eck.Editor.App;

/// <summary>
/// «Игра → Проверить ресурсы игры» (0.9.26, ТЗ §12.1): every package of the game is read through in the background,
/// the editor answers meanwhile; the result — in «Ошибки» below: nothing damaged in the game as Steam installed it.
/// </summary>
public sealed partial class SelfTest
{
    private async Task ResourceCheckChecks()
    {
        if (_window.ProblemsView is not { } problems)
        {
            Check("проверка ресурсов игры", false, "нет вкладки «Ошибки»");
            return;
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var task = _window.CheckGameResources();
        // the window keeps drawing while the packages are read
        await Frames(2);
        bool answered = !task.IsCompleted || watch.Elapsed.TotalSeconds < 2;
        bool sameTask = ReferenceEquals(task, _window.CheckGameResources()) || task.IsCompleted;
        var r = await Task.WhenAny(task, Task.Delay(TimeSpan.FromMinutes(3))) == task ? task.Result : null;
        await Frames(2);
        await WindowShot("window_resources.png");
        bool plain = !problems.ResourceSummary.Contains('\u00A0') && !problems.ResourceSummary.Contains('\u202F') &&
                     problems.ResourceSummary.Contains($"записей {r?.Entries / 1000} ");
        Check("«Игра → Проверить ресурсы игры»: все пакеты прочитаны в фоне, повреждённых нет; итог — во вкладке «Ошибки»",
            r != null && r.Failures == 0 && r.Packages == _window.Game!.PackageNames.Count && r.Sounds > 0 && r.Models > 0 && r.Textures > 0 &&
            problems.ResourceSummary.Contains("повреждённых нет") && problems.ResourceLines.Count == 0 && answered && sameTask && plain,
            $"«{problems.ResourceSummary}»; за {watch.Elapsed.TotalSeconds:0.0} с; окно отвечало: {answered}; повторный вызов ждёт ту же проверку: {sameTask}; " +
            $"разряды через обычный пробел (в шрифте игры нет неразрывного): {plain}");
    }
}
