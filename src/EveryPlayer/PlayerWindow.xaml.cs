using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using EveryPlayer.Core;
using EveryPlayer.Interop;

namespace EveryPlayer;

internal enum PlayerPage
{
    Tracks,
    Folders,
    Lyrics,
    Streaming,
}

/// <summary>
/// The player itself: one ordinary window of any size. A narrow one stacks its parts, a wide one puts the lists beside
/// what is playing. Closing or minimising it puts it away in the tray, and the music goes on.
/// </summary>
public sealed partial class PlayerWindow : Window
{
    private const double EdgeMargin = 12;
    private const double DefaultWidth = 400;
    private const double DefaultHeight = 680;
    private const double WideFrom = 760; // from this width on the parts are side by side
    private static readonly TimeSpan ToggleGuard = TimeSpan.FromMilliseconds(350);

    private readonly App _app;
    private static readonly TimeSpan LyricsScrollPause = TimeSpan.FromSeconds(4);

    private Lyrics? _lyrics;
    private List<LyricRow> _lyricRows = [];
    private Track? _lyricsTrack;
    private bool _lyricsLoaded;
    private int _lyricIndex = -1;
    private DateTime _lyricsScrolledAt = DateTime.MinValue;
    private WindowState _stateBeforeImmersive;
    private readonly TrackDrag _drag;
    private SettingsView _settingsView;
    private EqualizerView _equalizerView;
    private TagView _tagView;
    private LicenseView _licenseView;
    private readonly VideoView? _video;
    private PlayerPage _page;
    private bool _wide;
    private bool _immersive;
    private bool _hasVideo;
    private bool _placed;
    private Point _lastPointer;
    private DateTime _pointerMovedAt = DateTime.MaxValue;
    private CancellationTokenSource? _stationSearch;
    private bool _stationsLoaded;
    private object? _paintedWith;
    private bool _seeking;
    private bool _updating;
    private bool _appliedDark;
    private bool _themeApplied;
    private bool _summaryQueued;
    private DateTime _deactivatedAt = DateTime.MinValue;

    internal PlayerWindow(App app)
    {
        _app = app;
        InitializeComponent();

        TrackList.ContextMenuOpening += (_, e) => e.Handled = TrackList.SelectedItem is null;
        Player.MetadataLoaded += (_, _) => QueueSummary();
        Player.VolumeChanged += (_, _) => UpdateVolume();
        _app.StateChanged += UpdateState;
        _app.Tick += UpdateProgress;

        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        Drop += OnDrop;
        PreviewKeyDown += OnPreviewKeyDown;

        PreviewMouseMove += OnPointerMoved;
        StateChanged += (_, _) => UpdateFrame();
        StateChanged += (_, _) => _app.WindowMoved();
        LocationChanged += (_, _) => _app.WindowMoved();
        SizeChanged += (_, _) => _app.WindowMoved();
        Root.SizeChanged += (_, e) =>
        {
            Arrange(e.NewSize.Width >= WideFrom);
            FitArt();
        };
        _drag = new TrackDrag(TrackList, ListPanel)
        {
            CanMove = () => CanReorder,
            Dropped = MoveTracks,
            DoubleClicked = PlayShown,
        };
        InitFolders();
        InitLists();
        _app.ShownChanged += AttachList;
        SeekSlider.SizeChanged += (_, _) => PlaceLoopMarks();
        CreateViews();
        SettingsHost.Content = _settingsView;
        if (app.Video is { } source)
        {
            _video = new VideoView(source);
        }

        ShowPage(app.Settings.ShowLyrics ? PlayerPage.Lyrics : app.Settings.ShowFolderTab ? PlayerPage.Folders : PlayerPage.Tracks);
        TabRow.SizeChanged += (_, _) => FitVolume();
        foreach (var button in ((Panel)SettingsButton.Parent).Children.OfType<Button>().Append(MenuButton))
        {
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        }

        Arrange(false, always: true);
        UpdateState();
        UpdateVolume();
        UpdateSummary();
    }

    /// <summary>
    /// Whether the user has the window before them. A click on the tray icon takes the focus away just before it arrives,
    /// so a moment ago counts too.
    /// </summary>
    internal bool IsInFront => IsVisible && WindowState != WindowState.Minimized
        && (IsActive || DateTime.UtcNow - _deactivatedAt < ToggleGuard);

    internal TrackDrag Drag => _drag;

    internal VideoView? VideoSurface => _video;

    private PlayerController Player => _app.Player;

    /// <summary>
    /// Shows the player where and as large as it was last time. The first time it opens above the taskbar, centred on
    /// <paramref name="centerX"/> (device-independent pixels).
    /// </summary>
    internal void ShowPlayer(double centerX, double taskbarTop)
    {
        if (!_placed)
        {
            _placed = true;
            Place(centerX, taskbarTop);
        }
        else if (!IsVisible && WindowState == WindowState.Normal)
        {
            (Left, Top) = KeepInView(new Rect(Left, Top, Width, Height), SystemParameters.WorkArea, Screens); // a screen may be gone
        }

        var wasVisible = IsVisible;
        ApplyWindowTheme();
        if (!wasVisible)
        {
            SearchBox.Clear();
        }

        UpdateState();
        UpdateVolume();
        UpdateSummary();
        Show();
        UpdateProgress(); // it does nothing while the window is hidden
        if (WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(this); // back to normal or maximised, whichever it was
        }

        Activate();
        if (wasVisible)
        {
            return;
        }

        if (Player.Current is { } current)
        {
            ActiveList.ScrollIntoView(current);
        }

        ActiveList.Focus();
        if (SystemParameters.ClientAreaAnimation)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(180);
            Body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        }
    }

    private static Rect Screens => new(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
        SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

    private void Place(double centerX, double taskbarTop)
    {
        var area = SystemParameters.WorkArea;
        if (_app.Settings.Window is { } saved)
        {
            Width = Math.Clamp(saved.Width, MinWidth, Math.Max(MinWidth, Screens.Width));
            Height = Math.Clamp(saved.Height, MinHeight, Math.Max(MinHeight, Screens.Height));
            (Left, Top) = KeepInView(new Rect(saved.Left, saved.Top, Width, Height), area, Screens);
            WindowState = saved.Maximized ? WindowState.Maximized : WindowState.Normal;
            return;
        }

        var bottom = Math.Min(area.Bottom, taskbarTop);
        Width = DefaultWidth;
        Height = Math.Min(DefaultHeight, Math.Max(MinHeight, bottom - area.Top - 2 * EdgeMargin));
        Left = Math.Clamp(centerX - Width / 2, area.Left + EdgeMargin, Math.Max(area.Left + EdgeMargin, area.Right - Width - EdgeMargin));
        Top = Math.Max(area.Top + EdgeMargin, bottom - Height - EdgeMargin);
    }

    /// <summary>Back to the size and place of the first time.</summary>
    internal void ResetPlace(double centerX, double taskbarTop)
    {
        SetImmersive(false);
        WindowState = WindowState.Normal;
        Place(centerX, taskbarTop);
    }

    /// <summary>
    /// Leaves the window where the user put it as long as its title bar can be reached; otherwise (a screen has been
    /// unplugged) it moves onto the main screen.
    /// </summary>
    internal static (double Left, double Top) KeepInView(Rect window, Rect workArea, Rect screens)
    {
        if (screens.Contains(new Point(window.Left + window.Width / 2, window.Top + 20)))
        {
            return (window.Left, window.Top);
        }

        return (Math.Clamp(window.Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - window.Width)),
            Math.Clamp(window.Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - window.Height)));
    }

    /// <summary>Where the window is, to open it there next time; null while that is not known.</summary>
    internal SavedWindow? CurrentPlace()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!_placed || _immersive || bounds.IsEmpty || !double.IsFinite(bounds.Left + bounds.Top + bounds.Width + bounds.Height))
        {
            return null;
        }

        return new SavedWindow
        {
            Left = Math.Round(bounds.Left, 1), Top = Math.Round(bounds.Top, 1),
            Width = Math.Round(bounds.Width, 1), Height = Math.Round(bounds.Height, 1),
            Maximized = WindowState == WindowState.Maximized,
        };
    }

    /// <summary>Puts the player away; it goes on playing. Only YouTube may not play unseen, so that is paused.</summary>
    internal void HidePlayer()
    {
        if (!IsVisible)
        {
            return;
        }

        _drag.Cancel();
        SetImmersive(false);
        if (Player is { IsPlaying: true, Current.IsYouTube: true })
        {
            Player.TogglePlayPause();
        }

        Hide();
    }

    // ---- the arrangement ------------------------------------------------------------------------------

    /// <summary>Puts the parts in their places: one below the other, or side by side when the window is wide.</summary>
    private void Arrange(bool wide, bool always = false)
    {
        if (wide == _wide && !always)
        {
            return;
        }

        _wide = wide;

        // What is playing: above the lists, or to the left of them.
        LeftColumn.Width = new GridLength(wide ? 10 : 1, GridUnitType.Star);
        RightColumn.Width = wide ? new GridLength(11, GridUnitType.Star) : new GridLength(0);
        RightColumn.MaxWidth = wide ? 860 : double.PositiveInfinity;
        Grid.SetRowSpan(NowPanel, wide ? 2 : 1);
        Grid.SetRow(SidePanel, wide ? 1 : 2);
        Grid.SetRowSpan(SidePanel, wide ? 2 : 1);
        Grid.SetColumn(SidePanel, wide ? 1 : 0);
        Grid.SetColumn(SettingsHost, wide ? 1 : 0);
        HeroRow.Height = wide ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        SeekRow.MaxWidth = wide ? 620 : double.PositiveInfinity;
        TransportRow.MaxWidth = wide ? 620 : double.PositiveInfinity;
        TransportRow.Margin = new Thickness(0, 5, 0, wide ? 18 : 12);

        // The volume has its place next to the big buttons when there is room.
        ((Panel)VolumeBox.Parent).Children.Remove(VolumeBox);
        (wide ? TransportRow : TabRow).Children.Add(VolumeBox);
        VolumeSlider.Width = 92;
        FitVolume();
        LyricsList.FontSize = wide ? 21 : 15;

        ArrangeHero();
        UpdateFrame();
        if (!_immersive)
        {
            ShowSettings(SettingsHost.Visibility == Visibility.Visible);
        }
    }

    /// <summary>In a narrow window the volume gets what the tabs leave.</summary>
    private void FitVolume()
    {
        if (!_wide && TabRow.ActualWidth > 0)
        {
            VolumeSlider.Width = Math.Clamp(TabRow.ActualWidth - TabRail.ActualWidth - MuteButton.ActualWidth - 10, 30, 76);
        }
    }

    /// <summary>Cover beside the titles in a narrow window; above them in a wide one, and always for a video.</summary>
    private void ArrangeHero()
    {
        var stacked = _wide || _hasVideo;
        Grid.SetColumn(Titles, stacked ? 0 : 1);
        Grid.SetColumnSpan(Titles, stacked ? 2 : 1);
        Grid.SetRow(Titles, stacked ? 1 : 0);
        foreach (var part in new FrameworkElement[] { TitleEffects, TitleEffectButton })
        {
            Grid.SetColumn(part, Grid.GetColumn(Titles));
            Grid.SetColumnSpan(part, Grid.GetColumnSpan(Titles));
            Grid.SetRow(part, Grid.GetRow(Titles));
        }

        Grid.SetColumnSpan(ArtBox, stacked ? 2 : 1);
        Hero.VerticalAlignment = _wide ? VerticalAlignment.Center : VerticalAlignment.Top;
        var align = _wide ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        FormatChip.HorizontalAlignment = align;
        FormatChip.Visibility = _hasVideo && !_wide ? Visibility.Collapsed : Visibility.Visible;
        foreach (var text in new[] { TitleText, ArtistText, AlbumText })
        {
            text.TextAlignment = _wide ? TextAlignment.Center : TextAlignment.Left;
        }

        TitleText.FontSize = _wide ? 28 : _hasVideo ? 15 : 18;
        TitleText.MaxHeight = _wide ? 78 : _hasVideo ? 21 : 50;
        ArtistText.FontSize = _wide ? 16 : 13;
        AlbumText.FontSize = _wide ? 14 : 12;
        AlbumText.MaxHeight = _hasVideo && !_wide ? 0 : double.PositiveInfinity;
        Titles.Margin = _immersive ? default : _wide ? new Thickness(12, 22, 12, 0) : stacked ? new Thickness(0, 10, 0, 0) : new Thickness(16, 0, 0, 0);
        TitleEffects.Margin = TitleEffectButton.Margin = Titles.Margin;
        Stage.Visibility = _hasVideo ? Visibility.Visible : Visibility.Collapsed;
        CoverHost.Visibility = _hasVideo ? Visibility.Collapsed : Visibility.Visible;
        CoverShadow.Visibility = _immersive ? Visibility.Collapsed : Visibility.Visible;
        FitArt();
    }

    /// <summary>As large as the space allows: a square for the cover, 16:9 for a video.</summary>
    private void FitArt()
    {
        // Beside the big buttons there is not always room for the slider; the wheel over the speaker still works.
        VolumeSlider.Visibility = _wide && NowPanel.ActualWidth < 560 ? Visibility.Collapsed : Visibility.Visible;
        if (!_wide && !_hasVideo)
        {
            (ArtBox.Width, ArtBox.Height) = (116, 116);
            CoverNote.FontSize = 46;
            return;
        }

        var width = NowPanel.ActualWidth > 0 ? NowPanel.ActualWidth : DefaultWidth - 32;
        double height;
        if (_immersive)
        {
            (ArtBox.Width, ArtBox.Height) = (Math.Max(1, NowPanel.ActualWidth), Math.Max(1, NowPanel.ActualHeight));
        }
        else if (!_wide)
        {
            // In a low window the list needs its share too.
            height = Math.Min(width * 9 / 16, Math.Max(110, Root.ActualHeight - 430));
            (ArtBox.Width, ArtBox.Height) = (Math.Round(height * 16 / 9), Math.Round(height));
        }
        else
        {
            // What the titles, the seek bar and the buttons need below it.
            const double below = 300;
            height = Math.Max(120, NowPanel.ActualHeight - below);
            width = Math.Max(120, width - 24);
            var side = Math.Min(Math.Min(width * 0.86, height), 560);
            (ArtBox.Width, ArtBox.Height) = _hasVideo
                ? (Math.Min(width, height * 16 / 9), Math.Min(width * 9 / 16, height))
                : (side, side);
        }

        CoverNote.FontSize = ArtBox.Height * 0.36;
        _video?.SetArea(new Size(ArtBox.Width, ArtBox.Height));
    }

    private void NowPanel_SizeChanged(object sender, SizeChangedEventArgs e) => FitArt();

    /// <summary>
    /// Windows moves the edges of a maximised window off the screen, so the content has to stay clear of them.
    /// </summary>
    private void UpdateFrame()
    {
        var edge = _wide && !_immersive && WindowState == WindowState.Maximized ? 7 : 0;
        Root.Margin = new Thickness(edge);
        Body.Margin = _immersive ? default : _wide ? new Thickness(24, 6, 24, 20) : new Thickness(16, 8, 16, 14);
        SidePanel.Margin = SettingsHost.Margin = _wide ? new Thickness(28, 0, 0, 0) : default;
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = WindowState == WindowState.Maximized ? S.Restore : S.Maximize;
    }

    /// <summary>A video on the whole screen, without anything around it (F11, a double click, or YouTube's own button).</summary>
    internal void SetImmersive(bool on)
    {
        if (on == _immersive || (on && !_hasVideo))
        {
            return;
        }

        if (on)
        {
            _stateBeforeImmersive = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        }

        _immersive = on;
        var parts = on ? Visibility.Collapsed : Visibility.Visible;
        HeaderRow.Visibility = SidePanel.Visibility = SeekRow.Visibility = TransportRow.Visibility = Titles.Visibility = parts;
        SettingsHost.Visibility = Visibility.Collapsed;
        Grid.SetColumnSpan(NowPanel, on ? 2 : 1);
        Topmost = on;

        // Without a border Windows lets a maximised window cover the taskbar as well.
        WindowState = WindowState.Normal;
        WindowStyle = on ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = on ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowState = on ? WindowState.Maximized : _stateBeforeImmersive;
        _pointerMovedAt = on ? DateTime.UtcNow : DateTime.MaxValue;
        Cursor = null;
        ArrangeHero();
        UpdateFrame();
        if (!on)
        {
            ShowSettings(false);
        }
    }

    private void OnPointerMoved(object sender, MouseEventArgs e)
    {
        var now = e.GetPosition(this);
        if (_immersive && now != _lastPointer)
        {
            _lastPointer = now;
            _pointerMovedAt = DateTime.UtcNow;
            Cursor = null;
        }
    }

    private void Stage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            SetImmersive(!_immersive);
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => HidePlayer();

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximized();

    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => HidePlayer();

    private void Settings_Click(object sender, RoutedEventArgs e) => Toggle(_settingsView);

    private void Equalizer_Click(object sender, RoutedEventArgs e) => Toggle(_equalizerView);

    private void Menu_Click(object sender, RoutedEventArgs e) => _app.ShowMenu();

    private void TitleEffect_Click(object sender, RoutedEventArgs e) => _app.NextTitleEffect();

    private void Cover_Click(object sender, MouseButtonEventArgs e) => _app.SetCoverEffect((CoverEffect)(((int)_app.Settings.CoverEffect + 1) % Enum.GetValues<CoverEffect>().Length));

    /// <summary>The settings and the equalizer share a place: a press on the button of the one that is open closes it.</summary>
    private void Toggle(UserControl view)
    {
        var show = SettingsHost.Visibility != Visibility.Visible || !ReferenceEquals(SettingsHost.Content, view);
        SettingsHost.Content = view;
        ShowSettings(show);
    }

    internal void OpenSettings()
    {
        SettingsHost.Content = _settingsView;
        ShowSettings(true);
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_settingsView), nameof(_equalizerView), nameof(_tagView), nameof(_licenseView))]
    private void CreateViews()
    {
        _settingsView = new SettingsView(_app);
        _settingsView.Closed += () => ShowSettings(false);
        _settingsView.LicensesWanted += OpenLicenses;
        _equalizerView = new EqualizerView(_app);
        _equalizerView.Closed += () => ShowSettings(false);
        _tagView = new TagView(_app);
        _tagView.Closed += () => ShowSettings(false);
        _licenseView = new LicenseView();
        _licenseView.Closed += OpenSettings;
        CreateMenus();
    }

    /// <summary>What was built in the old language is built again. The texts in XAML have changed by themselves.</summary>
    internal void Retranslate()
    {
        var old = _settingsView;
        var isSettings = ReferenceEquals(SettingsHost.Content, old);
        old.Detach();
        CreateViews();
        if (isSettings)
        {
            _settingsView.Viewer.ScrollToVerticalOffset(old.Viewer.VerticalOffset);
        }
        else
        {
            ShowSettings(false); // the equalizer or the tags
        }

        SettingsHost.Content = _settingsView;
        foreach (var row in _folders)
        {
            row.Retranslate();
        }

        FillFiles();
        UpdateFrame();
        UpdateVolume();
        UpdateState();
        UpdateSummary();
        if (_stationsLoaded && StreamBox.Text.Trim().Length == 0)
        {
            StreamTitle.Text = S.PopularStations;
        }

        if (SettingsHost.Visibility == Visibility.Visible)
        {
            ShowSettings(true);
        }
    }

    internal void OpenEqualizer()
    {
        SettingsHost.Content = _equalizerView;
        ShowSettings(true);
    }

    internal void OpenLicenses()
    {
        _licenseView.Open();
        SettingsHost.Content = _licenseView;
        ShowSettings(true);
    }

    internal void OpenTags(IReadOnlyList<Track> tracks)
    {
        _tagView.Edit(tracks);
        SettingsHost.Content = _tagView;
        ShowSettings(true);
    }

    /// <summary>The covers in the rows may have changed.</summary>
    internal void RefreshRows()
    {
        _view.Refresh();
        FileList.Items.Refresh();
    }

    internal void RefreshEqualizer() => _equalizerView.Refresh();

    /// <summary>The settings take the place of the lists, and in a narrow window of everything below the title bar.</summary>
    internal void ShowSettings(bool show)
    {
        var overAll = show && !_wide && !_hasVideo; // a video is not covered
        Grid.SetRow(SettingsHost, _wide || overAll ? 1 : 2);
        Grid.SetRowSpan(SettingsHost, _wide || overAll ? 2 : 1);
        SettingsHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        NowPanel.Visibility = overAll ? Visibility.Collapsed : Visibility.Visible;
        SidePanel.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        SettingsButton.Tag = show && ReferenceEquals(SettingsHost.Content, _settingsView) ? "True" : null;
        EqualizerButton.Tag = _app.Settings.EqualizerOn || (show && ReferenceEquals(SettingsHost.Content, _equalizerView)) ? "True" : null;
        if (show)
        {
            _settingsView.Refresh();
            _equalizerView.Refresh();
        }
    }

    /// <summary>Changes places between cover and video when that is what the current track has.</summary>
    private void UpdateStage()
    {
        var track = Player.Current;
        var hasVideo = track is not null && _app.HasVideo;
        UIElement? view = !hasVideo ? null : track!.IsYouTube ? _app.YouTubeView : _video;
        if (!ReferenceEquals(Stage.Child, view))
        {
            _video?.Clear();
            Stage.Child = view;
        }

        if (hasVideo == _hasVideo)
        {
            return;
        }

        if (!hasVideo)
        {
            SetImmersive(false);
        }

        _hasVideo = hasVideo;
        ArrangeHero();
        ShowSettings(SettingsHost.Visibility == Visibility.Visible);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)?.AddHook(OnMessage);
        var round = Native.DWMWCP_ROUND;
        _ = Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        ApplyWindowTheme();
    }

    /// <summary>However the window is minimised (its button, the taskbar, the keyboard), it goes to the tray.</summary>
    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == Native.WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == Native.SC_MINIMIZE)
        {
            handled = true;
            HidePlayer();
        }

        return IntPtr.Zero;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        _deactivatedAt = DateTime.UtcNow;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 only puts the window away; the app lives in the tray.
        if (!_app.IsExiting)
        {
            e.Cancel = true;
            HidePlayer();
        }

        base.OnClosing(e);
    }

    /// <summary>Tells the window frame (border, shadow) whether we are dark.</summary>
    private void ApplyWindowTheme()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var dark = !Theme.IsLight;
        if (hwnd == IntPtr.Zero || (_themeApplied && dark == _appliedDark))
        {
            return;
        }

        var value = dark ? 1 : 0;
        _ = Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
        _appliedDark = dark;
        _themeApplied = true;
    }

    internal void UpdateState()
    {
        var track = Player.Current;
        if (track is null)
        {
            TitleText.Text = S.AppName;
            ArtistText.Text = S.NothingToPlay;
            AlbumText.Text = "";
        }
        else
        {
            TitleText.Text = track.DisplayTitle;
            ArtistText.Text = track.Failed ? S.Unplayable : track.Artist;
            AlbumText.Text = track.Album;
        }

        ArtistText.Visibility = ArtistText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AlbumText.Visibility = AlbumText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var playing = Player.IsPlaying;
        Effects.Set(_app.Settings.CoverEffect, playing, _app.Art);
        var isPicture = _app.Settings.CoverEffect == CoverEffect.Cover && !_hasVideo;
        TitleEffects.Set(isPicture ? _app.Settings.TitleEffect : CoverEffect.Cover, playing, null);
        TitleEffectButton.Visibility = isPicture ? Visibility.Visible : Visibility.Collapsed;
        TitleEffectButton.ToolTip = S.TitleEffectNow(_app.Settings.TitleEffect);
        CoverNote.Opacity = _app.Settings.CoverEffect == CoverEffect.Cover ? 1 : 0; // it would only be in the way of the effect
        TrackList.Tag = FileList.Tag = playing; // the dancing bars in the list
        FormatText.Text = track?.Format ?? "";
        FormatChip.Opacity = FormatText.Text.Length > 0 ? 1 : 0;
        PlayButton.Content = playing ? "\uF8AE" : "\uF5B0";
        PlayButton.ToolTip = playing ? S.PauseKey : S.PlayKey;

        PlayModeButtons.Update(ShuffleButton, RepeatModeButton, Player.Playlist);
        UpdatePractice();
        UpdateHeart();
        UpdateLists();

        LoadLyrics();

        Paint();
        UpdateStage();
        UpdateProgress();
    }

    /// <summary>Shows the cover and lends its colours to the window.</summary>
    private void Paint()
    {
        var look = (_app.Art, Theme.IsLight, _app.Settings.CoverColors, _app.Palette);
        if (Equals(look, _paintedWith))
        {
            return;
        }

        _paintedWith = look;
        CoverNote.Visibility = _app.Cover is null ? Visibility.Visible : Visibility.Collapsed;
        if (_app.Art is { } art)
        {
            CoverHost.Background = art;
        }
        else
        {
            CoverHost.SetResourceReference(Border.BackgroundProperty, "Hover");
        }

        Theme.Paint(Resources, _app.Settings.CoverColors ? _app.Palette : null);
    }

    private void UpdateProgress()
    {
        if (_immersive && DateTime.UtcNow - _pointerMovedAt > TimeSpan.FromSeconds(2.5))
        {
            Cursor = Cursors.None;
        }

        if (!IsVisible)
        {
            return;
        }

        var duration = Player.Duration;
        var position = Player.Position;
        var live = Player.Current is { IsLive: true };
        DurationText.Text = live ? "LIVE" : TimeFormat.Short(duration);
        SeekSlider.IsEnabled = Player.Current is not null && duration > TimeSpan.Zero;

        if (_seeking)
        {
            return;
        }

        _updating = true;
        SeekSlider.Maximum = Math.Max(1, duration.TotalSeconds);
        SeekSlider.Value = Math.Min(position.TotalSeconds, SeekSlider.Maximum);
        _updating = false;
        PositionText.Text = TimeFormat.Short(position);
        HighlightLyric(position);
    }

    private void UpdateVolume()
    {
        _updating = true;
        VolumeSlider.Value = Math.Round(Player.Volume * 100);
        _updating = false;

        var silent = Player.IsMuted || Player.Volume <= 0;
        MuteButton.Content = silent ? "\uE74F" : "\uE767";
        MuteButton.ToolTip = Player.IsMuted ? S.Unmute : $"{S.Mute} ({S.Volume(Player.Volume)})";
    }

    /// <summary>Adding a folder raises one change per track; total them up once, afterwards.</summary>
    private void QueueSummary()
    {
        if (_summaryQueued)
        {
            return;
        }

        _summaryQueued = true;
        Dispatcher.BeginInvoke(UpdateSummary, System.Windows.Threading.DispatcherPriority.Background);
    }

    internal void UpdateSummary()
    {
        _summaryQueued = false;
        var tracks = Shown.Tracks;
        EmptyHint.Visibility = tracks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.IsEnabled = tracks.Count > 0;
        SearchRow.Visibility = tracks.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyText.Text = _app.Shown.Kind == ListKind.Favorites ? S.NoFavorites : S.DropHint;
        UpdateLists();
        UpdateHeart();
        SelectShownFolder();
        ArrangeLists();
        tracks = ActiveItems.Tracks;
        if (tracks.Count == 0)
        {
            SummaryText.Text = "";
            return;
        }

        var total = TimeSpan.Zero;
        foreach (var t in tracks)
        {
            total += t.Duration;
        }

        SummaryText.Text = total > TimeSpan.Zero
            ? $"{S.TrackCount(tracks.Count)} · {TimeFormat.Short(total)}"
            : S.TrackCount(tracks.Count);
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => Player.Previous();

    private void Play_Click(object sender, RoutedEventArgs e) => Player.TogglePlayPause();

    private void Next_Click(object sender, RoutedEventArgs e) => Player.Next();

    private void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        _app.ToggleShuffle();
    }

    private void Repeat_Click(object sender, RoutedEventArgs e)
    {
        _app.NextRepeat();
    }

    private void Mute_Click(object sender, RoutedEventArgs e) => Player.IsMuted = !Player.IsMuted;

    private void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating)
        {
            Player.Volume = e.NewValue / 100.0;
        }
    }

    private void Seek_PreviewMouseDown(object sender, MouseButtonEventArgs e) => _seeking = true;

    private void Seek_PreviewMouseUp(object sender, MouseButtonEventArgs e) => CommitSeek();

    private void Seek_LostMouseCapture(object sender, MouseEventArgs e) => CommitSeek();

    private void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_seeking && !_updating)
        {
            PositionText.Text = TimeFormat.Short(TimeSpan.FromSeconds(e.NewValue));
        }
    }

    private void CommitSeek()
    {
        if (!_seeking)
        {
            return;
        }

        _seeking = false;
        Player.Seek(TimeSpan.FromSeconds(SeekSlider.Value));
    }

    private void RowPlay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Track track })
        {
            if (track.IsCurrent)
            {
                Player.TogglePlayPause();
            }
            else
            {
                PlayShown(track);
            }
        }
    }

    private void MoveTracks(List<Track> tracks, int index)
    {
        if (Shown.MoveTo(tracks, index))
        {
            Reselect(tracks);
        }
    }

    /// <summary>Moving an item can drop it from the selection.</summary>
    private void Reselect(IReadOnlyList<Track> tracks)
    {
        TrackList.SelectedItems.Clear();
        foreach (var track in tracks)
        {
            TrackList.SelectedItems.Add(track);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_drag.IsDragging)
        {
            if (e.Key == Key.Escape)
            {
                _drag.Cancel();
            }

            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.F or Key.L)
        {
            ShowSettings(false);
            if (e.Key == Key.L)
            {
                ShowPage(_page == PlayerPage.Lyrics ? PlayerPage.Tracks : PlayerPage.Lyrics);
            }
            else
            {
                if (_page != PlayerPage.Folders)
                {
                    ShowPage(PlayerPage.Tracks);
                }

                var box = _page == PlayerPage.Folders ? FileSearch : SearchBox;
                box.Focus();
                box.SelectAll();
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.F11)
        {
            if (_hasVideo)
            {
                SetImmersive(!_immersive);
            }
            else
            {
                ToggleMaximized();
            }

            e.Handled = true;
            return;
        }

        if (SettingsHost.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                if (ReferenceEquals(SettingsHost.Content, _licenseView))
                {
                    OpenSettings(); // back to where it was opened
                }
                else
                {
                    ShowSettings(false);
                }

                e.Handled = true;
            }

            return; // the other keys belong to its controls
        }

        if (StreamBox.IsKeyboardFocusWithin || StationList.IsKeyboardFocusWithin)
        {
            if (e.Key == Key.Escape)
            {
                ShowPage(PlayerPage.Tracks);
                TrackList.Focus();
                e.Handled = true;
            }

            return;
        }

        if (e.OriginalSource is TextBox { DataContext: ListRow })
        {
            return; // a name is being typed
        }

        if (ListsList.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None && OnListsKey(e.Key))
        {
            e.Handled = true;
            return;
        }

        if (FolderList.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None && OnFolderKey(e.Key))
        {
            e.Handled = true;
            return;
        }

        if (SearchBox.IsKeyboardFocusWithin || FileSearch.IsKeyboardFocusWithin)
        {
            e.Handled = OnSearchKey(FileSearch.IsKeyboardFocusWithin ? FileSearch : SearchBox, e.Key);
            return;
        }

        // While Korean is being typed, the real key is in ImeProcessedKey.
        if (OnPracticeKey(e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key))
        {
            e.Handled = true;
            return;
        }

        // With Alt held, the real key is in SystemKey.
        switch (e.Key == Key.System ? e.SystemKey : e.Key)
        {
            case Key.Up when _page == PlayerPage.Folders && Keyboard.Modifiers == ModifierKeys.Alt:
            case Key.Back when _page == PlayerPage.Folders:
                FolderUp();
                break;
            case Key.Enter when _page == PlayerPage.Folders && FileList.SelectedItem is { } item:
                OpenItem(item);
                break;
            case Key.Up or Key.Down when Keyboard.Modifiers == ModifierKeys.Alt:
                ShiftSelected(up: e.SystemKey == Key.Up);
                break;
            case Key.Escape when _immersive:
                SetImmersive(!_immersive);
                break;
            case Key.V when Keyboard.Modifiers == ModifierKeys.Control && Clipboard.ContainsText():
                AddAddresses(Clipboard.GetText());
                break;
            case Key.Space:
                Player.TogglePlayPause();
                break;
            case Key.Enter when _page == PlayerPage.Tracks && TrackList.SelectedItem is Track track:
                PlayShown(track);
                break;
            case Key.Delete when _page == PlayerPage.Tracks && !ListsPane.IsKeyboardFocusWithin && TrackList.SelectedItems.Count > 0:
                RemoveSelected();
                break;
            case Key.Left when Keyboard.Modifiers == ModifierKeys.Control:
                Player.Seek(Player.Position - TimeSpan.FromSeconds(5));
                break;
            case Key.Right when Keyboard.Modifiers == ModifierKeys.Control:
                Player.Seek(Player.Position + TimeSpan.FromSeconds(5));
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>Keys while typing in the search box. Everything not listed belongs to the text.</summary>
    private bool OnSearchKey(TextBox box, Key key)
    {
        switch (key)
        {
            case Key.Escape when box.Text.Length > 0:
                box.Clear();
                return true;
            case Key.Escape:
                ActiveList.Focus();
                return true;
            case Key.Enter when ActiveList.Items.Count > 0:
                OpenItem(ActiveList.Items[0]);
                return true;
            case Key.Down when ActiveList.Items.Count > 0:
                ActiveList.SelectedIndex = 0;
                ActiveList.UpdateLayout();
                (ActiveList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                return true;
            default:
                return false;
        }
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilter();
        CloseLists();
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchClear.Visibility = SearchBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateSummary();
    }

    private void SearchClear_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    // ---- track menu -----------------------------------------------------------------------------------

    private ContextMenu CreateTrackMenu()
    {
        var show = Item(S.ShowFile, () => ShowOrigin((Track)ActiveList.SelectedItem));
        var up = Item(S.MoveUp, () => ShiftSelected(up: true));
        var down = Item(S.MoveDown, () => ShiftSelected(up: false));
        var favorite = Item(S.FavoriteAdd, () =>
        {
            var tracks = Selected();
            _app.Library.SetFavorite(tracks, !tracks.All(t => t.IsFavorite));
        });
        var addTo = new MenuItem { Header = S.AddTo };
        var remove = Item(S.Remove, RemoveSelected);
        var tags = Item(S.EditTags + "…", () => OpenTags(Selected().Where(TagEditor.CanEdit).ToList()));
        var menu = new ContextMenu
        {
            Items =
            {
                Item(S.Play, () => PlayShown((Track)ActiveList.SelectedItem)),
                Item(S.PlayNext, () => PlayNext(Selected())),
                new Separator(),
                favorite,
                addTo,
                new Separator(),
                up,
                down,
                new Separator(),
                show,
                tags,
                remove,
            },
        };

        // While searching, the neighbours in the list are not the ones on screen.
        menu.Opened += (_, _) =>
        {
            up.IsEnabled = down.IsEnabled = CanReorder;
            favorite.Header = Selected().All(t => t.IsFavorite) ? S.FavoriteRemove : S.FavoriteAdd;
            FillAddTo(addTo);
            remove.IsEnabled = _page != PlayerPage.Folders;
            tags.IsEnabled = Selected().Any(TagEditor.CanEdit);
            var track = ActiveList.SelectedItem as Track;
            show.Header = track is { IsYouTube: true } ? S.ShowOnYouTube : S.ShowFile;
            show.IsEnabled = track is { IsYouTube: true } or { IsWeb: false };
        };
        return menu;

        MenuItem Item(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) =>
            {
                try
                {
                    if (ActiveList.SelectedItem is not null)
                    {
                        action();
                    }
                }
                catch (Exception e)
                {
                    Log.Error("track menu: " + header, e);
                }
            };
            return item;
        }
    }

    /// <summary>The selection in list order (WPF gives it in the order things were clicked).</summary>
    private List<Track> Selected() =>
        ActiveList.SelectedItems.OfType<Track>().OrderBy(ActiveItems.Tracks.IndexOf).ToList();

    private void ShiftSelected(bool up)
    {
        var tracks = Selected();
        if (!CanReorder || !Shown.Shift(tracks, up))
        {
            return;
        }

        Reselect(tracks);
        TrackList.ScrollIntoView(up ? tracks[0] : tracks[^1]);
    }

    private void RemoveSelected()
    {
        var index = TrackList.SelectedIndex;
        Player.Remove(Selected(), Shown);
        if (TrackList.Items.Count > 0)
        {
            TrackList.SelectedIndex = Math.Min(index, TrackList.Items.Count - 1);
        }
    }

    private static void ShowOrigin(Track track)
    {
        if (track.IsYouTube)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(track.Path) { UseShellExecute = true })?.Dispose();
        }
        else if (track.File is { } file)
        {
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose();
        }
    }

    // ---- pages ----------------------------------------------------------------------------------------

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (StreamPanel is not null) // while the XAML is still being read, not everything is there
        {
            ShowPage(ReferenceEquals(sender, LyricsTab) ? PlayerPage.Lyrics : ReferenceEquals(sender, StreamTab) ? PlayerPage.Streaming
                : ReferenceEquals(sender, FolderTab) ? PlayerPage.Folders : PlayerPage.Tracks);
        }
    }

    internal void ShowPage(PlayerPage page)
    {
        _page = page;
        ListPanel.Visibility = page == PlayerPage.Tracks ? Visibility.Visible : Visibility.Collapsed;
        FolderPanel.Visibility = page == PlayerPage.Folders ? Visibility.Visible : Visibility.Collapsed;
        LyricsPanel.Visibility = page == PlayerPage.Lyrics ? Visibility.Visible : Visibility.Collapsed;
        StreamPanel.Visibility = page == PlayerPage.Streaming ? Visibility.Visible : Visibility.Collapsed;
        (page switch { PlayerPage.Lyrics => LyricsTab, PlayerPage.Streaming => StreamTab, PlayerPage.Folders => FolderTab, _ => ListTab }).IsChecked = true;
        if (_app.Settings.ShowLyrics != (page == PlayerPage.Lyrics))
        {
            _app.SetShowLyrics(page == PlayerPage.Lyrics);
        }

        if (_app.Settings.ShowFolderTab != (page == PlayerPage.Folders) && page is PlayerPage.Tracks or PlayerPage.Folders)
        {
            _app.SetShowFolderTab(page == PlayerPage.Folders);
        }

        if (page == PlayerPage.Folders)
        {
            _ = LoadPlacesAsync();
        }

        QueueSummary();
        LoadLyrics();
        if (page == PlayerPage.Streaming && !_stationsLoaded && !App.Headless)
        {
            _ = FindStationsAsync(""); // the popular ones; the internet is not touched before this page is opened
        }
    }

    // ---- streaming ------------------------------------------------------------------------------------

    private void Stream_TextChanged(object sender, TextChangedEventArgs e) =>
        StreamHint.Visibility = StreamBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void Stream_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SubmitStream();
            e.Handled = true;
        }
    }

    private void StreamGo_Click(object sender, RoutedEventArgs e) => SubmitStream();

    /// <summary>An address is played, anything else is the name of a station.</summary>
    private void SubmitStream()
    {
        var text = StreamBox.Text.Trim();
        if (WebMedia.FromInput(text) is { } address)
        {
            _app.AddWeb(new MediaEntry(address), AddMode.Play);
            StreamBox.Clear();
        }
        else
        {
            _ = FindStationsAsync(text);
        }
    }

    private async Task FindStationsAsync(string query)
    {
        _stationSearch?.Cancel();
        var search = _stationSearch = new CancellationTokenSource();
        StreamTitle.Text = query.Length == 0 ? S.PopularStations : query;
        StationList.ItemsSource = null;
        StreamStatus.Text = S.Searching;
        try
        {
            var country = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName;
            var stations = await _app.Web.FindStationsAsync(query, country.Length == 2 ? country : null, search.Token);
            if (!search.IsCancellationRequested)
            {
                ShowStations(stations);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!search.IsCancellationRequested)
            {
                Log.Error("station search", e);
                StreamStatus.Text = S.StationsFailed;
            }
        }
    }

    internal void ShowStations(IReadOnlyList<RadioStation> stations)
    {
        _stationsLoaded = true;
        StationList.ItemsSource = stations;
        StreamStatus.Text = stations.Count == 0 ? S.NoStations : "";
        if (StreamTitle.Text.Length == 0)
        {
            StreamTitle.Text = S.PopularStations;
        }
    }

    private void StationPlay_Click(object sender, RoutedEventArgs e) => AddStation(sender, AddMode.Play);

    private void StationAdd_Click(object sender, RoutedEventArgs e) => AddStation(sender, AddMode.Append);

    private void Station_DoubleClick(object sender, MouseButtonEventArgs e) => AddStation(e.OriginalSource, AddMode.Play);

    private void Station_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && StationList.SelectedItem is RadioStation station)
        {
            _app.AddWeb(new MediaEntry(station.Url, station.Name, station.Details), AddMode.Play);
            e.Handled = true;
        }
    }

    private void AddStation(object source, AddMode mode)
    {
        if (source is FrameworkElement { DataContext: RadioStation station })
        {
            _app.AddWeb(new MediaEntry(station.Url, station.Name, station.Details), mode);
        }
    }

    /// <summary>YouTube has no search other programs may use without an account, so its own page does that.</summary>
    private void YouTubeSearch_Click(object sender, RoutedEventArgs e)
    {
        var query = WebMedia.FromInput(StreamBox.Text) is null ? StreamBox.Text.Trim() : "";
        var page = query.Length == 0 ? "https://www.youtube.com/" : "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>Text that was pasted or dropped: every address in it is added.</summary>
    private void AddAddresses(string text)
    {
        var addresses = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(WebMedia.IsWeb)
            .Select(WebMedia.FromInput).OfType<string>().Distinct().Take(200).ToList();
        for (var i = 0; i < addresses.Count; i++)
        {
            _app.AddWeb(new MediaEntry(addresses[i]), i == 0 ? AddMode.Auto : AddMode.Append);
        }
    }

    // ---- lyrics ---------------------------------------------------------------------------------------

    /// <summary>Reads the lyrics of the current track, once, and only while they are being shown.</summary>
    private async void LoadLyrics()
    {
        var track = Player.Current;
        if (_page != PlayerPage.Lyrics || (_lyricsLoaded && ReferenceEquals(track, _lyricsTrack)))
        {
            return;
        }

        _lyricsLoaded = true;
        _lyricsTrack = track;
        SetLyrics(null);
        if (track is null || App.Headless || track.IsWeb || CueSheet.IsTrackPath(track.Path))
        {
            return; // the lyrics of a whole-album file would belong to all of its tracks
        }

        var lyrics = await Task.Run(() => LyricsReader.Read(track.Path));
        if (ReferenceEquals(track, _lyricsTrack))
        {
            SetLyrics(lyrics);
            UpdateProgress();
        }
    }

    internal void SetLyrics(Lyrics? lyrics)
    {
        _lyrics = lyrics;
        _lyricRows = lyrics?.Lines.Select(l => new LyricRow(l)).ToList() ?? [];
        _lyricIndex = -1;
        _lyricsScrolledAt = DateTime.MinValue;
        LyricsList.ItemsSource = _lyricRows;
        LyricsScroll.ScrollToTop();
        NoLyrics.Visibility = lyrics is null ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void HighlightLyric(TimeSpan position)
    {
        if (_lyrics is not { IsSynced: true } || _page != PlayerPage.Lyrics)
        {
            return;
        }

        var index = _lyrics.IndexAt(position);
        if (index == _lyricIndex)
        {
            return;
        }

        if (_lyricIndex >= 0)
        {
            _lyricRows[_lyricIndex].IsCurrent = false;
        }

        _lyricIndex = index;
        if (index < 0)
        {
            LyricsScroll.ScrollToTop();
            return;
        }

        _lyricRows[index].IsCurrent = true;

        // Keep the line in the middle, unless the user has just scrolled to read something else.
        if (DateTime.UtcNow - _lyricsScrolledAt > LyricsScrollPause)
        {
            if (LyricsList.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement { ActualHeight: > 0 })
            {
                LyricsList.UpdateLayout(); // the lines have only just been set
            }

            if (LyricsList.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement line)
            {
                var top = line.TranslatePoint(default, LyricsList).Y + LyricsList.Margin.Top;
                LyricsScroll.ScrollToVerticalOffset(top + (line.ActualHeight - LyricsScroll.ViewportHeight) / 2);
            }
        }
    }

    private void Lyrics_PreviewMouseWheel(object sender, MouseWheelEventArgs e) => _lyricsScrolledAt = DateTime.UtcNow;

    private void LyricLine_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LyricRow { Time: { } time } })
        {
            _lyricsScrolledAt = DateTime.MinValue;
            Player.Seek(time);
        }
    }

    private void Volume_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        Player.Volume = Math.Clamp(Math.Round(Player.Volume * 20 + Math.Sign(e.Delta)) / 20, 0, 1);
        e.Handled = true;
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e) => _app.BrowseFiles();

    private void AddFolder_Click(object sender, RoutedEventArgs e) => _app.BrowseFolders();

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText)
            ? e.AllowedEffects & (DragDropEffects.Copy | DragDropEffects.Link)
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            _app.AddPaths(paths);
        }
        else if (e.Data.GetData(DataFormats.UnicodeText) is string text)
        {
            AddAddresses(text); // a link from a browser
        }

        e.Handled = true;
    }
}

/// <summary>A line of lyrics on screen.</summary>
internal sealed class LyricRow(LyricLine line) : INotifyPropertyChanged
{
    private bool _isCurrent;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Text => line.Text;

    public TimeSpan? Time => line.Time;

    public bool IsSynced => line.Time is not null;

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            _isCurrent = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
        }
    }
}
