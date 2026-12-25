using Avalonia;
using Avalonia.Input;

namespace Eck.Editor.View;

/// <summary>
/// A mode of the left button that stays on until it is turned off (the walls and floor brush), unlike a
/// <see cref="ViewTool"/> that ends with one click: a press starts a stroke, moving with the button down paints,
/// letting it go ends the stroke; moving without the button shows where it would paint. The middle and right
/// buttons still turn and fly the camera.
/// </summary>
public abstract class ViewBrush
{
    public SceneViewport View { get; internal set; } = null!;
    /// <summary>A stroke runs: the left button is down.</summary>
    public bool Stroking { get; internal set; }

    /// <summary>The pointer moved without the left button (show where the brush would paint).</summary>
    protected internal abstract void Hover(Point p, KeyModifiers mods);
    /// <summary>The left button went down: a stroke starts here.</summary>
    protected internal abstract void Press(Point p, KeyModifiers mods);
    /// <summary>The pointer moved with the left button down.</summary>
    protected internal abstract void Stroke(Point p, KeyModifiers mods);
    /// <summary>The stroke ends: <paramref name="keep"/> — the button was let go; else cancelled (Esc, the pointer taken away).</summary>
    protected internal abstract void Release(bool keep);
    /// <summary>The pointer left the view or the brush was turned off: nothing to show under it.</summary>
    protected internal virtual void Leave()
    {
    }
}
