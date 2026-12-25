using System.Diagnostics;
using System.Numerics;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Eck.Editor.Render;

namespace Eck.Editor.View;

/// <summary>
/// Turns what a small view shows (0.9.50): slowly, under standing lights, so that they run over its material as they do in the
/// game when one walks round a thing. The mouse on the view stops it; let go, it goes on after a few seconds.
/// </summary>
public sealed class Turntable
{
    /// <summary>Degrees a second.</summary>
    public const float Speed = 28f;
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(4);

    /// <summary>Nothing turns by itself (the self-test compares pictures).</summary>
    public static bool Still { get; set; }

    private readonly SceneViewport _view;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<(RenderItem Item, Matrix4x4 Start)> _items = new();
    private Vector3 _centre;
    private TimeSpan _last, _heldUntil;
    private bool _held;

    public Turntable(SceneViewport view)
    {
        _view = view;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, (_, _) => Tick());
        _timer.Stop();
        view.AddHandler(InputElement.PointerPressedEvent, (_, _) => _held = true, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        view.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Let(), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        view.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Let(), RoutingStrategies.Bubble, handledEventsToo: true);
        view.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => Let(), RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>How far it has turned, degrees.</summary>
    public float Degrees { get; private set; }

    private void Let()
    {
        _held = false;
        _heldUntil = _clock.Elapsed + Rest;
    }

    /// <summary>Everything in the world turns about the vertical through <paramref name="centre"/>, from where it stands now.</summary>
    public void Start(RenderWorld world, Vector3 centre)
    {
        _items.Clear();
        _items.AddRange(world.Items.Select(i => (i, i.World)));
        _centre = centre;
        Degrees = 0;
        _held = false;
        _heldUntil = default;
        _last = _clock.Elapsed;
        if (_items.Count > 0)
            _timer.Start();
        else
            _timer.Stop();
    }

    public void Stop()
    {
        _items.Clear();
        _timer.Stop();
    }

    private void Tick()
    {
        var now = _clock.Elapsed;
        float dt = (float)Math.Min(0.1, (now - _last).TotalSeconds);
        _last = now;
        if (Still || _held || now < _heldUntil || !_view.IsEffectivelyVisible || _items.Count == 0)
            return;
        Turn(dt * Speed);
    }

    /// <summary>Turns by so many degrees more.</summary>
    public void Turn(float degrees)
    {
        Degrees = (Degrees + degrees) % 360f;
        var m = Matrix4x4.CreateTranslation(-_centre) * Matrix4x4.CreateRotationY(Degrees * MathF.PI / 180f) * Matrix4x4.CreateTranslation(_centre);
        foreach (var (item, start) in _items)
            item.World = start * m;
        _view.Redraw();
    }
}
