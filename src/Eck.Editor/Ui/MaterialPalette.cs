using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Models;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// The choice of a surface's material (0.9.48): the game's own as pictures in groups — stone, wood, metal, the rest — and the
/// user's own picture or plain colour.
/// </summary>
public sealed class MaterialPalette : ScrollViewer
{
    private const double Tile = 74, Picture = 66;
    private readonly Action<string> _chosen;
    private readonly Action<bool?> _own;

    /// <param name="chosen">A material of the game was picked.</param>
    /// <param name="own">null — an own picture is to be asked for; true — the model file's picture back; false — plain colour.</param>
    public MaterialPalette(GameData game, Thumbnails thumbs, OwnMaterial now, Action<string> chosen, Action<bool?> own)
    {
        _chosen = chosen;
        _own = own;
        MaxHeight = 560;
        Width = Tile * 5 + 34;
        var all = new StackPanel { Spacing = 4, Margin = new Thickness(4) };
        var buttons = new WrapPanel();
        buttons.Children.Add(Ui.Button("Своя картинка…", () => _own(null), "PNG, JPG, BMP, TGA: скопируется в проект"));
        if (now is { Game: not null, Picture: not null })
            buttons.Children.Add(Ui.Button("Картинка из файла", () => _own(true), Path.GetFileName(now.Picture)));
        buttons.Children.Add(Ui.Button("Просто цвет", () => _own(false), "Без картинки, цвет — в свойствах"));
        all.Children.Add(buttons);
        foreach (var group in GameMaterials.All.GroupBy(m => m.Group))
        {
            all.Children.Add(Ui.Text(group.Key, 12, Ui.Dim));
            var tiles = new WrapPanel();
            foreach (var m in group)
            {
                var image = new Image { Width = Picture, Height = Picture, Stretch = Stretch.UniformToFill };
                bool current = m.Name.Equals(now.Game, StringComparison.OrdinalIgnoreCase);
                var tile = new Button
                {
                    Width = Tile, Height = Tile, Padding = new Thickness(2), Margin = new Thickness(0), Tag = "material:" + m.Name, HorizontalContentAlignment = HorizontalAlignment.Center,
                    Content = new Border { Child = image, BorderThickness = new Thickness(2), BorderBrush = current ? Ui.Accent : Brushes.Transparent, Background = Ui.BarBack },
                };
                ToolTip.SetTip(tile, $"{m.Title} — {m.Name}, рисунок {m.Size:0} см");
                tile.Click += (_, _) => _chosen(m.Name);
                tiles.Children.Add(tile);
                // asked for when the palette opens, not for every properties panel
                tile.AttachedToVisualTree += (_, _) =>
                {
                    if (image.Source == null)
                        Show(game, thumbs, m.Name, image);
                };
            }
            all.Children.Add(tiles);
        }
        Content = all;
    }

    /// <summary>As a click on the tile of that material (the self-test).</summary>
    public void Pick(string material) => _chosen(material);
    /// <summary>As a click on one of the upper buttons.</summary>
    public void PickOwn(bool? what) => _own(what);

    private static readonly ConditionalWeakTable<GameData, Dictionary<string, AssetInfo?>> Pictures = new();

    /// <summary>The colour picture of a game material in <paramref name="image"/>, as soon as it is read.</summary>
    public static void Show(GameData game, Thumbnails thumbs, string material, Image image)
    {
        var known = Pictures.GetOrCreateValue(game);
        if (known.TryGetValue(material, out var ready))
        {
            Ask(ready);
            return;
        }
        Task.Run(() => GameMaterials.Find(game, material)?.DiffuseTexture is { } file && game.FindTextureFile(file) is { } found
            ? new AssetInfo(found.Path, AssetKind.Texture, 0) : null).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            known[material] = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
            Ask(known[material]);
        }));

        void Ask(AssetInfo? asset)
        {
            if (asset != null)
                thumbs.Request(asset, (_, bitmap) => image.Source = bitmap);
        }
    }
}
