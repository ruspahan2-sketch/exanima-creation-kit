using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// The field of view (FOV) of the 3D view: a button over the view opens a slider. The free camera takes the angle at
/// once (as Blender's view takes a new focal length); the character camera keeps the game's angle (it narrows with
/// the wheel's zoom) unless its tick is off — then it uses the same angle at the start zoom.
/// </summary>
public sealed partial class MainWindow
{
    public const float DefaultFov = 50f;

    private Button? _fovButton;
    private Slider? _fovSlider;
    private CheckBox? _fovGameCheck;

    /// <summary>The slider of the field of view (the self-test sets it).</summary>
    public Slider? FovSlider => _fovSlider;
    public CheckBox? FovGameCheck => _fovGameCheck;
    public string FovButtonText => _fovButton?.Content as string ?? "";

    /// <summary>The view takes the saved angles (from the constructor).</summary>
    private void ApplySavedFov()
    {
        _settings.ViewFov = Math.Clamp(_settings.ViewFov is > 0 and var f ? f : DefaultFov, SceneViewport.MinFov, SceneViewport.MaxFov);
        _view.SetFreeFov(_settings.ViewFov);
        _view.CharacterView.FovOverride = _settings.CharacterFovAsGame ? null : _settings.ViewFov;
    }

    private Button FovButton()
    {
        var value = Ui.Text("", 13, Brushes.White, FontWeight.SemiBold);
        _fovSlider = new Slider
        {
            Minimum = SceneViewport.MinFov,
            Maximum = SceneViewport.MaxFov,
            Value = _settings.ViewFov,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            Width = 240,
        };
        _fovGameCheck = new CheckBox
        {
            Content = Ui.Text("Камера персонажа — как в игре (угол меняет колесо)", 12),
            IsChecked = _settings.CharacterFovAsGame,
        };
        void Show()
        {
            value.Text = $"{_settings.ViewFov:0}°";
            if (_fovButton != null)
                _fovButton.Content = $"Угол обзора {_settings.ViewFov:0}°";
        }
        _fovSlider.ValueChanged += (_, e) =>
        {
            _settings.ViewFov = (float)Math.Round(e.NewValue);
            ApplySavedFov();
            Show();
        };
        _fovGameCheck.IsCheckedChanged += (_, _) =>
        {
            _settings.CharacterFovAsGame = _fovGameCheck.IsChecked == true;
            ApplySavedFov();
            _view.Redraw();
            SaveSettings();
        };
        var reset = Ui.Button($"Как было ({DefaultFov:0}°)", () =>
        {
            _fovSlider.Value = DefaultFov;
            _fovGameCheck.IsChecked = true;
        });
        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new Border
            {
                Padding = new Thickness(4),
                Child = Ui.Column(8,
                    Ui.Text("Угол обзора (FOV), по вертикали", 13, Ui.Accent, FontWeight.SemiBold),
                    Ui.Row(_fovSlider, value),
                    Ui.Text("Свободная камера берёт угол сразу. Шире — видно больше вокруг, но сильнее перспектива.", 11, Ui.Dim),
                    _fovGameCheck,
                    Ui.Text("Без галочки камера персонажа тоже берёт этот угол (в игре он около 28° при начальном зуме).", 11, Ui.Dim),
                    reset),
            },
        };
        // the slider moves many steps: the setting is written once, when the panel closes
        flyout.Closed += (_, _) => SaveSettings();
        _fovButton = Ui.Button("", () => { }, "Угол обзора 3D-вида (FOV): шире или уже");
        _fovButton.Flyout = flyout;
        Show();
        return _fovButton;
    }

    /// <summary>Opens the panel of the field of view (menu «Вид»).</summary>
    private void ShowFovPanel()
    {
        if (_fovButton?.Flyout is { } f)
            f.ShowAt(_fovButton);
    }
}
