using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Eck.Editor.Render;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// The small stage at the top of the right panel (0.9.50): the chosen thing — an item, a body, a shape — turning in the game's
/// own materials; the mouse turns it, the wheel brings it nearer.
/// </summary>
public sealed class ModelStage : Panel
{
    private readonly ModelLibrary _library;
    private readonly RenderWorld _world = new();
    private readonly SceneViewport _view;
    private readonly Turntable _turntable;
    private readonly TextBlock _note = Ui.Text("", 12, Ui.Dim);
    private (Vector3 Min, Vector3 Max)? _bounds;
    private int _token;

    public ModelStage(ModelLibrary library)
    {
        _library = library;
        Background = Brushes.Black;
        Height = 230;
        ClipToBounds = true;
        _view = new SceneViewport { World = _world, LeftButtonTurns = true, ForgetUnusedModels = true, MinFrameRadius = 2f };
        _view.SceneBounds = () => _bounds;
        _view.SelectionBounds = () => _bounds;
        _turntable = new Turntable(_view);
        _note.HorizontalAlignment = HorizontalAlignment.Center;
        _note.VerticalAlignment = VerticalAlignment.Center;
        _note.TextAlignment = TextAlignment.Center;
        _note.Margin = new Thickness(12);
        _note.IsHitTestVisible = false;
        Children.Add(_view);
        Children.Add(_note);
        ToolTip.SetTip(this, "Вещь в материалах игры. Крутится сама; левая кнопка — повернуть, колесо — ближе, Home — показать целиком");
    }

    public SceneViewport View => _view;
    public Turntable Turntable => _turntable;
    /// <summary>What stands on it now (null — nothing, or it is still loading).</summary>
    public StageScene? Scene { get; private set; }

    public void Clear(string note = "")
    {
        _token++;
        Scene = null;
        _bounds = null;
        _turntable.Stop();
        _world.Clear();
        _note.Text = note;
        _view.Redraw();
    }

    /// <summary>Puts on the stage what <paramref name="make"/> gives; the thing before it stays until the new one is ready.</summary>
    public async void Show(Func<ModelLibrary, Task<StageScene?>>? make, string nothing = "Показать нечего")
    {
        if (make == null)
        {
            Clear(nothing);
            return;
        }
        int token = ++_token;
        if (Scene == null)
            _note.Text = "Загрузка…";
        StageScene? scene = null;
        try
        {
            scene = await make(_library);
        }
        catch (Exception ex)
        {
            Eck.Core.Diagnostics.Log.Warn("stage", ex.Message);
        }
        if (token != _token)
            return;
        if (scene == null)
        {
            Clear(nothing);
            return;
        }
        Scene = scene;
        _note.Text = "";
        var camera = Thumbnails.Stage(_world, _view, scene, () => ReferenceEquals(Scene, scene));
        _world.Touch();
        _bounds = (scene.Min, scene.Max);
        _view.SetFreeCamera(camera, animate: false);
        _turntable.Start(_world, scene.Centre);
        _view.Redraw();
    }
}
