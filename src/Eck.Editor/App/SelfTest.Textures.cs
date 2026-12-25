using Eck.Core.Assets;
using Eck.Core.Export;
using Eck.Core.Projects;
using Eck.Editor.View;

namespace Eck.Editor.App;

/// <summary>Own pictures in place of game textures (0.9.21): the resource preview, the project, the main 3D view.</summary>
public sealed partial class SelfTest
{
    private async Task TextureChecks()
    {
        var preview = _window.Preview;
        var game = _window.Game;
        if (game == null)
            return;
        var project = EckProject.Create(Path.Combine(_dir, $"texture_project_{DateTime.Now:HHmmss}"), "Самопроверка текстур", game.Install);
        _window.UseProject(project);
        // a bold picture of another size than the texture: red and yellow squares
        var rgba = new byte[200 * 120 * 4];
        for (int y = 0; y < 120; y++)
            for (int x = 0; x < 200; x++)
            {
                int i = (y * 200 + x) * 4;
                bool square = (x / 25 + y / 20) % 2 == 0;
                rgba[i] = 255;
                rgba[i + 1] = (byte)(square ? 30 : 220);
                rgba[i + 2] = (byte)(square ? 20 : 0);
                rgba[i + 3] = 255;
            }
        var png = Path.Combine(_dir, "own_floor.png");
        File.WriteAllBytes(png, TextureExport.EncodePng(rgba, 200, 120));

        // the start room's floor material takes this texture (floor set GEFS_UWA01 → uw01_fl00 → ua1fa01d)
        var floor = _window.World.Items.Select(i => i.FloorOverride?.Albedo).FirstOrDefault(t => t?.Key.Equals("Textures.rpk/ua1fa01d", StringComparison.OrdinalIgnoreCase) == true);
        var gameLevel = floor?.Levels[0].Data;

        var asset = await Preview("Textures.rpk", "Текстуры", "ua1fa01d");
        bool offered = preview.ReplaceTextureButton.IsVisible && preview.ReplaceTextureButton.IsEnabled && !preview.RestoreTextureButton.IsVisible;
        var error = preview.ReplaceTexture(png);
        await Until(() => preview.Ready && preview.OwnPicture != null, 30);
        var pic = preview.ShownPicture;
        double r = 0, b = 0;
        if (pic != null)
        {
            for (int i = 0; i < pic.Rgba.Length; i += 4)
            {
                r += pic.Rgba[i];
                b += pic.Rgba[i + 2];
            }
            r /= pic.Rgba.Length / 4;
            b /= pic.Rgba.Length / 4;
            SavePng(Path.Combine(_dir, "texture_own.png"), pic.Width, pic.Height, pic.Rgba);
        }
        var edits = TextureEdits.Load(project);
        Check("«Заменить своей картинкой…»: картинка 200 × 120 в проекте, просмотр показывает её такой, какой её получит игра (1024 × 1024, DXT1)",
            asset != null && offered && error == null && edits.Textures.Count == 1 && File.Exists(project.ScenePath(edits.Textures[0].Image)) &&
            preview.OwnPicture?.Contains("200 × 120 → 1024 × 1024, DXT1") == true && r > 240 && b < 40 && preview.RestoreTextureButton.IsVisible &&
            _window.OwnTextureCount == 1,
            $"{asset?.Path}: кнопка {(offered ? "есть" : "нет")}, ошибка {error ?? "нет"}; {preview.OwnPicture}; " +
            $"цвет картинки: красный {r:F0}, синий {b:F0}; своих текстур у окна {_window.OwnTextureCount}; " + string.Join(" | ", preview.InfoLines.Take(3)));

        // the main 3D view: the loaded floor texture got the new pixels in place, the GPU copy is uploaded again
        await Until(() => floor != null && !ReferenceEquals(floor.Levels[0].Data, gameLevel), 30);
        _window.View.ToCharacterCamera(animate: false);
        await Frames(4);
        var shot = await Shot("texture_view.png");
        double red = 0;
        if (shot is { } s)
        {
            // the floor round the character's feet: lit by the work of the torches, red/yellow now
            int n = 0;
            for (int y = s.Item2 / 2; y < s.Item2 * 3 / 4; y += 2)
                for (int x = s.Item1 / 3; x < s.Item1 * 2 / 3; x += 2)
                {
                    int i = (y * s.Item1 + x) * 4;
                    red += s.Item3[i] - s.Item3[i + 2];
                    n++;
                }
            red /= Math.Max(1, n);
        }
        Check("3D-вид: пол стартовой комнаты — своя картинка, без пересборки сцены",
            floor != null && gameLevel != null && !ReferenceEquals(floor.Levels[0].Data, gameLevel) && red > 8,
            floor == null ? "текстуры пола ua1fa01d в комнате нет" :
            $"текстура {floor.Key}: данные уровня 0 {(ReferenceEquals(floor.Levels[0].Data, gameLevel) ? "прежние" : "новые")}; " +
            $"кадр texture_view.png: красный минус синий у ног {red:F1}");

        // put back: the game's pixels return to the view
        bool restored = preview.RestoreTexture();
        await Until(() => preview.Ready && preview.OwnPicture == null, 30);
        await Until(() => floor != null && gameLevel != null && floor.Levels[0].Data.AsSpan().SequenceEqual(gameLevel), 30);
        Check("«Вернуть как в игре»: картинка ушла в backups, в 3D-виде снова пол игры",
            restored && TextureEdits.Load(project).Textures.Count == 0 && _window.OwnTextureCount == 0 &&
            Directory.GetFiles(project.BackupDirectory, "ua1fa01d.*").Length == 1 &&
            floor != null && gameLevel != null && floor.Levels[0].Data.AsSpan().SequenceEqual(gameLevel),
            $"возвращена {restored}; правок {TextureEdits.Load(project).Textures.Count}; в backups {Directory.GetFiles(project.BackupDirectory, "ua1fa01d.*").Length}; " +
            $"пол как в игре: {(floor != null && gameLevel != null && floor.Levels[0].Data.AsSpan().SequenceEqual(gameLevel))}");
        _window.UseProject(null);
    }
}
