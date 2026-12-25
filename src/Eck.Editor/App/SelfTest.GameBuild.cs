using Eck.Core.Game;
using Eck.Core.Mods;

namespace Eck.Editor.App;

/// <summary>
/// «Сборка игры» (0.9.78, the user's points 84, 85): the window tells what the project holds and where it cannot stand; one button makes a game of its own with the project's mod, another mod and the kit's views; the same button
/// again builds it anew and leaves the saves alone. The copy lies in the folder of the self-test and goes when it has been looked at.
/// </summary>
public sealed partial class SelfTest
{
    private async Task GameBuildChecks()
    {
        if (_window.Project is not { } project || _window.Game is not { } game || _window.ShowGameBuild() is not { } w)
        {
            Check("окно «Сборка игры»", false, "нет проекта, игры или окна");
            return;
        }
        await Frames(3);
        var dir = Path.Combine(_dir, "built_game");
        string? proposed = w.FolderBox.Text;
        try
        {
            Check("«Сборка игры»: окно говорит, что войдёт, и предлагает папку рядом с игрой", w.ContentLines.Any(l => l.Contains("Правки уровня exanima01 не войдут")) && w.ContentLines.Any(l => l.Contains("вместо первого уровня")) &&
                proposed!.StartsWith(_dir, StringComparison.OrdinalIgnoreCase) && proposed.EndsWith(project.Name) && ModInstaller.DefaultFolder(game.Install, "Игра") is var usual && usual.Contains("Exanima Mods") && !usual.StartsWith(game.Install.Directory, StringComparison.OrdinalIgnoreCase), $"{proposed}; {string.Join(" | ", w.ContentLines.Take(8))}");
            // the game itself is no place for it
            w.FolderBox.Text = Path.Combine(game.Install.Directory, "Мод");
            await Frames(1);
            bool refused = !w.CanBuild && w.WhereText.Contains("папка самой игры");
            string said = w.WhereText;
            w.FolderBox.Text = proposed;
            await Frames(1);
            w.NameBox.Text = "Проверка";
            await Frames(1);
            bool follows = w.FolderBox.Text!.EndsWith("Проверка");
            w.FolderBox.Text = dir;
            w.StartBox.IsChecked = false;
            w.NameBox.Text = "Самопроверка";
            await Frames(1);
            bool stays = w.FolderBox.Text == dir, edits = w.ContentLines.Any(l => l.Contains("Уровень exanima01 — "));
            Check("в папку игры сборка не ставится, в новую — можно; папка идёт за названием, пока её не вписали", refused && w.CanBuild && follows && stays && edits, $"{said}; {w.WhereText}; идёт: {follows}, остаётся: {stays}; без начального уровня: {string.Join(" | ", w.ContentLines.Take(3))}");
            // (never outside of the folder of the self-test)
            if (!stays || !_dir.Equals(Path.GetDirectoryName(w.FolderBox.Text), StringComparison.OrdinalIgnoreCase))
                return;

            var other = Path.Combine(_dir, "mod", "Основа 1.2" + ModManifest.Extension);
            if (!File.Exists(other))
                await Task.Run(() => ModBuilder.Build(game, "eck-selftest-base", new ModInfo("Основа", "ECK", "1.2"), ModBuilder.Collect(game, project), other));
            var own = w.AddMod(other);
            await w.Build();
            var first = w.Last;
            var mods = ModShelf.Read(dir)?.Mods ?? [];
            var marker = ModInstaller.ReadCopy(dir);
            // (the other mod of the self-test changes the same level by the same change: no quarrel)
            Check("«Собрать и установить»: своя игра с модом проекта, с чужим модом и с модами комплекта — сетевой игрой, сохранением, видами",
                first is { Anew: false } && own == null && File.Exists(Path.Combine(dir, GameInstall.ExeName)) && mods.Any(m => m.Id == project.Id && m is { On: true, In: true, Way: ShelfWay.Rebuild }) &&
                mods.Any(m => m.Id == "eck-selftest-base") && KitMods.All.All(f => mods.Any(m => m.Feature == f && m is { On: true, Way: ShelfWay.Module })) && marker?.Mods.Count == 2 + KitMods.All.Count && File.Exists(first.Mod?.File) && project.GameBuild?.Folder == dir,
                first == null ? w.StateText : $"{w.StateText.Split('\n')[0]}; модов {mods.Count}: {string.Join(", ", mods.Select(m => m.Shown))}");
            if (first == null)
                return;
            // what the player has done in it stays
            var save = Path.Combine(dir, "Userdata", "Exanima001.rsg");
            File.WriteAllText(save, "сохранение");
            bool knows = w.WhereText.Contains("уже есть сборка");
            await w.Build();
            Check("второй раз та же папка обновляется, сохранения на месте", knows && w.Last is { Anew: true } && File.ReadAllText(save) == "сохранение" && !Directory.EnumerateDirectories(dir, ".eck*").Any(),
                $"{w.StateText.Split('\n')[0]}; окно знало: {knows}");
            var line = _window.BuildView?.Lines.FirstOrDefault() ?? "";
            Check("сборка видна во вкладке «Сборка»", line.Contains("игра «Самопроверка»") && line.Contains("| готово |"), line.Length > 300 ? line[..300] : line);
            await Frames(2);
            PlainShot(w, "game_build.png");
            // for the guide: as it is before the first build (nothing is built there)
            w.NameBox.Text = "Мой мод";
            w.FolderBox.Text = ModInstaller.DefaultFolder(game.Install, "Мой мод");
            await Frames(2);
            PlainShot(w, "game_build_new.png");
        }
        finally
        {
            w.Close();
            project.GameBuild = null;
            project.Save();
            if (ModInstaller.ReadCopy(dir) != null)
                Note("собранная игра убрана", ModInstaller.Remove(dir, keepSaves: false));
            await Frames(1);
        }
    }
}
