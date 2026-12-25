using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Eck.Core.Motions;

namespace Eck.Editor.Ui;

/// <summary>
/// A movement as it goes (0.9.63): the mannequin of <see cref="MotionPicture"/> plays the chosen frames again and again; the left button turns it, the wheel brings it nearer,
/// a frame can be held. Drawn off the thread of the windows.
/// </summary>
public sealed class MotionView : Control
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly MotionBody _body;
    private LoadedMotion? _shown;
    private WriteableBitmap? _picture;
    private byte[] _rgba = [];
    private Vector3 _centre;
    private DateTime _last;
    private bool _busy, _stale;
    private Point? _grip;

    public MotionView(MotionBody body)
    {
        _body = body;
        ClipToBounds = true;
        MinHeight = 200;
        _timer.Tick += (_, _) => Tick();
        ToolTip.SetTip(this, "Левая кнопка — повернуть, колесо — ближе и дальше");
    }

    /// <summary>The frame shown, from 0.</summary>
    public float At { get; private set; }
    public bool Plays { get; set; } = true;
    /// <summary>How fast, 1 — as in the file.</summary>
    public float Speed { get; set; } = 1;
    public float Yaw { get; private set; } = 0.75f;
    public float Pitch { get; private set; } = 0.26f;
    public float Near { get; private set; } = 1;
    /// <summary>How many pictures have been drawn (for checks).</summary>
    public int Drawn { get; private set; }
    /// <summary>The frame has changed by itself.</summary>
    public event Action? Went;

    /// <summary>Shows a movement from its first frame; null — nothing. The same one with other numbers goes on where it is.</summary>
    public void Show(LoadedMotion? l)
    {
        bool same = l != null && _shown?.Motion.Id == l.Motion.Id && _shown.Clip.Frames.Count == l.Clip.Frames.Count;
        _shown = l;
        if (l != null && !same)
        {
            At = l.Motion.First - 1;
            var way = l.Clip.Frames.Skip(l.Motion.First - 1).Take(l.Motion.Last - l.Motion.First + 1).Select(f => f.Root).DefaultIfEmpty(l.Clip.Frames[0].Root).ToList();
            _centre = new Vector3((way.Min(p => p.X) + way.Max(p => p.X)) / 2, 82, (way.Min(p => p.Z) + way.Max(p => p.Z)) / 2);
        }
        Redraw();
    }

    /// <summary>Holds a frame (from 0).</summary>
    public void Hold(float at)
    {
        Plays = false;
        At = at;
        Redraw();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _last = DateTime.UtcNow;
        _timer.Start();
        Redraw();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Redraw();
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        float passed = (float)Math.Min(0.2, (now - _last).TotalSeconds);
        _last = now;
        if (!Plays || _shown is not { } l || !IsEffectivelyVisible)
            return;
        int first = l.Motion.First - 1, last = l.Motion.Last - 1;
        float at = At + passed * l.Clip.Fps * (l.Motion.Rate > 0 ? l.Motion.Rate : 1) * Speed;
        // a short rest at the end, then again
        At = at > last + l.Clip.Fps * 0.45f || at < first ? first : at;
        Redraw();
        Went?.Invoke();
    }

    private void Redraw()
    {
        if (_busy)
        {
            _stale = true;
            return;
        }
        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int width = (int)Math.Clamp(Bounds.Width * scaling, 0, 900), height = (int)Math.Clamp(Bounds.Height * scaling, 0, 700);
        if (_shown is not { } l || width < 32 || height < 32)
        {
            if (_shown == null)
                InvalidateVisual();
            return;
        }
        if (_rgba.Length != width * height * 4)
            _rgba = new byte[width * height * 4];
        var (rgba, at, motion, clip) = (_rgba, Math.Clamp(At, 0, l.Clip.Frames.Count - 1), l.Motion.Clone(), l.Clip);
        var camera = new MotionCamera(Yaw, Pitch, _centre, Math.Min(height / 235f, width / 260f) * Near);
        _busy = true;
        _stale = false;
        Task.Run(() => MotionPicture.Draw(rgba, width, height, clip, _body, at, motion, camera)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            _busy = false;
            if (t.IsCompletedSuccessfully && rgba.Length == width * height * 4)
                Put(rgba, width, height);
            if (_stale)
                Redraw();
        }), TaskScheduler.Default);
    }

    private void Put(byte[] rgba, int width, int height)
    {
        if (_picture == null || _picture.PixelSize != new PixelSize(width, height))
        {
            _picture?.Dispose();
            _picture = new WriteableBitmap(new PixelSize(width, height), new Avalonia.Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        }
        using (var b = _picture.Lock())
            for (int y = 0; y < height; y++)
                Marshal.Copy(rgba, y * width * 4, b.Address + y * b.RowBytes, width * 4);
        Drawn++;
        InvalidateVisual();
    }

    /// <summary>The bytes of the picture shown now (for checks).</summary>
    public byte[] Picture => (byte[])_rgba.Clone();

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        if (_picture != null && _shown != null)
            context.DrawImage(_picture, new Rect(_picture.Size), new Rect(Bounds.Size));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _grip = e.GetPosition(this);
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        base.OnPointerPressed(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_grip is { } from)
        {
            var to = e.GetPosition(this);
            Turn((float)(from.X - to.X) * 0.01f, (float)(to.Y - from.Y) * 0.008f);
            _grip = to;
        }
        base.OnPointerMoved(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _grip = null;
        e.Pointer.Capture(null);
        base.OnPointerReleased(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        Near = Math.Clamp(Near * MathF.Pow(1.12f, (float)e.Delta.Y), 0.5f, 4);
        Redraw();
        e.Handled = true;
        base.OnPointerWheelChanged(e);
    }

    public void Turn(float yaw, float pitch)
    {
        Yaw += yaw;
        Pitch = Math.Clamp(Pitch + pitch, 0.03f, 1.35f);
        Redraw();
    }
}
