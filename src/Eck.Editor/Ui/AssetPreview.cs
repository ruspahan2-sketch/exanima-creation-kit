using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Export;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.IO;
using Eck.Core.Levels;
using Eck.Core.Plugins;
using Eck.Core.Projects;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// The right panel while the resource browser is open: the chosen resource itself — a model in a small 3D view of
/// its own (left button turns it, the wheel zooms), a texture as a picture, a sound to listen to, a material's
/// layers, a level's contents — with what is known about it, "Извлечь…" (into a folder of the user's choice, as
/// PNG / GLB / WAV) and "Копировать путь".
/// </summary>
public sealed class AssetPreview : DockPanel
{
    private const double VisualHeight = 300;

    private readonly KitSettings _settings;
    private readonly Action _saveSettings;
    private readonly ModelLibrary _library = new();
    private readonly RenderWorld _world = new();
    private readonly SceneViewport _view;
    private readonly Turntable _turntable;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly Panel _visual;
    private readonly Control _viewHost, _imageHost, _soundHost;
    private readonly TextBlock _placeholder = Ui.Text("Выберите ресурс в списке слева.", 13, Ui.Dim);
    private readonly TextBlock _name = Ui.Text("", 15, Brushes.White, FontWeight.SemiBold);
    private readonly TextBlock _path = Ui.Text("", 12, Ui.Dim);
    private readonly TextBlock _status = Ui.Text("", 12, Ui.Dim);
    private readonly StackPanel _info = new() { Spacing = 4 };
    /// <summary>«В Blender»: the name and what the preview shows.</summary>
    public event Action<string, IReadOnlyList<RenderItem>>? ToBlenderRequested;

    private readonly Button _extract, _toBlender, _copy, _reveal, _openLevel, _addToLevel, _replaceTexture, _restoreTexture, _replaceSound, _restoreSound;
    private readonly ToggleButton _alpha;
    private readonly TextBlock _soundText = Ui.Text("", 13);
    private GameData? _game;
    private LevelObjects.Globals? _globals;
    private AssetInfo? _asset;
    private byte[]? _sound;
    private string? _lastExtracted;
    private (Vector3 Min, Vector3 Max)? _bounds;
    private int _token;

    public AssetPreview(KitSettings settings, Action saveSettings)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        Background = Ui.PanelBack;
        _library.Post = a => Dispatcher.UIThread.Post(a);
        _view = new SceneViewport
        {
            World = _world,
            LeftButtonTurns = true,
            ForgetUnusedModels = true,
            MinFrameRadius = 2f,
        };
        _turntable = new Turntable(_view);
        _view.SceneBounds = () => _bounds;
        _view.SelectionBounds = () => _bounds;
        _view.Ready += device => _library.Caps = device.Caps;

        var hint = new Border
        {
            Background = Ui.Overlay,
            Padding = new Thickness(6, 2),
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
            Child = Ui.Text("Крутится сама; ЛКМ — повернуть, колесо — ближе, Home — вся", 11, Brushes.Gainsboro),
        };
        ((TextBlock)hint.Child).TextWrapping = TextWrapping.Wrap;
        var viewPanel = new Panel { Background = Brushes.Black };
        viewPanel.Children.Add(_view);
        viewPanel.Children.Add(hint);
        _viewHost = viewPanel;

        _alpha = new ToggleButton { Content = "Альфа-канал", FontSize = 12, MinHeight = GameLook.On ? GameLook.ButtonHeight : 0, Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        ToolTip.SetTip(_alpha, "Показать прозрачность (альфа-канал) текстуры серым");
        _alpha.IsCheckedChanged += (_, _) =>
        {
            if (_asset is { Kind: AssetKind.Texture } a)
                ShowTexture(a, _token);
        };
        var imagePanel = new Panel { Background = new SolidColorBrush(Color.FromRgb(0x14, 0x13, 0x12)) };
        imagePanel.Children.Add(_image);
        imagePanel.Children.Add(_alpha);
        _imageHost = imagePanel;

        var play = Ui.Button("▶  Слушать", PlaySound, "Проиграть звук (Windows)");
        var stop = Ui.Button("■  Стоп", WavePlayer.Stop);
        _soundText.TextWrapping = TextWrapping.Wrap;
        _soundHost = new Border
        {
            Padding = new Thickness(12),
            Child = Ui.Column(10, Ui.Text("♪", 48, Ui.Accent), Ui.Row(play, stop), _soundText),
        };

        _placeholder.TextWrapping = TextWrapping.Wrap;
        _placeholder.Margin = new Thickness(10);
        _visual = new Panel { Height = VisualHeight, Margin = new Thickness(0, 4) };
        _visual.Children.Add(_viewHost);
        _visual.Children.Add(_imageHost);
        _visual.Children.Add(_soundHost);
        _visual.Children.Add(_placeholder);
        ShowVisual(_placeholder);

        _name.TextWrapping = TextWrapping.Wrap;
        _path.TextWrapping = TextWrapping.Wrap;
        _status.TextWrapping = TextWrapping.Wrap;
        _extract = Ui.Button("Извлечь…", () => _ = ExtractAsync(), "Сохранить копию в выбранную папку: модель — GLB с текстурами, тело расы — ещё со скелетом и движениями, текстура — PNG, звук — WAV, остальное как есть");
        _copy = Ui.Button("Копировать путь", () => _ = CopyPathAsync(), "Путь ресурса внутри игры, например Objects.rpk/torcha02");
        _toBlender = Ui.Button("В Blender", () => { if (_asset is { } a && _world.Items.Count > 0) ToBlenderRequested?.Invoke(a.Name, _world.Items.ToList()); },
            "Модель с материалами — в файл GLB (папка exports проекта) и сразу в Blender");
        _reveal = Ui.Button("Показать в проводнике", RevealExtracted);
        _reveal.IsVisible = false;
        _openLevel = Ui.Button("Открыть в 3D-виде", () => { if (_asset is { IsLevel: true } a) OpenLevelRequested?.Invoke(a.Path); },
            "Показать уровень в главном 3D-виде: стены, обстановка, двери, сундуки, предметы, существа, свет, рамки триггеров (только просмотр)");
        _openLevel.IsVisible = false;
        _addToLevel = Ui.Button("＋ Добавить в уровень", () => { if (_asset is { } a) AddToLevelRequested?.Invoke(a.Path); },
            "Поставить эту модель в открытый уровень — в середину 3D-вида; потом её можно двигать (G) и поворачивать (R)");
        _addToLevel.FontWeight = FontWeight.SemiBold;
        _addToLevel.IsVisible = false;
        _replaceTexture = Ui.Button("Заменить своей картинкой…", () => _ = ReplaceTextureAsync(),
            "Своя картинка (PNG, JPG, BMP, TGA) вместо этой текстуры: в проекте, для F5 и мода. Игра возьмёт её везде, где берёт эту " +
            "текстуру. Картинка приводится к размеру и формату текстуры игры; файлы игры не меняются.");
        _replaceTexture.IsVisible = false;
        _restoreTexture = Ui.Button("Вернуть как в игре", () => RestoreTexture(), "Убрать свою картинку из проекта (она уйдёт в backups)");
        _restoreTexture.IsVisible = false;
        _replaceSound = Ui.Button("Заменить своим звуком…", () => _ = ReplaceSoundAsync(),
            "Свой звук WAV вместо этого: в проекте, для F5 и мода. Игра проиграет его везде, где играет этот. Звук приводится " +
            "к виду звуков игры (PCM 16 бит, моно или стерео — как у этого); файлы игры не меняются.");
        _replaceSound.IsVisible = false;
        _restoreSound = Ui.Button("Вернуть звук игры", () => RestoreSound(), "Убрать свой звук из проекта (он уйдёт в backups)");
        _restoreSound.IsVisible = false;

        var title = new Border { Padding = new Thickness(8, 6), Child = Ui.Title("Просмотр ресурса") };
        SetDock(title, Dock.Top);
        Children.Add(title);
        var head = new Border { Padding = new Thickness(8, 0), Child = Ui.Column(2, _name, _path) };
        SetDock(head, Dock.Top);
        Children.Add(head);
        SetDock(_visual, Dock.Top);
        Children.Add(_visual);
        var bottom = new Border
        {
            Padding = new Thickness(8, 4, 8, 8),
            Child = Ui.Column(6, new WrapPanel { Children = { _addToLevel, _openLevel, _replaceTexture, _restoreTexture, _replaceSound, _restoreSound, _extract, _toBlender, _copy, _reveal } },
                              _pluginButtons, _status),
        };
        foreach (var b in new[] { _addToLevel, _openLevel, _replaceTexture, _restoreTexture, _replaceSound, _restoreSound, _extract, _toBlender, _copy, _reveal })
            b.Margin = new Thickness(0, 0, 6, 4);
        SetDock(bottom, Dock.Bottom);
        Children.Add(bottom);
        Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(8, 0, 8, 4), Child = _info } });
        Show(null);
    }

    public SceneViewport View => _view;
    public AssetInfo? Asset => _asset;

    // ---------------------------------------------------------------- plugins (spec §15)

    private readonly WrapPanel _pluginButtons = new();
    /// <summary>The loaded plugins: their resource kinds describe the shown resource, their exporters get buttons.</summary>
    public PluginHost? Plugins { get; set; }
    /// <summary>What a plugin's code gets when it runs for this preview (the editor fills in game and project).</summary>
    public Func<PluginState, PluginContext>? PluginContextFor { get; set; }
    /// <summary>The plugin buttons «Экспорт: …» shown now (the self-test reads them).</summary>
    public IEnumerable<Button> PluginButtons => _pluginButtons.Children.OfType<Button>();

    private void ShowPluginParts(AssetInfo asset, int token)
    {
        _pluginButtons.Children.Clear();
        if (Plugins == null || _game == null)
            return;
        foreach (var (plugin, kind) in Plugins.AssetKinds.Where(k => k.Item.Matches(asset.Path.Entry)))
        {
            Load(token, game =>
            {
                try
                {
                    return kind.Describe(game.Read(asset.Path));
                }
                catch (Exception ex)
                {
                    return $"плагин не смог описать файл: {ex.GetType().Name}: {ex.Message}";
                }
            }, text =>
            {
                Heading($"{kind.Title} — плагин «{plugin.Title}»");
                Line(text, Brushes.White, 12);
            });
        }
        foreach (var (plugin, exporter) in Plugins.Exporters)
        {
            bool accepts;
            try
            {
                accepts = exporter.Accepts(asset.Path, asset.Kind);
            }
            catch (Exception ex)
            {
                Log.Warn("plugins", $"{plugin.Title}, «{exporter.Title}»: {ex.Message}");
                continue;
            }
            if (!accepts)
                continue;
            var button = Ui.Button("Экспорт: " + exporter.Title + "…", () => _ = PluginExportAsync(plugin, exporter),
                $"Сохранить ресурс через плагин «{plugin.Title}»");
            button.Margin = new Thickness(0, 0, 6, 4);
            _pluginButtons.Children.Add(button);
        }
    }

    /// <summary>A plugin's export: the file name is asked, the plugin's code runs off the UI thread.</summary>
    public async Task<string?> PluginExportAsync(PluginState plugin, PluginExporter exporter, string? toFile = null)
    {
        if (_asset is not { } asset || _game == null || PluginContextFor == null)
            return null;
        if (toFile == null)
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
                return null;
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Tongue.T($"{exporter.Title}: {asset.Name}"),
                SuggestedFileName = asset.Name + exporter.FileExtension,
                DefaultExtension = exporter.FileExtension.TrimStart('.'),
            });
            toFile = file?.TryGetLocalPath();
            if (toFile == null)
                return null;
        }
        var context = PluginContextFor(plugin);
        try
        {
            var data = await Task.Run(() => exporter.Export(context, asset.Path));
            await File.WriteAllBytesAsync(toFile, data);
            SetStatus($"Сохранено плагином «{plugin.Title}»: {toFile} ({data.Length:N0} байт)");
            Log.Info("plugins", $"{plugin.Title}, «{exporter.Title}»: {asset.Path} → {toFile}");
            return toFile;
        }
        catch (Exception ex)
        {
            SetStatus($"Плагин «{plugin.Title}» не смог сохранить: {ex.Message}", bad: true);
            Log.Warn("plugins", $"{plugin.Title}, «{exporter.Title}»: {ex.Message}");
            return null;
        }
    }
    /// <summary>«Открыть в 3D-виде» of a level: the main window opens it.</summary>
    public event Action<AssetPath>? OpenLevelRequested;
    public Button OpenLevelButton => _openLevel;
    public Button AddToLevelButton => _addToLevel;
    /// <summary>«Добавить в уровень» pressed for the shown model.</summary>
    public event Action<AssetPath>? AddToLevelRequested;
    /// <summary>Whether a resource can go into the open level (the button shows only then); null — never.</summary>
    public Func<AssetInfo, bool>? CanAddToLevel { get; set; }

    /// <summary>The buttons follow what the editor has open (a level to add to or not).</summary>
    public void RefreshActions() =>
        _addToLevel.IsVisible = _asset is { } a && _game != null && CanAddToLevel?.Invoke(a) == true;

    public void SetStatus(string text, bool bad = false)
    {
        _status.Text = text;
        _status.Foreground = bad ? Ui.Bad : Ui.Dim;
    }
    /// <summary>The model shown in the 3D view (null — none or not loaded yet).</summary>
    public CpuModel? Model => _world.Items.FirstOrDefault()?.Model;
    /// <summary>The picture shown for a texture or material (null — none).</summary>
    public Picture? ShownPicture { get; private set; }
    /// <summary>The project's own picture shown in place of the texture («textures/…: картинка …»), null — the game's.</summary>
    public string? OwnPicture { get; private set; }
    public WaveInfo? Sound { get; private set; }
    /// <summary>Lines of the info block (the self-test reads them).</summary>
    public IEnumerable<string> InfoLines => _info.Children.OfType<TextBlock>().Select(t => t.Text ?? "");
    /// <summary>Loading of the shown resource finished (its picture, model or info is in place).</summary>
    public bool Ready { get; private set; }

    public void SetGame(GameData? game)
    {
        _game = game;
        _globals = null;
        _library.SetGame(game);
        Show(null);
    }

    /// <summary>The project's own models changed (0.9.48): the shown one is drawn anew, one that is gone — cleared.</summary>
    public void RefreshOwn()
    {
        if (_asset is { } a && GameData.IsOwn(a.Path.Package))
            Show(_game?.FindEntry(a.Path) == null ? null : a);
    }

    /// <summary>Stops what plays (the browser is left).</summary>
    public void Pause() => WavePlayer.Stop();

    public void Show(AssetInfo? asset)
    {
        int token = ++_token;
        _asset = asset;
        Ready = false;
        ShownPicture = null;
        OwnPicture = null;
        OwnSound = null;
        Sound = null;
        _sound = null;
        _bounds = null;
        _info.Children.Clear();
        _status.Text = "";
        _status.Foreground = Ui.Dim;
        _reveal.IsVisible = false;
        _openLevel.IsVisible = asset is { IsLevel: true } && _game != null;
        _addToLevel.IsVisible = asset != null && _game != null && CanAddToLevel?.Invoke(asset) == true;
        _replaceTexture.IsVisible = asset is { Kind: AssetKind.Texture } && _game != null && EnsureProject != null;
        _replaceTexture.IsEnabled = true;
        _restoreTexture.IsVisible = false;
        _replaceSound.IsVisible = asset is { Kind: AssetKind.Sound } && _game != null && EnsureProject != null;
        _replaceSound.IsEnabled = true;
        _restoreSound.IsVisible = false;
        _world.Clear();
        _image.Source = null;
        WavePlayer.Stop();
        _extract.IsEnabled = _copy.IsEnabled = asset != null && _game != null;
        _toBlender.IsVisible = asset is { Kind: AssetKind.Model, IsLevel: false } && _game != null;
        if (asset == null || _game == null)
        {
            _pluginButtons.Children.Clear();
            _name.Text = "";
            _path.Text = "";
            _placeholder.Text = _game == null ? "Игра не найдена — показывать нечего." : "Выберите ресурс в списке слева: модель, текстуру, звук, материал или уровень.";
            ShowVisual(_placeholder);
            Ready = true;
            return;
        }
        ShowPluginParts(asset, token);
        _name.Text = asset.Title ?? asset.Name;
        _path.Text = $"{asset.Path} · {(asset.IsLevel ? "Уровень" : AssetKinds.Describe(asset.Kind))} · {AssetBrowser.SizeText(asset.Size)}";
        _placeholder.Text = "Загрузка…";
        ShowVisual(_placeholder);
        switch (asset.Kind)
        {
            case AssetKind.Model when asset.IsLevel:
                ShowLevel(asset, token);
                break;
            case AssetKind.Model:
                ShowModel(asset, token);
                break;
            case AssetKind.Texture:
                ShowTexture(asset, token);
                break;
            case AssetKind.Sound:
                ShowSound(asset, token);
                break;
            case AssetKind.Material:
                ShowMaterial(asset, token);
                break;
            default:
                ShowOther(asset, token);
                break;
        }
    }

    private void ShowVisual(Control which)
    {
        foreach (var c in _visual.Children)
            c.IsVisible = c == which;
        // the 3D view keeps its OpenGL context while hidden; it just does not draw
    }

    private void Line(string text, IBrush? color = null, double size = 12)
    {
        var t = Ui.Text(text, size, color);
        t.TextWrapping = TextWrapping.Wrap;
        _info.Children.Add(t);
    }

    private void Heading(string text) => Line(text, Ui.Accent, 13);

    /// <summary>Work on a worker thread, its result on the UI thread — unless another resource was chosen meanwhile.</summary>
    private void Load<T>(int token, Func<GameData, T> work, Action<T> done)
    {
        var game = _game!;
        Task.Run(() => work(game)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (token != _token)
                return;
            if (t.IsFaulted)
            {
                var ex = t.Exception!.GetBaseException();
                _placeholder.Text = "Не удалось прочитать: " + ex.Message;
                ShowVisual(_placeholder);
                Log.Warn("assets", $"{_asset?.Path}: {ex.Message}");
                Ready = true;
                return;
            }
            done(t.Result);
            Ready = true;
        }));
    }

    // ---------------------------------------------------------------- models

    private void ShowModel(AssetInfo asset, int token)
    {
        _library.Request(asset.Path, async (model, error) =>
        {
            if (token != _token)
                return;
            if (model == null)
            {
                _placeholder.Text = "Модель не показать: " + error;
                ShowVisual(_placeholder);
                Ready = true;
                return;
            }
            // a garment's file in the cloth and dyes of the game's item made of it
            var scene = _game is { } game ? await StageScene.File(_library, game, asset.Path, ItemOf) ?? StageScene.Of(model) : StageScene.Of(model);
            if (token != _token)
                return;
            var camera = Thumbnails.Stage(_world, _view, scene, () => token == _token);
            float cell = AddGrid(model);
            _world.Touch();
            _bounds = (scene.Min, scene.Max);
            ShowVisual(_viewHost);
            _view.SetFreeCamera(camera, animate: false);
            _turntable.Start(_world, scene.Centre);
            _view.Redraw();
            // the model just shown and a few before it stay ready, the rest is let go
            _library.Trim(4);
            ModelInfo(model, cell);
            Ready = true;
        });
    }

    /// <summary>Which item of the game a model file belongs to (<see cref="Thumbnails.ItemOf"/>).</summary>
    public Func<string, uint?>? ItemOf { get; set; }

    /// <summary>A floor grid under the model, cells of a round size: its scale at a glance. Returns the cell size.</summary>
    private float AddGrid(CpuModel model)
    {
        var size = model.Size;
        float extent = MathF.Max(MathF.Max(size.X, size.Z), size.Y * 0.6f) * 0.75f + 1f;
        float[] steps = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000];
        float cell = steps.FirstOrDefault(s => extent / s <= 6f, 1000f);
        int n = (int)MathF.Ceiling(extent / cell);
        var c = model.Center;
        float y = model.BoundsMin.Y;
        float x0 = MathF.Round(c.X / cell) * cell, z0 = MathF.Round(c.Z / cell) * cell;
        var colour = new Vector4(0.42f, 0.40f, 0.37f, 1f);
        for (int i = -n; i <= n; i++)
        {
            _world.Lines.Add((new Vector3(x0 + i * cell, y, z0 - n * cell), new Vector3(x0 + i * cell, y, z0 + n * cell), colour));
            _world.Lines.Add((new Vector3(x0 - n * cell, y, z0 + i * cell), new Vector3(x0 + n * cell, y, z0 + i * cell), colour));
        }
        return cell;
    }

    private void ModelInfo(CpuModel model, float cell)
    {
        var s = model.Size;
        Heading("Модель");
        Line($"Размер: {s.X / 100:F2} × {s.Y / 100:F2} × {s.Z / 100:F2} м (ширина × высота × глубина)", Brushes.White, 13);
        Line($"Клетка сетки под моделью: {(cell >= 100 ? $"{cell / 100:0.#} м" : $"{cell:0} см")}");
        Line($"Частей: {model.Parts.Count}, треугольников: {model.Indices.Length / 3:N0}");
        if (model.Markers.Count > 0)
            Line("Метки: " + string.Join(", ", model.Markers.Keys) + " (точки крепления: огонь факела и т. п.)");
        var shown = model.Materials.Where(m => !m.Hidden).ToList();
        Heading($"Материалы ({shown.Count})");
        foreach (var m in shown)
        {
            Line($"• {m.Name}: {(m.MapNames.Length > 0 ? m.MapNames : "без текстур")}" + (m.TextureName != null ? $" — {m.TextureName}" : "") +
                 (m.Guessed ? " (подобрана для просмотра)" : ""));
        }
        int hidden = model.Materials.Count - shown.Count;
        if (hidden > 0)
            Line($"Служебных материалов (не рисуются): {hidden}", Ui.Dim);
        if (_asset?.Path.PackageStem.Equals("Characters", StringComparison.OrdinalIgnoreCase) == true)
            Line("Одежда и доспехи надеваются на тело по номерам частей тела: здесь показана в позе файла.", Ui.Dim);
        if (_asset is { } asset && (asset.Path.PackageStem.Equals("Objlib", StringComparison.OrdinalIgnoreCase) ||
                                    asset.Path.PackageStem.Equals("Objects", StringComparison.OrdinalIgnoreCase)))
            UsageInfo(asset.Path);
    }

    /// <summary>All levels of the game, which model stands where (read once in the background, half a second).</summary>
    private static Task<AssetUsage>? _usage;
    private static GameData? _usageGame;

    /// <summary>The text «В уровнях игры» of the model shown (the self-test reads it).</summary>
    public string UsageText { get; private set; } = "";

    /// <summary>
    /// «В уровнях игры»: the levels the model stands in and how many times, the storages it lies in, the creatures that
    /// hold, wear or carry it (ТЗ §12.1, поиск зависимостей).
    /// </summary>
    private void UsageInfo(AssetPath model) => UsageInfo("В уровнях игры", u => u.ModelText(model));

    /// <summary>The «who uses» section of a resource: the text comes from <see cref="AssetUsage"/> built in the background.</summary>
    private void UsageInfo(string heading, Func<AssetUsage, string> text)
    {
        if (_game is not { } game)
            return;
        if (_usage == null || !ReferenceEquals(_usageGame, game))
        {
            _usageGame = game;
            _usage = Task.Run(() => AssetUsage.Build(game));
        }
        Heading(heading);
        var line = Ui.Text("Ищу во всех уровнях…", 12, Ui.Dim);
        line.TextWrapping = TextWrapping.Wrap;
        _info.Children.Add(line);
        UsageText = "";
        int token = _token;
        _usage.ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (token != _token)
                return;
            if (t.IsFaulted)
            {
                line.Text = "Уровни не прочитаны: " + t.Exception!.GetBaseException().Message;
                return;
            }
            UsageText = text(t.Result);
            line.Text = UsageText;
            line.Foreground = UsageText.StartsWith("Ни в одном", StringComparison.Ordinal) || UsageText.StartsWith("В уровнях и базе", StringComparison.Ordinal)
                ? Ui.Dim : Ui.Fore;
        }));
    }

    // ---------------------------------------------------------------- textures

    /// <summary>The open project (own pictures in place of game textures live there); null — none open.</summary>
    public Func<EckProject?>? ProjectOf { get; set; }
    /// <summary>The project to put an own picture into (the open one or the default one); null — replacing is not offered.</summary>
    public Func<EckProject>? EnsureProject { get; set; }
    /// <summary>A texture got an own picture or was put back (the main view shows the change).</summary>
    public event Action<AssetPath>? TextureChanged;
    public Button ReplaceTextureButton => _replaceTexture;
    public Button RestoreTextureButton => _restoreTexture;
    public Button ReplaceSoundButton => _replaceSound;
    public Button RestoreSoundButton => _restoreSound;

    /// <summary>The project's own sound of the shown game sound ("sounds/…: what it becomes"), null — none.</summary>
    public string? OwnSound { get; private set; }

    private async Task ReplaceSoundAsync()
    {
        if (_asset is not { Kind: AssetKind.Sound } || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T($"Звук WAV вместо {_asset.Name}"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Звук WAV")) { Patterns = SoundEdits.Extensions.Select(e => "*" + e).ToArray() }],
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } file)
            ReplaceSound(file);
    }

    /// <summary>Puts <paramref name="file"/> in place of the shown game sound (in the project); the error text or null.</summary>
    public string? ReplaceSound(string file)
    {
        if (_asset is not { Kind: AssetKind.Sound } asset || _game is not { } game || EnsureProject?.Invoke() is not { } project)
            return "Нет звука или проекта";
        try
        {
            var edit = SoundEdits.Replace(game, project, asset.Path, file);
            Show(asset);
            SetStatus($"Звук {asset.Name} заменён своим {Path.GetFileName(file)} (в проекте: {edit.File}). «Слушать» — как его получит игра; " +
                      "в игре — F5, у игроков — в моде.");
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetStatus("Не заменён: " + ex.Message, bad: true);
            return ex.Message;
        }
    }

    /// <summary>Takes the project's sound away from the shown game sound; false when it had none.</summary>
    public bool RestoreSound()
    {
        if (_asset is not { Kind: AssetKind.Sound } asset || ProjectOf?.Invoke() is not { } project)
            return false;
        try
        {
            if (!SoundEdits.Reset(project, asset.Path))
                return false;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            SetStatus("Не вернулся: " + ex.Message, bad: true);
            return false;
        }
        Show(asset);
        SetStatus($"Звук {asset.Name} — снова как в игре (свой — в backups проекта).");
        return true;
    }

    private async Task ReplaceTextureAsync()
    {
        if (_asset is not { Kind: AssetKind.Texture } || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tongue.T($"Картинка вместо текстуры {_asset.Name}"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tongue.T("Картинка")) { Patterns = TextureEdits.PictureExtensions.Select(e => "*" + e).ToArray() }],
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } file)
            ReplaceTexture(file);
    }

    /// <summary>Puts <paramref name="file"/> in place of the shown texture (in the project); the error text or null.</summary>
    public string? ReplaceTexture(string file)
    {
        if (_asset is not { Kind: AssetKind.Texture } asset || _game is not { } game || EnsureProject?.Invoke() is not { } project)
            return "Нет текстуры или проекта";
        try
        {
            var edit = TextureEdits.Replace(game, project, asset.Path, file);
            TextureChanged?.Invoke(asset.Path);
            Show(asset);
            SetStatus($"Текстура {asset.Name} заменена картинкой {Path.GetFileName(file)} (в проекте: {edit.Image}). " +
                      "Видна в 3D-виде; в игре — F5, у игроков — в моде.");
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetStatus("Не заменена: " + ex.Message, bad: true);
            return ex.Message;
        }
    }

    /// <summary>Takes the project's picture away from the shown texture; false when it had none.</summary>
    public bool RestoreTexture()
    {
        if (_asset is not { Kind: AssetKind.Texture } asset || ProjectOf?.Invoke() is not { } project)
            return false;
        try
        {
            if (!TextureEdits.Reset(project, asset.Path))
                return false;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            SetStatus("Не вернулась: " + ex.Message, bad: true);
            return false;
        }
        TextureChanged?.Invoke(asset.Path);
        Show(asset);
        SetStatus($"Текстура {asset.Name} — снова как в игре (картинка — в backups проекта).");
        return true;
    }

    private void ShowTexture(AssetInfo asset, int token)
    {
        bool alphaOnly = _alpha.IsChecked == true;
        var project = ProjectOf?.Invoke();
        Load(token, game =>
        {
            var t = RfiTexture.Parse(game.Read(asset.Path));
            var cannot = RfiWriter.CannotReplace(t);
            var edit = project != null && cannot == null ? TextureEdits.Load(project).Find(asset.Path) : null;
            string? own = null;
            var shown = t;
            if (edit != null)
            {
                // what the game gets: the project's picture in the game texture's size and format
                shown = RfiTexture.Parse(TextureEdits.Build(game, project!, edit));
                var (_, pw, ph) = TextureEdits.Picture(project!, edit);
                own = $"{edit.Image}: {TextureEdits.Describe(t, pw, ph)}";
            }
            var picture = TexturePictures.Decode(shown, 1024, alphaOnly);
            var stem = Path.GetFileNameWithoutExtension(asset.Name);
            var users = game.LibraryMaterials
                .Where(m => m.Value.Material.Layers.Any(l => l.Texture.Length > 0 && Path.GetFileNameWithoutExtension(l.Texture).Equals(stem, StringComparison.OrdinalIgnoreCase)))
                .Select(m => m.Key).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            return (Texture: t, Picture: picture, Users: users, Own: own, Cannot: cannot);
        }, r =>
        {
            ShownPicture = r.Picture;
            OwnPicture = r.Own;
            _restoreTexture.IsVisible = r.Own != null;
            _replaceTexture.IsEnabled = r.Cannot == null;
            if (r.Cannot != null)
                ToolTip.SetTip(_replaceTexture, "Эту текстуру заменить нельзя: " + r.Cannot);
            _image.Source = r.Picture.ToBitmap();
            _alpha.IsVisible = RfiFormats.HasAlpha(r.Texture.Format) && r.Texture.Format != RfiPixelFormat.A8;
            ShowVisual(_imageHost);
            _info.Children.Clear();
            if (r.Own != null)
            {
                Heading("Своя картинка проекта");
                Line(r.Own, Ui.Good, 13);
                Line("Показана она — так её получит игра (F5) и мод: везде, где игра берёт эту текстуру. «Вернуть как в игре» убирает её.");
            }
            Heading("Текстура");
            Line($"{r.Texture.Width} × {r.Texture.Height}, {RfiFormats.Describe(r.Texture.Format)}" + (r.Texture.FormatGuessed ? " (формат угадан)" : ""), Brushes.White, 13);
            if (r.Cannot != null)
                Line("Своей картинкой не заменяется: " + r.Cannot, Ui.Dim);
            Line($"Уровней детализации: {r.Texture.MipCount}; показан {r.Picture.Width} × {r.Picture.Height}");
            if (r.Texture.Format == RfiPixelFormat.A8)
                Line("Маска прозрачности: показана серым (белое — непрозрачно).");
            else if (RfiFormats.IsSingleChannel(r.Texture.Format))
                Line("Один канал (серый). В Apparel и ComponentTex такие текстуры — карты оттенков: игра красит их цветом предмета.");
            else if (r.Texture.Format == RfiPixelFormat.Bc5)
                Line("Два канала — карта нормалей (рельеф).");
            var stem = Path.GetFileNameWithoutExtension(asset.Name);
            Line(stem.EndsWith('d') ? "Окончание «d» — цвет." : stem.EndsWith('n') ? "Окончание «n» — нормали (рельеф)." :
                 stem.EndsWith('s') ? "Окончание «s» — блеск." : stem.EndsWith('o') ? "Окончание «o» — прозрачность." : "", Ui.Dim);
            if (r.Users.Count > 0)
            {
                Heading($"В материалах ({r.Users.Count})");
                Line(string.Join(", ", r.Users.Take(24)) + (r.Users.Count > 24 ? $" и ещё {r.Users.Count - 24}" : ""));
            }
        });
    }

    // ---------------------------------------------------------------- sounds

    private void ShowSound(AssetInfo asset, int token)
    {
        var project = ProjectOf?.Invoke();
        Load(token, game =>
        {
            var bytes = game.Read(asset.Path);
            var cannot = SoundEdits.CannotReplace(game, asset.Path);
            var edit = project != null && cannot == null ? SoundEdits.Load(project).Find(asset.Path) : null;
            string? own = null;
            byte[]? built = null;
            if (edit != null)
            {
                // what the game gets: the project's sound as the game's own are written
                built = SoundEdits.Build(game, project!, edit);
                var (channels, rate) = SoundEdits.GameFormat(game, asset.Path);
                own = $"{edit.File}: {SoundEdits.Describe(SoundEdits.Own(project!, edit), channels, rate)}";
            }
            return (Bytes: bytes, Built: built, Own: own, Cannot: cannot);
        }, r =>
        {
            var bytes = r.Built ?? r.Bytes;
            _sound = bytes;
            OwnSound = r.Own;
            _restoreSound.IsVisible = r.Own != null;
            _replaceSound.IsEnabled = r.Cannot == null;
            if (r.Cannot != null)
                ToolTip.SetTip(_replaceSound, "Этот звук заменить нельзя: " + r.Cannot);
            Sound = WaveInfo.Read(bytes);
            _soundText.Text = Sound != null ? Sound.Describe() : "Заголовок WAV не прочитан.";
            ShowVisual(_soundHost);
            if (r.Own != null)
            {
                Heading("Свой звук проекта");
                Line(r.Own, Ui.Good, 13);
                Line("«Слушать» играет его — так его получит игра (F5) и мод: везде, где игра играет этот звук. «Вернуть звук игры» убирает его.");
            }
            Heading("Звук");
            var game = r.Built != null ? WaveInfo.Read(r.Bytes) : Sound;
            Line(game != null ? game.Describe() : "Не WAV: проиграть нельзя.", Brushes.White, 13);
            if (r.Cannot != null)
                Line("Своим звуком не заменяется: " + r.Cannot, Ui.Dim);
            Line("Проигрывается через Windows; громкость — системная.", Ui.Dim);
            // who plays it: a hit-sound set of weapons, an impact of a physical material, a voice (0.9.30, ТЗ §12.1)
            if (asset.Path.PackageStem.Equals("Sound", StringComparison.OrdinalIgnoreCase))
                UsageInfo("Кто использует", u => u.SoundText(asset.Path));
        });
    }

    private void PlaySound()
    {
        if (_sound == null || Sound == null)
            return;
        _status.Text = WavePlayer.Play(_sound) ? $"Играет: {_asset?.Name} ({Sound.Seconds:F1} с)" : "Windows не проиграл этот звук.";
    }

    // ---------------------------------------------------------------- materials

    private void ShowMaterial(AssetInfo asset, int token)
    {
        Load(token, game =>
        {
            var archive = game.Nested(asset.Path.Package, asset.Path.Entry);
            var entry = archive.Find(asset.Path.Name) ?? throw new FileNotFoundException("Нет материала " + asset.Path);
            var material = new RfcMaterial(Name16.From(asset.Path.Name), archive.Read(entry));
            var layers = material.Layers.Select(l => (Layer: l, Found: l.Texture.Length > 0 ? game.FindTextureFile(l.Texture) : null)).ToList();
            Picture? picture = null;
            var colour = layers.FirstOrDefault(l => l.Layer.Kind == RfcMaterialLayer.KindDiffuse && l.Found != null).Found
                         ?? layers.FirstOrDefault(l => l.Found != null).Found;
            if (colour != null)
                picture = TexturePictures.Decode(RfiTexture.Parse(game.Read(colour.Path)), 512);
            return (Material: material, Layers: layers, Picture: picture, Shown: colour);
        }, r =>
        {
            if (r.Picture != null)
            {
                ShownPicture = r.Picture;
                _image.Source = r.Picture.ToBitmap();
                _alpha.IsVisible = false;
                ShowVisual(_imageHost);
            }
            else
            {
                _placeholder.Text = "У материала нет текстур: он рисуется своим цветом.";
                ShowVisual(_placeholder);
            }
            Heading("Материал");
            Line($"Библиотека: {asset.Path.Package}/{asset.Path.Entry}", Brushes.White, 13);
            var c = r.Material.DiffuseColor;
            Line($"Цвет: {c.X:F2}, {c.Y:F2}, {c.Z:F2} (непрозрачность {c.W:F2})");
            if (r.Shown != null)
                Line("Показана текстура: " + r.Shown.Path, Ui.Dim);
            Heading($"Слои ({r.Layers.Count})");
            foreach (var (layer, found) in r.Layers)
                Line($"• {layer.KindName}: {(layer.Texture.Length > 0 ? layer.Texture : "—")}" +
                     (layer.Texture.Length == 0 ? "" : found != null ? $" → {found.Path}" : " (в игре нет такого файла)"));
        });
    }

    // ---------------------------------------------------------------- levels and the rest

    private void ShowLevel(AssetInfo asset, int token)
    {
        Load(token, game =>
        {
            var rfc = game.ReadModel(asset.Path);
            var nodes = rfc.Nodes.ToList();
            int lights = nodes.Count(n => LevelLight.TryRead(n, nodes) != null);
            _globals ??= LevelObjects.Globals.Load(game);
            var objects = LevelObjects.Read(rfc, _globals);
            return (Rfc: rfc, Lights: lights, Objects: objects);
        }, r =>
        {
            _placeholder.Text = "Уровень игры. Кнопка «Открыть в 3D-виде» внизу покажет его в главном окне (только просмотр).";
            ShowVisual(_placeholder);
            Heading("Уровень");
            Line(LevelHint(asset.Name), Brushes.White, 13);
            if (r.Rfc.Grid is { } g)
                Line($"Сетка стен и пола: {g.Width} × {g.Height} клеток по {RfcGridChunk.CellSize / 100:0} м; наборов стен {g.WallSets.Count}, пола {g.FloorSets.Count}");
            Line($"Расставленной обстановки (Objlib): {r.Rfc.Placements.Count():N0}");
            Line($"Источников света: {r.Lights}");
            Line($"Объектов уровня: {r.Objects.Count:N0}");
            foreach (var group in r.Objects.GroupBy(o => o.CategoryText).OrderByDescending(g => g.Count()))
                Line($"• {group.Key}: {group.Count():N0}");
        });
    }

    /// <summary>Where a level is seen in the game (only the main menu room is checked by the kit).</summary>
    public static string LevelHint(string entry)
    {
        var n = Path.GetFileNameWithoutExtension(entry).ToLowerInvariant();
        if (n == "menuscene")
            return "Фон главного меню — виден сразу после запуска игры (проверено).";
        if (n.StartsWith("arena"))
            return "Режим «Арена» (где именно — не проверено).";
        if (n == "exanima01")
            return "Первый уровень сюжета: в нём начинается новая игра (проверено).";
        if (n.StartsWith("exanima"))
            return "Уровень сюжета (какой именно — не проверено).";
        return "Назначение не проверено.";
    }

    private void ShowOther(AssetInfo asset, int token)
    {
        Load(token, game =>
        {
            if (asset.Kind == AssetKind.Package)
                return $"Пакет внутри пакета: записей {game.Nested(asset.Path.Package, asset.Path.Entry).Entries.Count:N0}" +
                       (game.IsMaterialLibrary(asset.Path.Package, asset.Path.Entry) ? " (библиотека материалов: они в списке как «Материалы»)." : ".");
            if (asset.Kind == AssetKind.Dialogue)
                return string.Join("\n", Texts(game.Read(asset.Path)).Select(t => "• " + t));
            if (asset.Path == Eck.Core.Characters.HumanoidMotions.Path && Eck.Core.Characters.HumanoidMotions.Load(game) is { } motions)
                return $"Движения людей и существ: наборов {motions.Sets.Count}, движений {motions.Sets.Sum(s => s.Slots.Count(m => m != null))}, костей {motions.Bones}.\n" +
                       string.Join("\n", motions.Sets.Select(s => $"• {s.Name}{(s.Parent.Length > 0 && s.Parent != s.Name ? $" (поверх {s.Parent})" : "")}: {s.Slots.Count(m => m != null)}"));
            return "";
        }, text =>
        {
            _placeholder.Text = AssetKinds.Describe(asset.Kind) + ". Просмотра для этого типа нет — можно извлечь файл.";
            ShowVisual(_placeholder);
            Heading(AssetKinds.Describe(asset.Kind));
            if (text.Length > 0)
                Line(text, Brushes.White, 13);
            var about = asset.Kind switch
            {
                AssetKind.Database => "База данных игры (RDB): шаблоны объектов, строки, существа — читается редактором по частям.",
                AssetKind.Factory => "Фабрика предмета: из каких деталей (Components) собирается оружие или доспех.",
                AssetKind.Powers => "Дерево сил (PWR): правится в «Редакторы → Способности».",
                AssetKind.Terrain => "Земля уровня (RFT): рельеф под сеткой, виден в 3D-виде уровня.",
                AssetKind.Ftb => "Таблица FTB (назначение не изучено).",
                AssetKind.Animation => "«Извлечь…» — GLB: человек со скелетом и всеми движениями (для Блендера). Тело с движениями одной расы — извлеките её «…base.rfc»: skelbase, ogrebase, golembase…",
                AssetKind.Shaders => "Библиотека шейдеров игры (FLB).",
                AssetKind.Manual => "Страницы встроенного руководства (FDS).",
                AssetKind.Dialogue => "Кто говорит и что. Формат не разобран — выше тексты, найденные в файле по порядку.",
                _ => "",
            };
            if (about.Length > 0)
                Line(about);
        });
    }

    /// <summary>Readable text runs of a file (Latin-1 letters, at least 4 in a row), in file order.</summary>
    public static List<string> Texts(byte[] data, int min = 4)
    {
        var result = new List<string>();
        var run = new System.Text.StringBuilder();
        void Flush()
        {
            var t = run.ToString().Trim();
            if (t.Length >= min && t.Any(char.IsLetter))
                result.Add(t);
            run.Clear();
        }
        foreach (byte b in data)
        {
            if (b >= 32 && b < 127 || b >= 0xC0)
                run.Append((char)b);
            else
                Flush();
        }
        Flush();
        return result;
    }

    // ---------------------------------------------------------------- buttons

    private async Task CopyPathAsync()
    {
        if (_asset == null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;
        await clipboard.SetTextAsync(_asset.Path.ToString());
        _status.Text = "Путь скопирован: " + _asset.Path;
    }

    private async Task ExtractAsync()
    {
        if (_asset == null || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            return;
        IStorageFolder? start = null;
        if (_settings.LastExportFolder is { } last && Directory.Exists(last))
            start = await storage.TryGetFolderFromPathAsync(last);
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Tongue.T($"Куда извлечь {_asset.Name}"),
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });
        var dir = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (dir == null)
            return;
        _settings.LastExportFolder = dir;
        _saveSettings();
        await ExtractTo(dir);
    }

    /// <summary>Extracts the shown resource into <paramref name="dir"/> (PNG / GLB / WAV where it can); the files written.</summary>
    public async Task<IReadOnlyList<string>> ExtractTo(string dir)
    {
        if (_asset is not { } asset || _game is not { } game)
            return [];
        _status.Text = "Извлекаю…";
        try
        {
            var files = await Task.Run(() => new Extractor(game).ExtractOne(asset.Path, dir, ExtractMode.Convert));
            _lastExtracted = files.FirstOrDefault();
            _status.Text = "Извлечено: " + string.Join(", ", files.Select(Path.GetFileName)) + " → " + dir;
            _reveal.IsVisible = _lastExtracted != null && OperatingSystem.IsWindows();
            Log.Info("assets", $"Извлечено {asset.Path} → {string.Join(", ", files)}");
            return files;
        }
        catch (Exception ex)
        {
            _status.Text = "Не извлечено: " + ex.Message;
            Log.Warn("assets", $"Не извлечено {asset.Path}: {ex.Message}");
            return [];
        }
    }

    private void RevealExtracted()
    {
        if (_lastExtracted == null || !File.Exists(_lastExtracted))
            return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_lastExtracted}\"") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            _status.Text = "Проводник не открылся: " + ex.Message;
        }
    }
}
