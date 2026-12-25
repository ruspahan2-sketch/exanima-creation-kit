using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Eck.Core.Abilities;
using Eck.Core.Assets;
using Eck.Core.Projects;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>The icons of powers, small: the game's own (cut out of its sheets once) and those of the project's abilities.</summary>
public static class PowerPictures
{
    private const int Size = 64;
    private static readonly ConditionalWeakTable<GameData, Task<List<(uint Key, string Title, Bitmap Picture)>>> OfGame = new();

    public static Task<List<(uint Key, string Title, Bitmap Picture)>> Game(GameData game) => OfGame.GetValue(game, g => Task.Run(() =>
        AbilityEdits.GameIcons(g, Size).Select(i => (i.Key, i.Title, new Picture(Size, Size, i.Rgba).ToBitmap())).ToList()));

    /// <summary>What a line of a list asks its picture by (<see cref="PickRow.Picture"/>): a power of the game.</summary>
    public static Func<Action<Bitmap?>, Action> Of(GameData game, uint key) => Asked(async () =>
        (await Game(game)).FirstOrDefault(i => AbilityEdits.Same(i.Key, key)).Picture);

    /// <summary>The same for an ability of the project.</summary>
    public static Func<Action<Bitmap?>, Action> Of(GameData game, EckProject? project, OwnAbility ability)
    {
        var copy = ability.Clone();
        return Asked(() => Task.Run<Bitmap?>(() => new Picture(Size, Size, Eck.Core.Formats.Rfi.ImageOps.Resize(AbilityEdits.Icon(game, project, copy), 512, 512, Size, Size)).ToBitmap()));
    }

    private static Func<Action<Bitmap?>, Action> Asked(Func<Task<Bitmap?>> make) => show =>
    {
        bool wanted = true;
        async void Ask()
        {
            Bitmap? picture = null;
            try
            {
                picture = await make();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or ArgumentException)
            {
                Eck.Core.Diagnostics.Log.Warn("abilities", "Значок не прочитан: " + ex.Message);
            }
            if (wanted)
                show(picture);
        }
        Dispatcher.UIThread.Post(Ask);
        return () => wanted = false;
    };
}
