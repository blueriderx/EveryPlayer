namespace EveryPlayer.Interop;

/// <summary>Tells whether an app fills the whole screen that the taskbar is on: a video, a game, a slide show.</summary>
internal sealed class FullScreen
{
    private IntPtr _last;

    /// <summary>
    /// Looks at the window in use. A full-screen window counts on while the user works on another screen, since it
    /// still covers the taskbar's one.
    /// </summary>
    public bool Covers(IntPtr taskbar)
    {
        var screen = Native.MonitorFromWindow(taskbar, Native.MONITOR_DEFAULTTONEAREST);
        var front = Native.GetForegroundWindow();
        if (Fills(front, screen, taskbar))
        {
            _last = front;
            return true;
        }

        var elsewhere = front != IntPtr.Zero
            && Native.MonitorFromWindow(front, Native.MONITOR_DEFAULTTONEAREST) != screen;
        if (!elsewhere || !Fills(_last, screen, taskbar))
        {
            _last = IntPtr.Zero;
        }

        return _last != IntPtr.Zero;
    }

    internal static bool Fills(IntPtr window, IntPtr screen, IntPtr taskbar)
    {
        if (window == IntPtr.Zero || !Native.IsWindowVisible(window) || Native.IsIconic(window)
            || Native.MonitorFromWindow(window, Native.MONITOR_DEFAULTTONEAREST) != screen
            || !Native.GetWindowRect(window, out var rect))
        {
            return false;
        }

        var info = Native.MONITORINFO.Create();
        if (!Native.GetMonitorInfo(screen, ref info) || rect.Left > info.Monitor.Left || rect.Top > info.Monitor.Top
            || rect.Right < info.Monitor.Right || rect.Bottom < info.Monitor.Bottom)
        {
            return false;
        }

        // With a taskbar that hides itself, a maximized window fills the screen too, but it keeps its title bar style.
        if (Native.IsZoomed(window)
            && (Native.GetWindowLong(window, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION)
        {
            return false;
        }

        // Overlays that let clicks through or stay out of the way are not what the user is looking at.
        const int overlay = Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT;
        if ((Native.GetWindowLong(window, Native.GWL_EXSTYLE) & overlay) != 0)
        {
            return false;
        }

        // The desktop, Task View, Start and Search are as large as the screen but belong with the taskbar.
        Native.GetWindowThreadProcessId(window, out var process);
        Native.GetWindowThreadProcessId(taskbar, out var shell);
        return process != shell && Native.ClassNameOf(window) != "Windows.UI.Core.CoreWindow";
    }
}
