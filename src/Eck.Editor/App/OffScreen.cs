using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace Eck.Editor.App;

/// <summary>
/// Keeps the self-test's windows off the screens. Avalonia 12 puts a window placed far outside every screen back onto
/// one when it is shown: the self-test's main window stood at (0, 0) in front of the user for the whole run, and the
/// real pointer resting over it sent mouse moves that moved what a check was dragging now and then. Every move of a
/// kept window is turned to (-20000, -20000) as Windows asks for it (WM_WINDOWPOSCHANGING), so it never comes on.
/// </summary>
internal static class OffScreen
{
    public const int Far = -20000;
    private const uint WmWindowPosChanging = 0x0046;
    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Bounds rect);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromRect(ref Bounds rect, uint flags);

    /// <summary>A window's rectangle on the desktop (pixels).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Bounds
    {
        public int Left, Top, Right, Bottom;

        public override string ToString() => $"({Left}, {Top})–({Right}, {Bottom})";
    }

    /// <summary>Where a window is on the desktop (null — not Windows or no window yet).</summary>
    public static Bounds? Where(TopLevel window)
    {
        if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle()?.Handle is not { } hwnd || hwnd == 0)
            return null;
        return GetWindowRect(hwnd, out var r) ? r : null;
    }

    /// <summary>No screen shows any part of the window (true when it cannot be told: not Windows).</summary>
    public static bool IsOff(TopLevel window)
    {
        if (Where(window) is not { } r)
            return !OperatingSystem.IsWindows();
        // MONITOR_DEFAULTTONULL: no monitor touches the rectangle
        return MonitorFromRect(ref r, 0) == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public nint Hwnd, InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    // one delegate for all windows: kept alive here, the window only holds it
    private static readonly Win32Properties.CustomWndProcHookCallback Hook = OnMessage;

    /// <summary>The window stays off the screens (Windows only; elsewhere nothing happens).</summary>
    public static void Keep(TopLevel window)
    {
        if (!OperatingSystem.IsWindows())
            return;
        Win32Properties.AddWndProcHookCallback(window, Hook);
        // the window is made (not shown yet): off the screens before it is shown at all
        if (window.TryGetPlatformHandle()?.Handle is { } hwnd and not 0)
            SetWindowPos(hwnd, 0, Far, Far, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    private static nint OnMessage(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != WmWindowPosChanging || lParam == 0)
            return 0;
        var pos = Marshal.PtrToStructure<WindowPos>(lParam);
        if ((pos.Flags & SwpNoMove) == 0 && (pos.X != Far || pos.Y != Far))
        {
            pos.X = Far;
            pos.Y = Far;
            Marshal.StructureToPtr(pos, lParam, false);
        }
        return 0;
    }
}
