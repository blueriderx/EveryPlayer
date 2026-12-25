using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using EveryPlayer.Core;
using EveryPlayer.Explorer;
using EveryPlayer.Interop;

namespace EveryPlayer;

/// <summary>
/// Composition root. Owns the player, the settings, the tray icon and the two windows, and keeps the mini
/// player glued to the taskbar (which can move, resize, or be recreated when Explorer restarts).
/// </summary>
public partial class App : Application
{
    private const double DefaultGapDip = 4;
    private const int CoverPixels = 560;

    private static readonly string MediaFilter =
        S.MediaFiles + "|" + string.Join(";", MediaFiles.Extensions.Append(".ts").Append(".mts").Select(e => "*" + e)) + "|" + S.AllFiles + "|*.*";

    private readonly MetadataReader _metadata;
    private FadingEngine? _files;
    private YouTubeEngine? _youTube;
    private SingleInstance? _instance;
    private ExplorerCommands? _explorer;
    private SettingsStore _store = null!;
    private AppSettings _settings = new();

    private PlayerWindow? _window;
    private AppMenu? _menu;
    private PlaylistLibrary? _library;
    private NamedList? _shown;
    private string? _measured;
    private DispatcherTimer? _loopTimer;
    private DispatcherTimer? _equalizerTimer;
    private TrayIcon? _tray;

    private BarWindow? _bar;
    private IntPtr _barOwner;
    private Native.RECT _barRect;
    private TaskbarLayout? _layout;

    private DispatcherTimer? _layoutTimer;
    private DispatcherTimer? _tickTimer;
    private DispatcherTimer? _saveTimer;
    private int _layoutTicks;
    private int _playTicks;
    private Track? _coverTrack;

    internal PlayerController Player
    {
        get;
        set => (field, _library, _shown) = (value, null, null); // the lists belong to the player
    } = null!;

    internal AppSettings Settings => _settings;

    /// <summary>All playlists.</summary>
    internal PlaylistLibrary Library => _library ??= new PlaylistLibrary(Player.Playlist);

    /// <summary>The playlist on screen, which may be another one than the music comes from.</summary>
    internal NamedList Shown => _shown ??= Library.Main;

    internal void ShowList(NamedList list)
    {
        _shown = list;
        _window?.AttachList();
        ShownChanged?.Invoke();
        MarkDirty();
    }

    /// <summary>Where the folder tree begins. The tests have their own places.</summary>
    internal Func<IReadOnlyList<Place>> Places { get; set; } = FolderBrowser.Places;

    /// <summary>Off the UI thread, except in tests, which have nobody to wait for.</summary>
    internal static Task<T> ReadDiskAsync<T>(Func<T> read) => Headless ? Task.FromResult(read()) : Task.Run(read);

    private int _folderRequests;
    private bool _restoringFolders;

    /// <summary>The folder of this PC that is open in the folder tab. Null: the places to begin with.</summary>
    internal NamedList? Folder { get; private set; }

    /// <summary>The folders in it.</summary>
    internal IReadOnlyList<Place> FolderInside { get; private set; } = [];

    internal event Action? FolderChanged;

    /// <summary>Opens a folder of this PC, or the places to begin with.</summary>
    internal async Task ShowFolderAsync(string? path)
    {
        var request = ++_folderRequests;
        try
        {
            var (files, inside) = path is null ? ([], []) : await ReadDiskAsync(() => (FolderBrowser.Files(path) ?? [], FolderBrowser.Inside(path)));
            if (request == _folderRequests) // otherwise another one has been chosen in the meantime
            {
                OpenFolder(path, files, inside);
            }
        }
        catch (Exception e)
        {
            Log.Error($"show folder \"{path}\"", e);
        }
    }

    private void OpenFolder(string? path, IReadOnlyList<string> files, IReadOnlyList<Place> inside)
    {
        Folder = path is null ? null : Library.OpenFolder(path, files, Library.Of(Player.Playlist), Folder);
        FolderInside = inside;
        if (Folder is not null)
        {
            Player.QueueMetadata(Folder.Items.Tracks);
        }

        FolderChanged?.Invoke();
        MarkDirty();
    }

    /// <summary>The folders that were shown and played last time. Drives may take a while, so the window does not wait for them.</summary>
    private async Task RestoreFoldersAsync(AppSettings saved)
    {
        var (shown, playing, file, position) = (saved.ShownFolder, saved.PlayingFolder, saved.PlayingFile, saved.PositionSeconds);
        if (shown is null && playing is null)
        {
            return;
        }

        _restoringFolders = true;
        var request = _folderRequests;
        try
        {
            var (a, b, inside) = await ReadDiskAsync(() => (playing is null ? null : FolderBrowser.Files(playing),
                shown is null ? null : FolderBrowser.Files(shown), shown is null ? [] : FolderBrowser.Inside(shown)));
            if (a is not null && Player.Current is null)
            {
                var list = Library.OpenFolder(playing!, a, Folder);
                Player.UseList(list.Items);
                var track = list.Items.Tracks.FirstOrDefault(t => t.Path.Equals(file, StringComparison.OrdinalIgnoreCase));
                Player.RestoreSession(track, TimeSpan.FromSeconds(position));
                Player.QueueMetadata(list.Items.Tracks);
            }

            if (b is not null && request == _folderRequests)
            {
                OpenFolder(shown!, b, inside);
            }
        }
        catch (Exception e)
        {
            Log.Error("restore folders", e);
        }
        finally
        {
            _restoringFolders = false;
            MarkDirty();
        }
    }

    /// <summary>For windows other than the one above (the tests make their own).</summary>
    internal event Action? ShownChanged;

    /// <summary>Deletes a list of the user. If the music comes from it, that ends.</summary>
    internal void DeleteList(NamedList list)
    {
        if (ReferenceEquals(list.Items, Player.Playlist))
        {
            Player.Clear();
            Player.UseList(Library.Main.Items);
        }

        if (Shown == list)
        {
            ShowList(Library.Main);
        }

        Library.Delete(list);
    }

    /// <summary>Writes tags into files and shows them everywhere. Returns the files where that was not possible.</summary>
    internal async Task<List<string>> WriteTagsAsync(IReadOnlyList<Track> tracks, TagValues change)
    {
        var failed = new List<string>();
        var paths = tracks.Select(t => t.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        await Player.WithFilesFreeAsync(paths, () => Task.Run(() =>
        {
            foreach (var path in paths)
            {
                try
                {
                    TagEditor.Write(path, change);
                }
                catch (Exception e)
                {
                    Log.Error($"write tags of \"{path}\"", e);
                    failed.Add(path);
                }
            }
        }));

        foreach (var track in paths.Except(failed).SelectMany(Library.Everywhere))
        {
            track.Title = change.Title ?? track.Title;
            track.Artist = change.Artist ?? track.Artist;
            track.Album = change.Album ?? track.Album;
            TrackThumb.Source?.Forget(track.Path);
        }

        if (change.Cover is not null)
        {
            _coverTrack = null; // read again
            _window?.RefreshRows();
        }

        MarkDirty();
        OnPlayerStateChanged();
        return failed;
    }

    /// <summary>Changes the language of everything right away.</summary>
    internal void SetLanguage(Language language)
    {
        _settings.Language = language;
        MarkDirty();
        var before = S.Korean;
        S.Use(language);
        if (S.Korean == before)
        {
            return;
        }

        _menu = _menu is null ? null : new AppMenu(this);
        _window?.Retranslate();
        OnPlayerStateChanged();
        LanguageChanged?.Invoke();
        if (!Headless && !StorePackage.IsPackaged && ExplorerIntegration)
        {
            RefreshRegistration();
        }
    }

    /// <summary>For windows other than the one of the app (the tests make their own).</summary>
    internal event Action? LanguageChanged;

    internal void SetShowFileNames(bool on)
    {
        _settings.ShowFileNames = Track.ShowFileNames = on;
        foreach (var track in Library.Everything.SelectMany(l => l.Items.Tracks))
        {
            track.NameChanged();
        }

        MarkDirty();
        OnPlayerStateChanged();
    }

    internal void SetLevelling(bool on)
    {
        _settings.Levelling = on;
        if (_files is not null)
        {
            _files.Levelling = on;
        }

        MarkDirty();
        PrepareNext();
    }

    internal void SetCrossfade(double seconds)
    {
        _settings.CrossfadeSeconds = Math.Clamp(seconds, 0, AppSettings.MaxCrossfade);
        if (_files is not null)
        {
            _files.Crossfade = TimeSpan.FromSeconds(_settings.CrossfadeSeconds);
        }

        MarkDirty();
        PrepareNext();
    }

    /// <summary>Tells the engine whether the next track can blend in, and finds out in time how loud that is.</summary>
    private void PrepareNext()
    {
        if (_files is null)
        {
            return;
        }

        var next = Player.Following;
        var isFile = next?.File is { } file && !MediaFiles.IsVideo(file);

        // Tracks of one cue sheet belong together the way they are.
        _files.CanFade = isFile && (next == Player.Current || !CueSheet.IsTrackPath(next!.Path) || next.File != Player.Current?.File);
        if (_settings.Levelling && isFile && next!.Path != _measured && Player.IsPlaying)
        {
            _measured = next.Path;
            _ = MediaPlayerEngine.MeasureAsync(next.Path);
        }
    }

    internal SleepTimer Sleep { get; set; } = null!;

    /// <summary>The cover of the current track, if it has one.</summary>
    internal ImageSource? Cover { get; private set; }

    /// <summary>What to show as its cover: that picture, or a drawn one. Null when there is no track.</summary>
    internal Brush? Art { get; private set; }

    /// <summary>The colours of what is shown.</summary>
    internal CoverColors? Palette { get; private set; }

    internal WebClient Web { get; } = new();

    internal IVideoSource? Video => _files;

    internal FrameworkElement? YouTubeView => _youTube?.View;

    /// <summary>Whether the current track has pictures to show in place of the cover.</summary>
    internal bool HasVideo => Player.Current is { } track
        && (track.IsYouTube ? _youTube is not null
            : _files is { VideoSize.Width: > 0 } && (track.IsWeb || (track.File is { } file && MediaFiles.IsVideo(file))));

    internal bool IsExiting { get; private set; }

    /// <summary>Physical pixels per device-independent pixel on the taskbar's monitor.</summary>
    internal double CurrentScale => _layout?.Scale ?? 1.0;

    /// <summary>Track, play state, cover or theme changed: windows refresh what they show.</summary>
    internal event Action? StateChanged;

    /// <summary>Fires a few times per second while playing, for progress displays.</summary>
    internal event Action? Tick;

    /// <summary>A short message for the user, shown on the bar for a moment.</summary>
    internal event Action<string>? Notice;

    internal static RepeatMode NextRepeatMode(RepeatMode mode) => mode switch
    {
        RepeatMode.Off => RepeatMode.All,
        RepeatMode.All => RepeatMode.One,
        _ => RepeatMode.Off,
    };

    public App()
    {
        _metadata = new MetadataReader(Web);
    }

    /// <summary>
    /// Set by the render tests: the application object then only provides resources and never starts the
    /// player, the tray icon or the taskbar bar.
    /// </summary>
    internal static bool Headless { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Headless)
        {
            return;
        }

        // Used by the uninstaller: stop the player and take back the "start with Windows" entry.
        if (e.Args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase))
        {
            SingleInstance.StopRunning();
            Autostart.Remove();
            var registration = ShellRegistration.ForThisCopy(DataDirectory());
            if (!StorePackage.IsPackaged && registration.IsOurs())
            {
                registration.Unregister();
            }

            Shutdown(0);
            return;
        }

        // Used by the installer, so the Explorer entries are there before the first start.
        if (e.Args.Contains("--register", StringComparer.OrdinalIgnoreCase))
        {
            var directory = DataDirectory();
            TakeOverFromFormerName(directory);
            var saved = new SettingsStore(directory).Load();
            S.Use(saved.Language);
            if (!StorePackage.IsPackaged && saved.ExplorerIntegration != false)
            {
                ShellRegistration.ForThisCopy(directory).Register();
            }

            Shutdown(0);
            return;
        }

        _instance = SingleInstance.TryAcquire();
        if (_instance is null)
        {
            // Already running: pass the files/commands on and leave.
            if (e.Args.Contains(ExplorerCommands.EmbeddingSwitch, StringComparer.OrdinalIgnoreCase))
            {
                // Explorer asked for a player while the first one was still starting. That one takes the call as
                // soon as it is up, provided the process Windows is waiting for does not vanish before.
                Thread.Sleep(5000);
            }
            else if (e.Args.Contains("--exit", StringComparer.OrdinalIgnoreCase))
            {
                SingleInstance.StopRunning();
            }
            else
            {
                SingleInstance.Send(e.Args.Length > 0 ? e.Args : ["--show"]); // started again: the user wants to see it
            }

            Shutdown(0);
            return;
        }

        if (e.Args.Contains("--exit", StringComparer.OrdinalIgnoreCase))
        {
            Shutdown(0);
            return;
        }

        SingleInstance.StopFormerName();

        _store = new SettingsStore(DataDirectory());
        TakeOverFromFormerName(_store.Directory);
        Log.Init(_store.Directory);
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("unhandled", args.Exception);
            args.Handled = true;
        };

        // Failures off the UI thread cannot be recovered here, but they must not vanish without a trace.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("fatal", args.ExceptionObject as Exception ?? new InvalidOperationException(args.ExceptionObject?.ToString()));
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("background task", args.Exception);
            args.SetObserved();
        };

        _settings = _store.Load();
        S.Use(_settings.Language);
        Theme.Refresh();

        var playlist = new Playlist();
        _files = new FadingEngine
        {
            Describe = DescribeForWindows,
            Resolve = async url => (await Web.ResolveAsync(url, CancellationToken.None)).Path,
            SkipSilence = _settings.SkipSilence,
            Levelling = _settings.Levelling,
            Crossfade = TimeSpan.FromSeconds(_settings.CrossfadeSeconds),
        };
        _files.SetEqualizer(_settings.EqualizerOn ? _settings.EqualizerGains : null);
        TrackThumb.Source = new Thumbnails(_metadata);
        Player = new PlayerController(new EngineSwitch(_files, CreateYouTube), playlist, _metadata,
            new DispatcherSynchronizationContext(Dispatcher));
        Sleep = new SleepTimer(Player);
        RestoreSession(playlist);

        Player.StateChanged += (_, _) => OnPlayerStateChanged();
        Player.VolumeChanged += (_, _) => MarkDirty();
        Player.MetadataLoaded += (_, _) => MarkDirty();
        Player.TrackFailed += (_, args) =>
        {
            Log.Info($"cannot play \"{args.Track.Path}\": {args.Message}");
            var blocked = args.Track.IsYouTube && args.Message is "youtube error 101" or "youtube error 150";
            Notice?.Invoke((blocked ? S.YouTubeBlocked : S.Unplayable) + ": " + args.Track.DisplayTitle);
        };
        Library.Changed += () =>
        {
            MarkDirty();
            PrepareNext();
        };

        _window = new PlayerWindow(this);
        _menu = new AppMenu(this);
        _tray = new TrayIcon(this);

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveInBackground();
        };

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _tickTimer.Tick += (_, _) =>
        {
            Tick?.Invoke();
            if (++_playTicks % 80 == 0)
            {
                MarkDirty(); // remember the position now and then, in case of a crash or power loss
            }
        };

        _loopTimer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(15) };
        _loopTimer.Tick += (_, _) => Player.CheckLoop();

        _layoutTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _layoutTimer.Tick += (_, _) =>
        {
            UpdateLayout();
            if (!IsExiting && Sleep.Check())
            {
                Notice?.Invoke(S.SleepDone);
            }
        };
        _layoutTimer.Start();
        UpdateLayout();

        SessionEnding += (_, _) => SaveNow();
        _instance.Listen(args => Dispatcher.BeginInvoke(() => HandleArgs(args)));

        OnPlayerStateChanged();
        HandleArgs(e.Args.Where(a => !a.Equals(ExplorerCommands.EmbeddingSwitch, StringComparison.OrdinalIgnoreCase)));
        StartExplorerIntegration();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _explorer?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    // ---- commands -------------------------------------------------------------------------------------

    internal void ExitApp()
    {
        if (IsExiting)
        {
            return;
        }

        IsExiting = true;
        _layoutTimer?.Stop();
        _tickTimer?.Stop();
        _saveTimer?.Stop();
        SaveNow();

        _tray?.Dispose();
        _bar?.Close();
        _window?.Close();
        Player.Dispose();
        Shutdown(0);
    }

    internal void ShowMenu() => _menu?.Show();

    internal void TogglePlayer()
    {
        if (_window is null)
        {
            return;
        }

        if (_window.IsInFront)
        {
            _window.HidePlayer();
        }
        else
        {
            ShowPlayer();
        }
    }

    internal void ShowPlayer()
    {
        if (_window is null)
        {
            return;
        }

        var (centerX, taskbarTop) = AboveTheBar();
        _window.ShowPlayer(centerX, taskbarTop);
    }

    /// <summary>Where the player opens the first time, in device-independent pixels.</summary>
    private (double CenterX, double TaskbarTop) AboveTheBar()
    {
        _layout = TaskbarLocator.Find() ?? _layout;
        var scale = CurrentScale;
        if (_layout is not { } layout)
        {
            return (SystemParameters.WorkArea.Right, SystemParameters.WorkArea.Bottom);
        }

        var centerX = _bar is not null && _barRect.Width > 0
            ? (_barRect.Left + _barRect.Width / 2.0) / scale
            : layout.AnchorX / scale;
        return (centerX, layout.Bounds.Top / scale);
    }

    internal void ShowSettings()
    {
        ShowPlayer();
        _window?.OpenSettings();
    }

    internal void SetCoverColors(bool on)
    {
        _settings.CoverColors = on;
        MarkDirty();
        StateChanged?.Invoke();
    }

    internal void ShowEqualizer() => _window?.OpenEqualizer();

    internal void SetCoverEffect(CoverEffect effect)
    {
        _settings.CoverEffect = effect;
        MarkDirty();
        StateChanged?.Invoke();
    }

    /// <summary>Bars, LEDs, wave, nothing, and bars again.</summary>
    internal void NextTitleEffect()
    {
        _settings.TitleEffect = _settings.TitleEffect switch
        {
            CoverEffect.Bars => CoverEffect.Led,
            CoverEffect.Led => CoverEffect.Wave,
            CoverEffect.Wave => CoverEffect.Cover,
            _ => CoverEffect.Bars,
        };
        MarkDirty();
        StateChanged?.Invoke();
    }

    internal void SetSkipSilence(bool skip)
    {
        _settings.SkipSilence = skip;
        if (_files is not null)
        {
            _files.SkipSilence = skip;
        }

        MarkDirty();
    }

    internal void SetEqualizer(bool on, double[]? gains)
    {
        (_settings.EqualizerOn, _settings.EqualizerGains) = (on, Equalizer.Clean(gains));
        MarkDirty();
        _window?.RefreshEqualizer();
        StateChanged?.Invoke();

        // While a slider is being moved the music goes on; it changes as soon as the slider rests for a moment.
        if (_equalizerTimer is null)
        {
            _equalizerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _equalizerTimer.Tick += (_, _) =>
            {
                _equalizerTimer.Stop();
                _files?.SetEqualizer(_settings.EqualizerOn ? _settings.EqualizerGains : null);
            };
        }

        _equalizerTimer.Stop();
        _equalizerTimer.Start();
    }

    internal void ToggleShuffle()
    {
        Player.Playlist.Shuffle = !Player.Playlist.Shuffle;
        PlayModeChanged();
    }

    internal void NextRepeat()
    {
        Player.Playlist.Repeat = NextRepeatMode(Player.Playlist.Repeat);
        PlayModeChanged();
    }

    internal void SetPlayMode(Action<Playlist> change)
    {
        change(Player.Playlist);
        PlayModeChanged();
    }

    private void PlayModeChanged()
    {
        MarkDirty();
        StateChanged?.Invoke(); // the window and the taskbar player show the same
    }

    internal void SetBarFlowingTitle(bool on)
    {
        _settings.BarFlowingTitle = on;
        MarkDirty();
        OnPlayerStateChanged();
    }

    internal void SetBarCompact(bool compact)
    {
        _settings.BarCompact = compact;
        MarkDirty();
        UpdateLayout();
        StateChanged?.Invoke();
    }

    internal void SetBarWidth(double width)
    {
        _settings.BarWidth = Math.Clamp(width, AppSettings.MinBarWidth, AppSettings.MaxBarWidth);
        MarkDirty();
        UpdateLayout();
    }

    /// <summary>Adds something from the internet. For a bare address the list behind it may know the name.</summary>
    internal async void AddWeb(MediaEntry entry, AddMode mode)
    {
        try
        {
            var title = entry.Title ?? (await Web.ResolveAsync(entry.Path, CancellationToken.None)).Title;
            if (!IsExiting)
            {
                AddEntries([entry with { Title = title }], mode);
            }
        }
        catch (Exception e)
        {
            Log.Error("add from the internet", e);
        }
    }

    private YouTubeEngine CreateYouTube()
    {
        _youTube = new YouTubeEngine(_store.Directory);
        _youTube.Opening += () => Dispatcher.BeginInvoke(() =>
        {
            // The video has to be seen; the window also has to exist for it to start at all.
            if (!IsExiting && _window is { IsVisible: false } && Player.Current is { IsYouTube: true })
            {
                ShowPlayer();
            }
        });
        _youTube.FullScreenChanged += on => _window?.SetImmersive(on);
        return _youTube;
    }

    /// <summary>
    /// Adds files and folders. Unless told otherwise, the first new track starts only when nothing is playing,
    /// so dropping more music never interrupts the current song.
    /// </summary>
    internal async void AddPaths(IReadOnlyCollection<string> paths, AddMode mode = AddMode.Auto)
    {
        try
        {
            var files = await Task.Run(() => MediaFiles.Expand(paths));
            if (IsExiting)
            {
                return;
            }

            AddEntries(files, mode);
        }
        catch (Exception e)
        {
            Log.Error("add files", e);
        }
    }

    private void AddEntries(List<MediaEntry> entries, AddMode mode)
    {
        if (entries.Count == 0)
        {
            Notice?.Invoke(S.NothingFound);
            return;
        }

        var paths = entries.Select(e => e.Path).ToList();
        var next = mode == AddMode.Next && Player.Current is not null;
        var target = next ? Player.Playlist : Shown.Items; // new tracks belong where the user is looking
        var before = target.Tracks.Count;
        var tracks = next
            ? Player.PlayNext(paths)
            : Player.AddPaths(paths, mode is AddMode.Play or AddMode.Next || (mode == AddMode.Auto && !Player.IsPlaying), target);

        // Names from a playlist file or the station list, for whatever has no tags of its own.
        var names = entries.Where(e => !string.IsNullOrWhiteSpace(e.Title)).DistinctBy(e => e.Path).ToDictionary(e => e.Path);
        foreach (var track in tracks)
        {
            if (names.TryGetValue(track.Path, out var entry) && (track.IsWeb || CueSheet.IsTrackPath(track.Path)))
            {
                track.Title = entry.Title!;
                track.Artist = entry.Artist ?? track.Artist;
            }
        }

        var added = target.Tracks.Count - before;
        if (next && tracks.Count > 0)
        {
            Notice?.Invoke(S.TracksQueued(tracks.Count));
        }
        else if (added > 0)
        {
            Notice?.Invoke(S.TracksAdded(added));
        }

        OnPlayerStateChanged(); // the names may be those of the current track
    }

    /// <summary>Whether Windows knows this copy of the player (file types, Explorer right-click entries).</summary>
    internal bool ExplorerIntegration => _settings.ExplorerIntegration ?? IsInstalled;

    private static bool IsInstalled => File.Exists(Path.Combine(AppContext.BaseDirectory, SettingsStore.InstalledMarker));

    internal void SetExplorerIntegration(bool enabled)
    {
        var registration = ShellRegistration.ForThisCopy(_store.Directory);
        if (enabled)
        {
            registration.Register();
        }
        else if (registration.IsOurs())
        {
            registration.Unregister();
        }

        _settings.ExplorerIntegration = enabled;
        MarkDirty();
    }

    /// <summary>Only the user can change the default player, so open the Windows page where that is done.</summary>
    /// <summary>One of the app's own web pages, in the language of the app.</summary>
    internal static void OpenPage(string page) => OpenAddress("https://blueriderx.github.io/EveryPlayer/" + page + (S.Korean ? "#ko" : "#en"));

    internal static void OpenAddress(string address) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true });

    internal void OpenDefaultApps()
    {
        var page = "ms-settings:defaultapps?";
        if (StorePackage.IsPackaged)
        {
            page += "registeredAUMID=" + global::Windows.ApplicationModel.AppInfo.Current.AppUserModelId;
        }
        else
        {
            if (!ExplorerIntegration || !ShellRegistration.ForThisCopy(_store.Directory).IsCurrent())
            {
                SetExplorerIntegration(true); // Windows lists only registered players
            }

            page += "registeredAppUser=" + ShellRegistration.AppName;
        }

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page) { UseShellExecute = true });
    }

    /// <summary>Unlike adding, this plays the first of the chosen files right away.</summary>
    internal void OpenFiles() => BrowseFiles(S.OpenFiles, AddMode.Play);

    internal void BrowseFiles() => BrowseFiles(S.AddFilesTitle, AddMode.Auto);

    private void BrowseFiles(string title, AddMode mode)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = MediaFilter,
            Multiselect = true,
        };
        if (ShowDialog(dialog))
        {
            AddPaths(dialog.FileNames, mode);
        }
    }

    internal void BrowseFolders()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = S.AddFolderTitle,
            Multiselect = true,
        };
        if (ShowDialog(dialog))
        {
            AddPaths(dialog.FolderNames);
        }
    }

    internal void SetShowFolderTab(bool show)
    {
        _settings.ShowFolderTab = show;
        MarkDirty();
    }

    internal void SetShowLyrics(bool show)
    {
        _settings.ShowLyrics = show;
        MarkDirty();
    }

    internal void SetShowLists(bool show)
    {
        _settings.ShowLists = show;
        MarkDirty();
    }

    internal void SetBarVisible(bool visible)
    {
        _settings.BarVisible = visible;
        MarkDirty();
        UpdateLayout();
    }

    /// <summary>The window has another place or size; it is saved with everything else in a moment.</summary>
    internal void WindowMoved() => MarkDirty();

    internal void ResetBarPosition()
    {
        _settings.BarOffset = null;
        _settings.Window = null;
        MarkDirty();
        UpdateLayout();
        var (centerX, taskbarTop) = AboveTheBar();
        _window?.ResetPlace(centerX, taskbarTop);
    }

    /// <summary>The leftmost and rightmost pixel positions the bar may be dragged to.</summary>
    internal (int Min, int Max) BarRange(int widthPx)
    {
        if (_layout is not { } layout)
        {
            return (0, 0);
        }

        var max = layout.AnchorX - (int)Math.Round(DefaultGapDip * layout.Scale) - widthPx;
        return (layout.Bounds.Left, Math.Max(layout.Bounds.Left, max));
    }

    internal void BarDragged(Native.RECT rect)
    {
        if (_layout is not { } layout)
        {
            return;
        }

        var gap = Math.Max(DefaultGapDip, (layout.AnchorX - rect.Right) / layout.Scale);
        _settings.BarOffset = gap <= DefaultGapDip + 0.5 ? null : gap;
        _barRect = rect;
        MarkDirty();
        UpdateLayout();
    }

    // ---- startup / shutdown helpers -------------------------------------------------------------------

    private void RestoreSession(Playlist playlist)
    {
        Track.ShowFileNames = _settings.ShowFileNames;
        playlist.Restore(_settings.Tracks.Select(Restored));
        Library.Favorites.Items.Restore(_settings.Favorites.Select(Restored));
        foreach (var list in _settings.Lists)
        {
            Library.Create(list.Name).Items.Restore(list.Tracks.Select(Restored));
        }

        _shown = Library.All[_settings.ShownList];
        Player.UseList(Library.All[_settings.PlayingList].Items);
        playlist = Player.Playlist;
        playlist.Shuffle = _settings.Shuffle;
        playlist.Repeat = _settings.Repeat;
        Player.Volume = _settings.Volume;
        Player.IsMuted = _settings.Muted;

        if (_settings.CurrentIndex >= 0 && _settings.CurrentIndex < playlist.Tracks.Count)
        {
            Player.RestoreSession(playlist.Tracks[_settings.CurrentIndex], TimeSpan.FromSeconds(_settings.PositionSeconds));
        }

        Player.QueueMetadata(playlist.Tracks);
        Player.QueueMetadata(Library.All.SelectMany(l => l.Items.Tracks));
        _ = RestoreFoldersAsync(_settings);

        static Track Restored(SavedTrack saved)
        {
            if (saved.Loudness is { } lufs)
            {
                Loudness.Remember(saved.Path, lufs);
            }

            return new Track(saved.Path)
            {
                Title = saved.Title ?? "",
                Artist = saved.Artist ?? "",
                Album = saved.Album ?? "",
                Duration = TimeSpan.FromSeconds(Math.Max(0, saved.DurationSeconds)),
                MetadataLoaded = saved.MetadataLoaded,
            };
        }
    }

    /// <summary>For the Windows media flyout. Asked from the player's thread; reading two strings is safe there.</summary>
    private (string, string) DescribeForWindows(string path)
    {
        var track = Player.Current;
        return track?.Path == path ? (track.DisplayTitle, track.Artist) : (WebMedia.FallbackTitle(path), "");
    }

    /// <summary>The playlist, the settings and "start with Windows" of the time when this was TaskPlayer.</summary>
    private static void TakeOverFromFormerName(string directory)
    {
        if (directory != PerUserDirectory || StorePackage.IsPackaged)
        {
            return;
        }

        try
        {
            FormerName.AdoptSettings(directory);
            if (FormerName.TakeAutostart(Microsoft.Win32.Registry.CurrentUser))
            {
                Autostart.Set(true);
            }
        }
        catch (Exception e)
        {
            Log.Error("take over from the former name", e);
        }
    }

    private static string PerUserDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EveryPlayer");

    private static string DataDirectory()
    {
        return StorePackage.IsPackaged ? PerUserDirectory : SettingsStore.ResolveDirectory(AppContext.BaseDirectory, PerUserDirectory);
    }

    private void StartExplorerIntegration()
    {
        if (StorePackage.IsPackaged)
        {
            return;
        }

        try
        {
            _explorer = new ExplorerCommands((paths, mode) => Dispatcher.BeginInvoke(() => AddPaths(paths, mode)));
        }
        catch (Exception e)
        {
            Log.Error("explorer commands", e);
        }

        if (!ExplorerIntegration)
        {
            return;
        }

        RefreshRegistration();
    }

    /// <summary>Puts right what an update, a moved folder or another display language left behind.</summary>
    private void RefreshRegistration()
    {
        var registration = ShellRegistration.ForThisCopy(_store.Directory);
        _ = Task.Run(() =>
        {
            try
            {
                if (!registration.IsCurrent())
                {
                    registration.Register();
                }
            }
            catch (Exception e)
            {
                Log.Error("register with explorer", e);
            }
        });
    }

    private void HandleArgs(IEnumerable<string> args)
    {
        if (IsExiting)
        {
            return;
        }

        var command = PlayerCommand.Parse(args);
        foreach (var option in command.Switches)
        {
            switch (option)
            {
                case "--play-pause":
                    Player.TogglePlayPause();
                    break;
                case "--next":
                    Player.Next();
                    break;
                case "--prev":
                    Player.Previous();
                    break;
                case "--show":
                    ShowPlayer();
                    break;
                case "--exit":
                    ExitApp();
                    return;
            }
        }

        if (command.Paths.Count > 0)
        {
            // Files handed over on the command line are meant to be heard right away, unless a switch says otherwise.
            AddPaths(command.Paths, command.Mode);
        }
    }

    private AppSettings Snapshot()
    {
        var playlist = Player.Playlist;
        _settings.Window = _window?.CurrentPlace() ?? _settings.Window;
        _settings.Volume = Player.Volume;
        _settings.Muted = Player.IsMuted;
        _settings.Shuffle = playlist.Shuffle;
        _settings.Repeat = playlist.Repeat;
        if (!_restoringFolders)
        {
            var folder = Library.Of(playlist)?.Path;
            _settings.PlayingFolder = folder;
            _settings.PlayingFile = folder is null ? null : Player.Current?.Path;
            _settings.ShownFolder = Folder?.Path;
            _settings.CurrentIndex = folder is null ? playlist.CurrentIndex : -1;
            _settings.PositionSeconds = Math.Round(Player.Position.TotalSeconds, 1);
            _settings.PlayingList = Math.Max(0, Library.All.IndexOf(Library.Of(playlist) ?? Library.Main));
            _settings.ShownList = Math.Max(0, Library.All.IndexOf(Shown));
        }

        _settings.Tracks = Saved(Library.Main);
        _settings.Favorites = Saved(Library.Favorites);
        _settings.Lists = [.. Library.All.Where(l => l.Kind == ListKind.Custom).Select(l => new SavedList { Name = l.Name, Tracks = Saved(l) })];
        return _settings;

        static List<SavedTrack> Saved(NamedList list) => list.Items.Tracks.Select(t => new SavedTrack
        {
            Path = t.Path,
            Title = t.Title,
            Artist = t.Artist.Length > 0 ? t.Artist : null,
            Album = t.Album.Length > 0 ? t.Album : null,
            DurationSeconds = Math.Round(t.Duration.TotalSeconds, 1),
            MetadataLoaded = t.MetadataLoaded,
            Loudness = Loudness.Known(t.Path) is { } lufs && double.IsFinite(lufs) ? Math.Round(lufs, 1) : null,
        }).ToList();
    }

    private void MarkDirty()
    {
        if (IsExiting || _saveTimer is null)
        {
            return;
        }

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveInBackground()
    {
        // Serialise here (the data belongs to this thread), write on the pool so a slow disk never stalls the UI.
        var json = SettingsStore.Serialize(Snapshot());
        var store = _store;
        _ = Task.Run(() =>
        {
            try
            {
                store.SaveText(json);
            }
            catch (Exception e)
            {
                Log.Error("save settings", e);
            }
        });
    }

    private void SaveNow()
    {
        try
        {
            _store.Save(Snapshot());
        }
        catch (Exception e)
        {
            Log.Error("save settings", e);
        }
    }

    private bool ShowDialog(Microsoft.Win32.CommonItemDialog dialog)
    {
        var owner = _window is { IsVisible: true } ? _window : null;
        return (owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;
    }

    // ---- state ----------------------------------------------------------------------------------------

    private void OnPlayerStateChanged()
    {
        if (IsExiting)
        {
            return;
        }

        if (_tickTimer is not null)
        {
            if (Player.IsPlaying && !_tickTimer.IsEnabled)
            {
                _tickTimer.Start();
            }
            else if (!Player.IsPlaying && _tickTimer.IsEnabled)
            {
                _tickTimer.Stop();
            }
        }

        PrepareNext();
        if (_loopTimer is not null)
        {
            _loopTimer.IsEnabled = Player.IsLooping && Player.IsPlaying;
        }

        var track = Player.Current;
        _tray?.SetText(track is null
            ? S.AppName
            : track.Artist.Length > 0 ? $"{track.DisplayTitle} - {track.Artist}" : track.DisplayTitle);

        RefreshCover(track);
        StateChanged?.Invoke();
    }

    private async void RefreshCover(Track? track)
    {
        if (ReferenceEquals(track, _coverTrack))
        {
            return;
        }

        _coverTrack = track;
        if (track is null)
        {
            SetArt(null, null);
            return;
        }

        try
        {
            // The old cover stays until the new one is there, so that the colours change once and not twice.
            var bytes = await _metadata.ReadCoverAsync(track.Path, CoverPixels);
            var (image, colors) = await Task.Run(() =>
            {
                var decoded = bytes is null ? null : EveryPlayer.Art.Decode(bytes, CoverPixels);
                return (decoded, decoded is null ? EveryPlayer.Art.ColorsFor(track) : EveryPlayer.Art.ColorsOf(decoded));
            });
            if (ReferenceEquals(track, _coverTrack) && !IsExiting)
            {
                SetArt(image, colors);
                StateChanged?.Invoke();
            }
        }
        catch (Exception e)
        {
            Log.Error("cover art", e);
        }
    }

    internal void SetArt(ImageSource? cover, CoverColors? colors)
    {
        Cover = cover;
        Palette = colors;
        Art = cover is not null ? EveryPlayer.Art.Picture(cover) : colors is { } c ? EveryPlayer.Art.Placeholder(c) : null;
    }

    // ---- taskbar bar ----------------------------------------------------------------------------------

    /// <summary>The player has one place on the taskbar: the bar, or the usual button when there is no bar.</summary>
    private void UpdateTaskbarButton()
    {
        if (_window is not null && !IsExiting && _window.ShowInTaskbar == (_bar is not null))
        {
            _window.ShowInTaskbar = _bar is null;
        }
    }

    private void UpdateLayout()
    {
        if (IsExiting)
        {
            return;
        }

        // Theme changes are rare; look every couple of seconds.
        if (_layoutTicks++ % 7 == 0 && Theme.Refresh())
        {
            StateChanged?.Invoke();
        }

        var layout = TaskbarLocator.Find();
        _layout = layout ?? _layout;
        if (layout is not { } found || !_settings.BarVisible)
        {
            CloseBar();
            UpdateTaskbarButton();
            return;
        }

        if (_bar is null || _barOwner != found.Hwnd)
        {
            // First show, or Explorer restarted and the taskbar is a new window.
            CloseBar();
            var bar = new BarWindow(this);
            bar.Closed += (_, _) =>
            {
                if (ReferenceEquals(_bar, bar))
                {
                    _bar = null;
                    _barOwner = IntPtr.Zero;
                }
            };
            _bar = bar;
            _barOwner = found.Hwnd;
            _barRect = ComputeBarRect(found);
            bar.ShowOwnedBy(found.Hwnd, _barRect);
            UpdateTaskbarButton();
            return;
        }

        if (_bar.IsDragging)
        {
            return;
        }

        // Compare with where the window really is: a DPI change or the shell can move it behind our back.
        var rect = ComputeBarRect(found);
        if (rect != _barRect || rect != _bar.CurrentBounds)
        {
            _barRect = rect;
            _bar.ApplyBounds(rect);
        }

        _bar.EnsureAboveTaskbar();
    }

    private Native.RECT ComputeBarRect(TaskbarLayout layout)
    {
        var width = (int)Math.Round(_settings.ShownBarWidth * layout.Scale);
        var gap = (int)Math.Round((_settings.BarOffset ?? DefaultGapDip) * layout.Scale);
        var left = Math.Max(layout.Bounds.Left, layout.AnchorX - gap - width);
        if (_settings.BarOffset is null)
        {
            // Only while the player picks the place itself. Where the user has dragged the bar, it stays.
            left = TaskbarLocator.StepAside(left, width, gap, layout.Bounds.Left, layout.Strips);
        }

        return new Native.RECT(left, layout.Bounds.Top, left + width, layout.Bounds.Bottom);
    }

    private void CloseBar()
    {
        var bar = _bar;
        _bar = null;
        _barOwner = IntPtr.Zero;
        _barRect = default;
        try
        {
            bar?.Close();
        }
        catch (InvalidOperationException)
        {
            // Already closing (the taskbar that owned it was destroyed).
        }
    }
}
