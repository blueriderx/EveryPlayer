using System.Runtime.InteropServices;
using System.Windows.Threading;
using EveryPlayer.Interop;
using Xunit;

namespace EveryPlayer.Tests;

/// <summary>Uses real windows, on a desktop of their own that is never shown.</summary>
public class FullScreenTests
{
    private const uint Popup = 0x80000000, Visible = 0x10000000, Overlapped = 0x00CF0000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);

    [DllImport("user32.dll")]
    private static extern bool SetThreadDesktop(IntPtr desktop);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string? title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [Fact]
    public void The_bar_keeps_level_with_a_taskbar_that_slides_away()
    {
        var gaps = new List<int>();
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Assert.True(SetThreadDesktop(CreateDesktop("EveryPlayerFollowTest", IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero)));
                IntPtr Make(int left) => CreateWindowEx(0, "Static", null, Popup | Visible, left, 700, 100, 48,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                var taskbar = Make(0);
                var bar = Make(200);
                using var follower = new WindowFollower(bar, taskbar);
                for (var step = 1; step <= 12; step++)
                {
                    Native.SetWindowPos(taskbar, IntPtr.Zero, 0, 700 + step * 4, 0, 0,
                        Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                    var frame = new DispatcherFrame();
                    var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Background,
                        (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
                    Dispatcher.PushFrame(frame);
                    timer.Stop();
                    Native.GetWindowRect(taskbar, out var a);
                    Native.GetWindowRect(bar, out var b);
                    Assert.Equal(700 + step * 4, a.Top);
                    Assert.Equal(200, b.Left);
                    gaps.Add(a.Top - b.Top);
                }

                DestroyWindow(bar);
                DestroyWindow(taskbar);
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        thread.Start();
        thread.Join();

        Assert.Null(error);
        Assert.Equal(Enumerable.Repeat(0, 12), gaps); // level again within one frame, at every step
    }

    [Fact]
    public void Only_a_window_that_fills_the_screen_makes_the_bar_step_aside()
    {
        var results = new Dictionary<string, bool>();
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var desktop = CreateDesktop("EveryPlayerFullScreenTest", IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
            try
            {
                Assert.True(SetThreadDesktop(desktop));
                var taskbar = IntPtr.Zero;
                var screen = Native.MonitorFromWindow(IntPtr.Zero, 1);
                var info = Native.MONITORINFO.Create();
                Assert.True(Native.GetMonitorInfo(screen, ref info));
                var m = info.Monitor;

                bool Check(uint style, uint exStyle, int less = 0, int show = 0)
                {
                    var window = CreateWindowEx(exStyle, "Static", null, style, m.Left, m.Top, m.Width, m.Height - less,
                        IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    Assert.NotEqual(IntPtr.Zero, window);
                    if (show != 0)
                    {
                        ShowWindow(window, show);
                    }

                    var fills = FullScreen.Fills(window, screen, taskbar);
                    DestroyWindow(window);
                    return fills;
                }

                results["full"] = Check(Popup | Visible, 0);
                results["hidden"] = Check(Popup, 0);
                results["above the taskbar"] = Check(Popup | Visible, 0, less: 48);
                results["maximized"] = Check(Overlapped | Visible, 0, show: 3);
                results["minimized"] = Check(Popup | Visible, 0, show: 6);
                results["overlay"] = Check(Popup | Visible, Native.WS_EX_TOOLWINDOW);
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        thread.Start();
        thread.Join();

        Assert.Null(error);
        Assert.Equal(["full"], results.Where(r => r.Value).Select(r => r.Key));
        Assert.Equal(6, results.Count);
    }
}
