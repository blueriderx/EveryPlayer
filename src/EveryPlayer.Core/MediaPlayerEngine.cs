using FFmpegInteropX;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace EveryPlayer.Core;

/// <summary>
/// Playback through the media player built into Windows, which registers with the system media controls, so
/// keyboard media keys and the Windows media flyout work without extra code. Formats Windows does not decode
/// go through FFmpeg, which feeds the same player.
/// </summary>
public sealed class MediaPlayerEngine : IAudioEngine, IVideoSource
{
    private readonly MediaPlayer _player;
    private readonly object _gate = new();

    private int _generation;      // bumped by every Open/Close
    private bool _itemReady;      // the player's source belongs to _generation
    private bool _opened;
    private bool _wantPlaying;
    private bool _disposed;
    private string _path = "";
    private TimeSpan _startAt;
    private IDisposable? _source;
    private readonly Queue<Func<Task<Opened>>> _candidates = new(); // ways to open the current file that are still untried
    private string? _equalizer; // the filters, or null while it is off
    private bool _reopening; // the same track again, to send it through another decoder
    private TimeSpan? _end; // where the last sound is over, when the silence after it is to be left out
    private readonly Timer _endTimer;
    private bool _skipSilence;
    private TimeSpan _endEarlyBy;
    private bool _levelling;
    private double _volume = 1; // what the user has set
    private double _gain = 1; // what makes this track as loud as the others
    private double _fadeLevel = 1;
    private double _speed = 1;
    private readonly object _frameGate = new(); // copying takes milliseconds; the other lock must stay quick
    private VideoFrames? _frames;

    /// <summary>A file or address, ready for the player. The source has to live as long as the item plays.</summary>
    private readonly record struct Opened(MediaPlaybackItem Item, IDisposable Source);

    public MediaPlayerEngine()
    {
        _player = new MediaPlayer
        {
            AutoPlay = false,
            AudioCategory = MediaPlayerAudioCategory.Media,

            // We draw the pictures of videos ourselves. Without anything to draw on, video would not even start.
            IsVideoFrameServerEnabled = true,
        };

        _endTimer = new Timer(_ => CheckEnd());
        var commands = _player.CommandManager;
        commands.IsEnabled = true;
        commands.NextBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        commands.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        commands.NextReceived += (_, e) =>
        {
            e.Handled = true;
            NextRequested?.Invoke();
        };
        commands.PreviousReceived += (_, e) =>
        {
            e.Handled = true;
            PreviousRequested?.Invoke();
        };

        _player.MediaOpened += OnMediaOpened;
        _player.MediaEnded += OnMediaEnded;
        _player.MediaFailed += OnMediaFailed;
        _player.VideoFrameAvailable += OnVideoFrame;
        _player.PlaybackSession.PlaybackStateChanged += OnPlaybackStateChanged;
    }

    /// <summary>What the Windows media flyout shows for something that has no tags to read (radio): title and artist.</summary>
    public Func<string, (string Title, string Artist)>? Describe { get; set; }

    /// <summary>
    /// Turns the published address of a station into the one to play right now. Asked every time, because many
    /// stations hand out addresses that are only good for some hours.
    /// </summary>
    public Func<string, Task<string>>? Resolve { get; set; }

    /// <summary>Leaves out the silence at the beginning and the end of music files.</summary>
    public bool SkipSilence
    {
        get => _skipSilence;
        set
        {
            _skipSilence = value;
            WatchEnd();
        }
    }

    /// <summary>Says "ended" this long before the end, so that the next track can blend in; the sound goes on until <see cref="Close"/>.</summary>
    public TimeSpan EndEarlyBy
    {
        get => _endEarlyBy;
        set
        {
            _endEarlyBy = value;
            WatchEnd();
        }
    }

    /// <summary>Only when something follows. Otherwise the track plays to its end.</summary>
    public bool MayEndEarly { get; set; }

    /// <summary>The current track has said that it is over, but can still be heard.</summary>
    public bool EndedEarly { get; private set; }

    /// <summary>Whether the media keys and the Windows media flyout belong to this player.</summary>
    public bool CommandsEnabled
    {
        get => _player.CommandManager.IsEnabled;
        set => _player.CommandManager.IsEnabled = value;
    }

    /// <summary>Plays every file at the same loudness, by the volume alone.</summary>
    public bool Levelling
    {
        get => _levelling;
        set
        {
            if (_levelling != value)
            {
                _levelling = value;
                Level(_path, _generation);
            }
        }
    }

    /// <summary>How much of the volume is left during a fade, 0..1.</summary>
    public double FadeLevel
    {
        get => _fadeLevel;
        set
        {
            _fadeLevel = value;
            ApplyVolume();
        }
    }

    /// <summary>1 is normal. The pitch stays the same. Has no effect on what is live.</summary>
    public double Speed
    {
        get => _speed;
        set
        {
            _speed = value;
            if (HasMedia)
            {
                ApplySpeed(_player.PlaybackSession);
            }
        }
    }

    private void ApplySpeed(MediaPlaybackSession session)
    {
        try
        {
            session.PlaybackRate = Track.Finite(session.NaturalDuration) > TimeSpan.Zero ? _speed : 1;
        }
        catch (Exception)
        {
            // Some streams cannot be played at another speed.
        }
    }

    private void ApplyVolume()
    {
        if (!_disposed)
        {
            _player.Volume = Math.Clamp(_volume * _gain * _fadeLevel, 0, 1);
        }
    }

    /// <summary>Finds out how loud the track is, and turns it up or down. Usually known before it starts.</summary>
    private async void Level(string path, int generation)
    {
        var gain = 1.0;
        if (_levelling && path.Length > 0)
        {
            gain = Loudness.Gain(await MeasureAsync(path).ConfigureAwait(false));
        }

        // Before the first sound at once, later gently.
        for (var step = _opened && _levelling ? 20 : 1; step > 0; step--)
        {
            lock (_gate)
            {
                if (generation != _generation || _disposed)
                {
                    return;
                }

                _gain += (gain - _gain) / step;
                ApplyVolume();
            }

            if (step > 1)
            {
                await Task.Delay(50).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The loudness of a playlist entry; null for what comes from the internet.</summary>
    public static Task<double?> MeasureAsync(string path)
    {
        if (Loudness.Known(path) is { } known)
        {
            return Task.FromResult<double?>(known);
        }

        return FileOf(path) is { } sound
            ? Task.Run<double?>(() => Loudness.Of(path, sound.File, sound.Start, sound.End))
            : Task.FromResult<double?>(null);
    }

    /// <summary>
    /// The gains of the ten bands, or null for the sound as it is. Works on everything this engine plays; the track that
    /// is playing changes right away.
    /// </summary>
    public void SetEqualizer(IReadOnlyList<double>? gains)
    {
        var filters = gains is null ? null : Equalizer.Filters(gains);
        lock (_gate)
        {
            if (_disposed || filters == _equalizer)
            {
                return;
            }

            _equalizer = filters;
            if (!_itemReady)
            {
                return; // whatever is being opened asks for the filters when it is ready
            }

            if (_source is FFmpegMediaSource source && (WebMedia.IsWeb(_path) || MediaFiles.IsVideo(_path)))
            {
                ApplyEqualizer(source); // heard after a second or two, but nothing is interrupted
                return;
            }
        }

        Reopen();
    }

    /// <summary>What is decoding the current track, for tests.</summary>
    internal string SourceName => _source?.GetType().Name ?? "";

    private void ApplyEqualizer(FFmpegMediaSource source)
    {
        if (_equalizer is null)
        {
            source.ClearFFmpegAudioFilters();
        }
        else
        {
            source.SetFFmpegAudioFilters(_equalizer);
        }
    }

    /// <summary>Goes on at the same place with the filters that are set now. It takes a tenth of a second, whereas
    /// changing them in place is only heard when the sound that is already waiting has been played.</summary>
    private void Reopen()
    {
        int generation;
        string path;
        lock (_gate)
        {
            if (_disposed || !_opened)
            {
                return;
            }

            path = _path;
            generation = _generation;
            _startAt = WebMedia.IsWeb(path) ? TimeSpan.Zero : _player.PlaybackSession.Position;
            _itemReady = false;
            _opened = false;
            _reopening = true;
            _candidates.Clear();
            foreach (var candidate in Candidates(path))
            {
                _candidates.Enqueue(candidate);
            }
        }

        _ = OpenAsync(path, generation, "");
    }

    public event Action? FrameAvailable;

    public (int Width, int Height) VideoSize
    {
        get
        {
            lock (_gate)
            {
                if (!_opened || _disposed)
                {
                    return default;
                }
            }

            var session = _player.PlaybackSession;
            return ((int)session.NaturalVideoWidth, (int)session.NaturalVideoHeight);
        }
    }

    public bool CopyFrame(byte[] pixels, int width, int height)
    {
        lock (_frameGate)
        {
            if (!_opened || _disposed)
            {
                return false;
            }

            try
            {
                _frames ??= new VideoFrames();
                _frames.Copy(_player, pixels, width, height);
                return true;
            }
            catch (Exception)
            {
                // The graphics device was reset (driver update, remote desktop): start over with the next frame.
                _frames?.Dispose();
                _frames = null;
                return false;
            }
        }
    }

    public event Action? StateChanged;

    public event Action<int>? MediaOpened;

    public event Action<int>? MediaEnded;

    public event Action<int, string>? MediaFailed;

    public event Action? NextRequested;

    public event Action? PreviousRequested;

    public bool IsPlaying
    {
        get
        {
            lock (_gate)
            {
                return _wantPlaying;
            }
        }
    }

    public bool HasMedia
    {
        get
        {
            lock (_gate)
            {
                return _opened;
            }
        }
    }

    public TimeSpan Position
    {
        get
        {
            lock (_gate)
            {
                if (!_opened || _disposed)
                {
                    return _startAt;
                }
            }

            return _player.PlaybackSession.Position;
        }

        set
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                if (!_opened)
                {
                    _startAt = value;
                    return;
                }

                if (value >= _end)
                {
                    _end = null; // the user wants to hear what is there
                }
            }

            _player.PlaybackSession.Position = value;
        }
    }

    public TimeSpan Duration
    {
        get
        {
            lock (_gate)
            {
                if (!_opened || _disposed)
                {
                    return TimeSpan.Zero;
                }
            }

            return Track.Finite(_player.PlaybackSession.NaturalDuration);
        }
    }

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            ApplyVolume();
        }
    }

    public bool IsMuted
    {
        get => !_disposed && _player.IsMuted;
        set
        {
            if (!_disposed)
            {
                _player.IsMuted = value;
            }
        }
    }

    public int Open(string path, bool autoPlay, TimeSpan startAt)
    {
        int generation;
        lock (_gate)
        {
            if (_disposed)
            {
                return 0;
            }

            generation = ++_generation;
            _itemReady = false;
            _opened = false;
            _wantPlaying = autoPlay;
            _startAt = startAt;
            _reopening = false;
            _end = null;
            EndedEarly = false;
            _gain = Loudness.Gain(_levelling ? Loudness.Known(path) : null);
            _candidates.Clear();
            foreach (var candidate in Candidates(path))
            {
                _candidates.Enqueue(candidate);
            }
        }

        // Silence the previous track now; its file is replaced as soon as the new one is resolved.
        _player.Pause();
        ApplyVolume();
        _ = OpenAsync(path, generation, "");
        StateChanged?.Invoke();
        return generation;
    }

    public void Play()
    {
        bool opened;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _wantPlaying = true;
            opened = _opened;
        }

        if (opened)
        {
            _player.Play();
        }

        StateChanged?.Invoke();
    }

    public void Pause()
    {
        bool opened;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _wantPlaying = false;
            opened = _opened;
        }

        if (opened)
        {
            _player.Pause();
        }

        StateChanged?.Invoke();
    }

    public void Close()
    {
        IDisposable? old;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _generation++;
            _itemReady = false;
            _opened = false;
            _wantPlaying = false;
            _startAt = TimeSpan.Zero;
            _end = null;
            EndedEarly = false;
            _candidates.Clear();
            old = _source;
            _source = null;
        }

        _player.Source = null;
        old?.Dispose();
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        IDisposable? old;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _generation++;
            _candidates.Clear();
            _itemReady = false;
            _opened = false;
            _wantPlaying = false;
            old = _source;
            _source = null;
        }

        _endTimer.Dispose();
        _player.MediaOpened -= OnMediaOpened;
        _player.MediaEnded -= OnMediaEnded;
        _player.MediaFailed -= OnMediaFailed;
        _player.VideoFrameAvailable -= OnVideoFrame;
        _player.PlaybackSession.PlaybackStateChanged -= OnPlaybackStateChanged;
        lock (_frameGate)
        {
            _player.Dispose();
            old?.Dispose();
            _frames?.Dispose();
        }
    }

    /// <summary>The ways to open a path, best first. When one turns out not to work, the next is tried.</summary>
    private IEnumerable<Func<Task<Opened>>> Candidates(string path)
    {
        if (WebMedia.IsWeb(path))
        {
            Task<string>? address = null;
            return [() => OpenWeb(first: true), () => OpenWeb(first: false)];

            async Task<Opened> OpenWeb(bool first)
            {
                var url = await (address ??= Resolve?.Invoke(path) ?? Task.FromResult(path)).ConfigureAwait(false);

                // Windows adapts the quality of HLS streams to the connection.
                var hls = _equalizer is null && new Uri(url).AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
                if (hls != first)
                {
                    return await OpenFFmpeg(FFmpegMediaSource.CreateFromUriAsync(url, WebConfig()), null).ConfigureAwait(false);
                }

                var source = MediaSource.CreateFromUri(new Uri(url));
                return new Opened(new MediaPlaybackItem(source), source);
            }
        }

        var file = path;
        CueTrack? clip = null;
        if (CueSheet.IsTrackPath(path))
        {
            clip = CueSheet.Find(path)?.Track;
            file = clip?.File ?? path;
        }

        Func<Task<Opened>> byFFmpeg = () => OpenFFmpeg(FFmpegMediaSource.CreateFromFileAsync(file, Config()), clip);
        Func<Task<Opened>> byWindows = async () =>
        {
            // Going through StorageFile (rather than a file:// URI) keeps names with '#', '%' or non-ASCII
            // characters working.
            var source = MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(file).AsTask().ConfigureAwait(false));
            var item = clip is null ? new MediaPlaybackItem(source)
                : clip.End is { } end ? new MediaPlaybackItem(source, clip.Start, end - clip.Start)
                : new MediaPlaybackItem(source, clip.Start);
            return new Opened(item, source);
        };
        return _equalizer is null && MediaFiles.PrefersWindows(file) ? [byWindows, byFFmpeg] : [byFFmpeg, byWindows];

        static async Task<Opened> OpenFFmpeg(IAsyncOperation<FFmpegMediaSource> opening, CueTrack? clip)
        {
            var source = await opening.AsTask().ConfigureAwait(false);
            var item = clip is null ? source.CreateMediaPlaybackItem()
                : clip.End is { } end ? source.CreateMediaPlaybackItem(clip.Start, end - clip.Start)
                : source.CreateMediaPlaybackItem(clip.Start);
            return new Opened(item, source);
        }

        MediaSourceConfig Config()
        {
            var config = new MediaSourceConfig();
            if (_equalizer is { } filters)
            {
                config.Audio.FFmpegAudioFilters = filters;
            }

            return config;
        }

        MediaSourceConfig WebConfig()
        {
            const string tenSeconds = "10000000"; // in microseconds; without it a dead server is waited for forever
            var config = Config();
            config.FFmpegOptions["rw_timeout"] = tenSeconds;
            config.FFmpegOptions["reconnect"] = "1";
            config.FFmpegOptions["reconnect_streamed"] = "1";
            config.FFmpegOptions["reconnect_delay_max"] = "5";
            return config;
        }
    }

    private async Task OpenAsync(string path, int generation, string problem)
    {
        while (true)
        {
            Func<Task<Opened>>? open;
            lock (_gate)
            {
                if (generation != _generation || _disposed)
                {
                    return;
                }

                if (!_candidates.TryDequeue(out open))
                {
                    _wantPlaying = false;
                    _itemReady = false;
                }

                _path = path;
            }

            if (open is null)
            {
                MediaFailed?.Invoke(generation, problem);
                StateChanged?.Invoke();
                return;
            }

            try
            {
                var opened = await open().ConfigureAwait(false);
                var loudness = _levelling && !_reopening ? MeasureAsync(path) : Task.FromResult<double?>(null);
                var intro = await SilenceBeforeAsync(path).ConfigureAwait(false);
                await Task.WhenAny(loudness, Task.Delay(700)).ConfigureAwait(false);
                IDisposable? old;
                lock (_gate)
                {
                    if (generation != _generation || _disposed)
                    {
                        opened.Source.Dispose();
                        return;
                    }

                    if (_startAt == TimeSpan.Zero && !_reopening)
                    {
                        _startAt = intro;
                    }

                    if (_equalizer is not null && opened.Source is FFmpegMediaSource source)
                    {
                        ApplyEqualizer(source);
                    }

                    old = _source;
                    _source = opened.Source;
                    _itemReady = true;
                    _player.Source = opened.Item;
                }

                old?.Dispose();
                if (!_reopening)
                {
                    Level(path, generation);
                }

                await ApplyDisplayPropertiesAsync(opened.Item, path).ConfigureAwait(false);
                return;
            }
            catch (Exception e)
            {
                if (problem.Length == 0)
                {
                    problem = e.Message.ReplaceLineEndings(" ").Trim(); // the first one is from the likeliest way
                }
            }
        }
    }

    private static (string File, TimeSpan Start, TimeSpan? End)? SoundOf(string path)
    {
        // In a video there may be something to see while there is nothing to hear.
        return MediaFiles.IsVideo(path) ? null : FileOf(path);
    }

    private static (string File, TimeSpan Start, TimeSpan? End)? FileOf(string path)
    {
        return WebMedia.IsWeb(path) ? null : !CueSheet.IsTrackPath(path) ? (path, TimeSpan.Zero, null)
            : CueSheet.Find(path)?.Track is { } clip ? (clip.File, clip.Start, clip.End)
            : null;
    }

    private async Task<TimeSpan> SilenceBeforeAsync(string path)
    {
        if (!SkipSilence || SoundOf(path) is not { } sound)
        {
            return TimeSpan.Zero;
        }

        // It takes some milliseconds. A slow disk or network must not hold up the music, though.
        var search = Task.Run(() => Silence.Before(sound.File, sound.Start));
        return await Task.WhenAny(search, Task.Delay(500)).ConfigureAwait(false) == search && search.IsCompletedSuccessfully
            ? search.Result : TimeSpan.Zero;
    }

    private void FindEnd(string path, int generation, TimeSpan duration)
    {
        // A track of a cue sheet that is followed by another one ends inside the file; that place is not looked at.
        if (!SkipSilence || duration <= TimeSpan.Zero || SoundOf(path) is not { End: null } sound)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            var silence = Silence.After(sound.File, sound.Start + duration);
            lock (_gate)
            {
                if (silence > TimeSpan.Zero && silence < duration && generation == _generation && !_disposed)
                {
                    _end = duration - silence;
                }
            }
        });
    }

    private void WatchEnd()
    {
        if (!_disposed)
        {
            var interval = _skipSilence || _endEarlyBy > TimeSpan.Zero ? 50 : Timeout.Infinite;
            _endTimer.Change(interval, interval);
        }
    }

    private void CheckEnd()
    {
        int generation;
        lock (_gate)
        {
            if (_disposed || !_opened || !_itemReady || !_wantPlaying)
            {
                return;
            }

            var end = SkipSilence ? _end : null;
            var early = EarlyEnd(end);
            if ((early ?? end) is not { } due || _player.PlaybackSession.Position < due)
            {
                return;
            }

            _end = null;
            _wantPlaying = false;
            EndedEarly = early is not null;
            generation = _generation;
        }

        MediaEnded?.Invoke(generation);
        StateChanged?.Invoke();
    }

    /// <summary>Where the next track has to come in, or null when this one simply ends.</summary>
    private TimeSpan? EarlyEnd(TimeSpan? end)
    {
        if (!MayEndEarly || _endEarlyBy <= TimeSpan.Zero || SoundOf(_path) is null)
        {
            return null;
        }

        var last = end ?? Track.Finite(_player.PlaybackSession.NaturalDuration);
        var fade = _endEarlyBy * _speed; // in the time of the track
        return last > fade * 3 ? last - fade : null;
    }

    /// <summary>What the Windows media flyout and lock screen show for this track.</summary>
    private async Task ApplyDisplayPropertiesAsync(MediaPlaybackItem item, string path)
    {
        try
        {
            if (WebMedia.IsWeb(path) || CueSheet.IsTrackPath(path))
            {
                var (title, artist) = Describe?.Invoke(path) ?? (WebMedia.FallbackTitle(path), "");
                var names = item.GetDisplayProperties();
                names.Type = MediaPlaybackType.Music;
                names.MusicProperties.Title = title;
                names.MusicProperties.Artist = artist;
                item.ApplyDisplayProperties(names);
                return;
            }

            var file = await StorageFile.GetFileFromPathAsync(path).AsTask().ConfigureAwait(false);
            var music = await file.Properties.GetMusicPropertiesAsync().AsTask().ConfigureAwait(false);
            var display = item.GetDisplayProperties();
            display.Type = MediaPlaybackType.Music;
            display.MusicProperties.Title = Track.ShowFileNames || string.IsNullOrWhiteSpace(music.Title)
                ? Path.GetFileNameWithoutExtension(path)
                : music.Title;
            display.MusicProperties.Artist = music.Artist ?? "";
            display.MusicProperties.AlbumTitle = music.Album ?? "";

            try
            {
                var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.MusicView, 300).AsTask().ConfigureAwait(false);
                if (thumbnail is { Type: ThumbnailType.Image })
                {
                    display.Thumbnail = RandomAccessStreamReference.CreateFromStream(thumbnail);
                }
            }
            catch (Exception)
            {
                // No cover art is fine.
            }

            item.ApplyDisplayProperties(display);
        }
        catch (Exception)
        {
            // Display info is a nicety; playback does not depend on it.
        }
    }

    private void OnVideoFrame(MediaPlayer sender, object args) => FrameAvailable?.Invoke();

    private bool TryGetGeneration(out int generation)
    {
        lock (_gate)
        {
            generation = _generation;
            return _itemReady && !_disposed;
        }
    }

    private void OnMediaOpened(MediaPlayer sender, object args)
    {
        int generation;
        TimeSpan startAt;
        bool play;
        lock (_gate)
        {
            if (!_itemReady || _disposed)
            {
                return;
            }

            generation = _generation;
            _opened = true;
            startAt = _startAt;
            play = _wantPlaying;
        }

        try
        {
            if (startAt > TimeSpan.Zero)
            {
                var duration = sender.PlaybackSession.NaturalDuration;
                if (duration <= TimeSpan.Zero || startAt < duration)
                {
                    sender.PlaybackSession.Position = startAt;
                }
            }

            ApplySpeed(sender.PlaybackSession);
            if (play)
            {
                sender.Play();
            }
        }
        catch (Exception)
        {
            // The player was closed underneath us; the next Open sorts it out.
        }

        FindEnd(_path, generation, Track.Finite(sender.PlaybackSession.NaturalDuration));
        MediaOpened?.Invoke(generation);
        StateChanged?.Invoke();
    }

    private void OnMediaEnded(MediaPlayer sender, object args)
    {
        if (!TryGetGeneration(out var generation))
        {
            return;
        }

        lock (_gate)
        {
            _wantPlaying = false;
        }

        MediaEnded?.Invoke(generation);
        StateChanged?.Invoke();
    }

    private void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        if (!TryGetGeneration(out var generation))
        {
            return;
        }

        string path;
        bool retry;
        lock (_gate)
        {
            // Never opened: maybe another decoder can. If it broke off in the middle, that is the end of it.
            retry = !_opened && _candidates.Count > 0;
            path = _path;
            _wantPlaying &= retry;
            _opened = false;
            _itemReady = false;
        }

        var detail = string.IsNullOrWhiteSpace(args.ErrorMessage) ? args.Error.ToString() : args.ErrorMessage.Trim();
        if (retry)
        {
            _ = Task.Run(() => OpenAsync(path, generation, detail));
            return;
        }

        MediaFailed?.Invoke(generation, detail);
        StateChanged?.Invoke();
    }

    private void OnPlaybackStateChanged(MediaPlaybackSession sender, object args)
    {
        // Follow pauses and resumes that did not come from us (media keys, the Windows media flyout).
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_opened && _itemReady)
            {
                try
                {
                    switch (sender.PlaybackState)
                    {
                        case MediaPlaybackState.Playing:
                            _wantPlaying = true;
                            break;
                        case MediaPlaybackState.Paused:
                            _wantPlaying = false;
                            break;
                    }
                }
                catch (Exception)
                {
                    // The session went away while the event was in flight; nothing to follow.
                    return;
                }
            }
        }

        StateChanged?.Invoke();
    }
}
