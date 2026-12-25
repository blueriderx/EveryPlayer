using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EveryPlayer.Core;
using EveryPlayer.Interop;

namespace EveryPlayer;

/// <summary>
/// The mini player that sits on the taskbar. It is a separate borderless window owned by the taskbar window. The
/// taskbar climbs over the bar whenever it is activated, so the bar watches for that and goes back on top. Behind a
/// full-screen app the taskbar gives up being topmost but the bar would not, so the bar hides for that time. It never takes keyboard focus, so using it does
/// not pull you out of the app you are working in.
/// </summary>
public partial class BarWindow : Window
{
    private (bool Light, CoverColors? Colors)? _paintedWith;
    private const double DragThresholdDip = 5;
    private const double VolumeStep = 0.05;

    private readonly App _app;
    private readonly DispatcherTimer _noticeTimer;
    private readonly Native.WinEventProc _foregroundChanged; // held here: Windows keeps only a raw pointer to it
    private IntPtr _hwnd;
    private IntPtr _taskbar;
    private readonly FullScreen _fullScreen = new();
    private IntPtr _foregroundHook;
    private WindowFollower? _follower;
    private string? _notice;

    private bool _compact;
    private bool _pressed;
    private bool _dragging;
    private Native.POINT _pressPoint;
    private Native.RECT _pressRect;

    internal BarWindow(App app)
    {
        _app = app;
        InitializeComponent();
        _foregroundChanged = (_, _, _, _, _, _, _) => KeepInPlace();

        _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        _noticeTimer.Tick += (_, _) =>
        {
            ClearNotice();
        };

        _app.StateChanged += UpdateState;
        _app.Tick += UpdateProgress;
        _app.Notice += ShowNotice;
        Closed += (_, _) =>
        {
            if (_foregroundHook != IntPtr.Zero)
            {
                Native.UnhookWinEvent(_foregroundHook);
                _foregroundHook = IntPtr.Zero;
            }

            _follower?.Dispose();
            _noticeTimer.Stop();
            _app.StateChanged -= UpdateState;
            _app.Tick -= UpdateProgress;
            _app.Notice -= ShowNotice;
        };

        MouseWheel += OnMouseWheel;
        MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            _app.ShowMenu();
        };
        MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                e.Handled = true;
                _app.Player.TogglePlayPause();
            }
        };
        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        Drop += OnDrop;
        ProgressRail.SizeChanged += (_, _) => UpdateProgress();
        TitleRoom.SizeChanged += (_, _) => UpdateFlow();
    }

    internal bool IsDragging => _dragging;

    /// <summary>Where the native window currently is, in pixels (empty before it is shown).</summary>
    internal Native.RECT CurrentBounds =>
        _hwnd != IntPtr.Zero && Native.GetWindowRect(_hwnd, out var rect) ? rect : default;

    /// <summary>Creates the native window owned by the taskbar and shows it at the given pixel rectangle.</summary>
    internal void ShowOwnedBy(IntPtr taskbar, Native.RECT rect)
    {
        var helper = new WindowInteropHelper(this);
        _hwnd = helper.EnsureHandle();
        helper.Owner = taskbar;
        _taskbar = taskbar;
        Native.AddExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        ApplyBounds(rect);
        Show();
        ApplyBounds(rect);
        UpdateState();

        _foregroundHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _foregroundChanged, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
        _follower = new WindowFollower(_hwnd, taskbar);
        KeepInPlace();
    }

    /// <summary>Makes way for a full-screen app, and otherwise keeps the bar in front of the taskbar.</summary>
    internal void KeepInPlace()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        var visibility = _fullScreen.Covers(_taskbar) ? Visibility.Hidden : Visibility.Visible;
        if (Visibility != visibility)
        {
            Visibility = visibility;
        }

        if (visibility == Visibility.Visible)
        {
            EnsureAboveTaskbar();
        }
    }

    /// <summary>
    /// Puts the bar back directly above the taskbar when the taskbar has climbed over it. Not higher than that,
    /// so menus and previews of the taskbar still open in front of the bar.
    /// </summary>
    private void EnsureAboveTaskbar()
    {
        if ((Native.GetWindowLong(_taskbar, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) == 0
            || !IsBelowTaskbar())
        {
            return;
        }

        var above = Native.GetWindow(_taskbar, Native.GW_HWNDPREV);
        if (above != IntPtr.Zero)
        {
            PlaceBehind(above);
        }

        if (above == IntPtr.Zero || IsBelowTaskbar())
        {
            PlaceBehind(Native.HWND_TOPMOST);
        }
    }

    private void PlaceBehind(IntPtr window) =>
        Native.SetWindowPos(_hwnd, window, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);

    private bool IsBelowTaskbar()
    {
        // The order can change while it is being walked, so the number of steps is limited.
        var window = _hwnd;
        for (var i = 0; i < 2000; i++)
        {
            window = Native.GetWindow(window, Native.GW_HWNDPREV);
            if (window == IntPtr.Zero)
            {
                return false;
            }

            if (window == _taskbar)
            {
                return true;
            }
        }

        return false;
    }

    internal void ApplyBounds(Native.RECT rect)
    {
        if (_hwnd != IntPtr.Zero)
        {
            Native.SetWindowPos(_hwnd, IntPtr.Zero, rect.Left, rect.Top, rect.Width, rect.Height,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(Native.MA_NOACTIVATE);
        }

        return IntPtr.Zero;
    }

    internal void UpdateState()
    {
        var player = _app.Player;
        var track = player.Current;
        Arrange(_app.Settings.BarCompact);

        if (track is null)
        {
            TitleText.Text = S.AppName;
            SubText.Text = _notice ?? S.BarEmpty;
            InfoArea.ToolTip = null;
        }
        else
        {
            TitleText.Text = track.DisplayTitle;
            SubText.Text = _notice ?? Subtitle(track);
            InfoArea.ToolTip = Describe(track);
        }

        if (_compact && _notice is not null)
        {
            TitleText.Text = _notice; // there is no second line for it
        }

        UpdateFlow();
        var playing = player.IsPlaying;
        PlayButton.Content = playing ? "\uF8AE" : "\uF5B0";
        PlayButton.ToolTip = playing ? S.Pause : S.Play;

        PlayModeButtons.Update(ShuffleButton, RepeatButton, player.Playlist);
        CoverHost.Background = _app.Art;
        Effects.Set(_app.Settings.CoverEffect, _app.Player.IsPlaying, _app.Art);
        CoverHost.Visibility = _app.Art is null ? Visibility.Collapsed : Visibility.Visible;
        var colors = (Theme.IsLight, _app.Settings.CoverColors ? _app.Palette : null);
        if (colors != _paintedWith)
        {
            _paintedWith = colors;
            Theme.Paint(Resources, colors.Item2);
        }

        UpdateProgress();
    }

    /// <summary>
    /// The large bar has the buttons beside the titles. The small one, half as wide, has the title with the progress in
    /// the upper half and the buttons in the lower one, both beside the cover.
    /// </summary>
    private void Arrange(bool compact)
    {
        if (compact == _compact)
        {
            return;
        }

        _compact = compact;
        CoverPart.Width = CoverPart.Height = compact ? 30 : 32;
        Grid.SetColumnSpan(InfoArea, compact ? 2 : 1);
        TextPart.VerticalAlignment = compact ? VerticalAlignment.Top : VerticalAlignment.Center;
        TextPart.Margin = compact ? new Thickness(9, 8, 8, 0) : new Thickness(8, 0, 6, 0);
        TitleText.FontSize = compact ? 9 : 12;
        ShuffleButton.Visibility = RepeatButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible; // both are in the player
        OpenButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        SubText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ProgressRail.Margin = new Thickness(0, 3, 0, 0);

        Grid.SetColumn(ButtonPart, compact ? 0 : 1);
        Grid.SetColumnSpan(ButtonPart, compact ? 2 : 1);
        ButtonPart.VerticalAlignment = compact ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        ButtonPart.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        ButtonPart.Margin = compact ? new Thickness(CoverPart.Width + 2, 0, 0, 4) : default;
        foreach (var (button, width, size) in new[] { (ShuffleButton, 26, 12), (PrevButton, 28, 14), (PlayButton, 28, 16), (NextButton, 28, 14), (RepeatButton, 26, 12), (OpenButton, 26, 12) })
        {
            button.Width = compact ? 26 : width;
            button.Height = compact ? 20 : 32;
            button.FontSize = compact ? (ReferenceEquals(button, PlayButton) ? 11.5 : 9) : size;
        }
    }

    private static string Subtitle(Track track)
    {
        if (track.Failed)
        {
            return S.Unplayable;
        }

        if (track.Artist.Length > 0)
        {
            return track.Artist;
        }

        return track.Album.Length > 0 ? track.Album : track.IsWeb ? track.Format : System.IO.Path.GetFileName(track.Path);
    }

    private static string Describe(Track track)
    {
        var lines = new List<string> { track.DisplayTitle };
        if (track.Artist.Length > 0)
        {
            lines.Add(track.Artist);
        }

        if (track.Album.Length > 0)
        {
            lines.Add(track.Album);
        }

        lines.Add(S.BarHelp);
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>How far the title has to move to show its end; zero when it does not move.</summary>
    internal double Flow { get; private set; }

    /// <summary>
    /// A title that does not fit moves to its end while the music plays, if the user wants that, and is shortened
    /// otherwise.
    /// </summary>
    private void UpdateFlow()
    {
        const double PixelsPerSecond = 28;
        var room = TitleRoom.ActualWidth;
        var flow = 0.0;
        if (_app.Settings.BarFlowingTitle && _app.Player.IsPlaying && room > 0)
        {
            TitleText.MaxWidth = double.PositiveInfinity;
            TitleText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            flow = Math.Ceiling(Math.Max(0, TitleText.DesiredSize.Width - room));
        }

        TitleText.MaxWidth = flow > 0 || room <= 0 ? double.PositiveInfinity : room;
        if (flow == Flow)
        {
            return; // already on its way
        }

        Flow = flow;
        if (flow == 0)
        {
            TitleShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            return;
        }

        var there = TimeSpan.FromSeconds(2 + flow / PixelsPerSecond);
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = there + TimeSpan.FromSeconds(2),
            RepeatBehavior = RepeatBehavior.Forever,
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(0, TimeSpan.Zero),
                new DiscreteDoubleKeyFrame(0, TimeSpan.FromSeconds(2)),
                new LinearDoubleKeyFrame(-flow, there),
            },
        };
        Timeline.SetDesiredFrameRate(animation, 30);
        TitleShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, animation);
    }

    private void UpdateProgress()
    {
        var player = _app.Player;
        var duration = player.Duration.TotalSeconds;
        var ratio = duration > 0 ? Math.Clamp(player.Position.TotalSeconds / duration, 0, 1) : 0;
        ProgressFill.Width = Math.Max(0, ProgressRail.ActualWidth * ratio);
    }

    internal void ClearNotice()
    {
        _noticeTimer.Stop();
        _notice = null;
        UpdateState();
    }

    private void ShowNotice(string text)
    {
        _notice = text;
        _noticeTimer.Stop();
        _noticeTimer.Start();
        UpdateState();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var player = _app.Player;
        var volume = Math.Clamp(Math.Round((player.Volume + Math.Sign(e.Delta) * VolumeStep) / VolumeStep) * VolumeStep, 0, 1);
        player.Volume = volume;
        ShowNotice(S.Volume(volume));
        e.Handled = true;
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => _app.Player.Previous();

    private void Play_Click(object sender, RoutedEventArgs e) => _app.Player.TogglePlayPause();

    private void Next_Click(object sender, RoutedEventArgs e) => _app.Player.Next();

    private void Open_Click(object sender, RoutedEventArgs e) => _app.OpenFiles();

    private void Shuffle_Click(object sender, RoutedEventArgs e) => _app.ToggleShuffle();

    private void Repeat_Click(object sender, RoutedEventArgs e) => _app.NextRepeat();

    private void Info_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!Native.GetCursorPos(out _pressPoint) || !Native.GetWindowRect(_hwnd, out _pressRect))
        {
            return;
        }

        _pressed = true;
        _dragging = false;
        InfoArea.CaptureMouse();
        e.Handled = true;
    }

    private void Info_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || !Native.GetCursorPos(out var now))
        {
            return;
        }

        var dx = now.X - _pressPoint.X;
        if (!_dragging)
        {
            var scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            if (Math.Abs(dx) < DragThresholdDip * scale)
            {
                return;
            }

            _dragging = true;
            Cursor = Cursors.SizeWE;
        }

        var (min, max) = _app.BarRange(_pressRect.Width);
        var left = Math.Clamp(_pressRect.Left + dx, min, max);
        Native.SetWindowPos(_hwnd, IntPtr.Zero, left, _pressRect.Top, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    private void Info_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed)
        {
            return;
        }

        var wasDragging = _dragging;
        EndPress();
        e.Handled = true;

        if (wasDragging)
        {
            if (Native.GetWindowRect(_hwnd, out var rect))
            {
                _app.BarDragged(rect);
            }
        }
        else
        {
            _app.TogglePlayer();
        }
    }

    private void Info_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_pressed)
        {
            // Capture was taken away mid-drag: keep wherever the bar ended up.
            var wasDragging = _dragging;
            EndPress();
            if (wasDragging && Native.GetWindowRect(_hwnd, out var rect))
            {
                _app.BarDragged(rect);
            }
        }
    }

    private void EndPress()
    {
        _pressed = false;
        _dragging = false;
        Cursor = null;
        if (InfoArea.IsMouseCaptured)
        {
            InfoArea.ReleaseMouseCapture();
        }
    }

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            _app.AddPaths(paths);
        }

        e.Handled = true;
    }
}
