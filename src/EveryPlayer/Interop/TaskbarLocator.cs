namespace EveryPlayer.Interop;

/// <summary>
/// Where the taskbar is, in physical pixels. <see cref="AnchorX"/> is the right-hand limit of the free area:
/// the left edge of the notification area, or of another tool's strip that is already docked beside it.
/// <see cref="Strips"/> are all visible strips of other tools, including those that leave a space before that edge.
/// </summary>
internal readonly record struct TaskbarLayout(IntPtr Hwnd, Native.RECT Bounds, int AnchorX, double Scale,
    IReadOnlyList<Native.RECT> Strips);

internal static class TaskbarLocator
{
    /// <summary>The taskbar's own child windows; anything else in there belongs to another program.</summary>
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "TrayNotifyWnd",
        "ReBarWindow32",
        "Start",
        "TrayDummySearchControl",
        "TrayButton",
        "TrayShowDesktopButtonWClass",
        "MSTaskSwWClass",
        "MSTaskListWClass",
        "Windows.UI.Composition.DesktopWindowContentBridge",
        "Windows.UI.Input.InputSite.WindowClass",
        "Windows.UI.Core.CoreWindow",
    };

    /// <summary>The primary taskbar, or null when there is none (Explorer restarting) or it is vertical.</summary>
    public static TaskbarLayout? Find()
    {
        var taskbar = Native.FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !Native.IsWindowVisible(taskbar) || !Native.GetWindowRect(taskbar, out var bounds))
        {
            return null;
        }

        if (bounds.Width <= 0 || bounds.Height <= 0 || bounds.Height > bounds.Width)
        {
            return null;
        }

        var dpi = Native.GetDpiForWindow(taskbar);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;

        var anchor = bounds.Right;
        var tray = Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray != IntPtr.Zero && Native.IsWindowVisible(tray) && Native.GetWindowRect(tray, out var trayRect)
            && trayRect.Width > 0 && trayRect.Left > bounds.Left && trayRect.Left < bounds.Right)
        {
            anchor = trayRect.Left;
        }

        // Other tools (network meters, docks...) park a strip right before the notification area.
        // Step left over each one that touches the current anchor instead of covering it.
        var strips = new List<Native.RECT>();
        Native.EnumWindowsProc collect = (hwnd, _) =>
        {
            if (Native.GetParent(hwnd) == taskbar && Native.IsWindowVisible(hwnd)
                && !ShellClasses.Contains(Native.ClassNameOf(hwnd))
                && Native.GetWindowRect(hwnd, out var r) && r.Width > 0 && r.Width < bounds.Width / 2)
            {
                strips.Add(r);
            }

            return true;
        };
        Native.EnumChildWindows(taskbar, collect, IntPtr.Zero);
        GC.KeepAlive(collect);

        var tolerance = (int)Math.Round(24 * scale);
        bool moved;
        do
        {
            moved = false;
            foreach (var s in strips)
            {
                if (s.Left < anchor && s.Right >= anchor - tolerance)
                {
                    anchor = s.Left;
                    moved = true;
                }
            }
        }
        while (moved);

        return new TaskbarLayout(taskbar, bounds, Math.Max(anchor, bounds.Left), scale, strips);
    }

    /// <summary>
    /// Moves a bar that would cover another tool's strip to the left of it. When there is no room left of
    /// <paramref name="min"/>, it stays where it was: a covered strip is better than a bar nobody can find.
    /// </summary>
    internal static int StepAside(int left, int width, int gap, int min, IReadOnlyList<Native.RECT> strips)
    {
        var free = left;
        foreach (var strip in strips.OrderByDescending(s => s.Right))
        {
            if (strip.Left < free + width && strip.Right > free)
            {
                free = strip.Left - gap - width;
            }
        }

        return free >= min ? free : left;
    }
}
