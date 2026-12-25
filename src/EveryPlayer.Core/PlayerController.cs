namespace EveryPlayer.Core;

public sealed class TrackFailedEventArgs(Track track, string message) : EventArgs
{
    public Track Track { get; } = track;

    public string Message { get; } = message;
}

/// <summary>
/// Ties the playlist to the audio engine: what happens on play/pause/next/previous, when a track ends, and when
/// a file turns out to be unplayable. Lives on one thread (the UI thread); engine events are marshalled onto it.
/// </summary>
public sealed class PlayerController : IDisposable
{
    /// <summary>Previous restarts the current track when it has played longer than this.</summary>
    public static readonly TimeSpan RestartThreshold = TimeSpan.FromSeconds(3);

    private readonly IAudioEngine _engine;
    private readonly IMetadataReader? _metadata;
    private readonly SynchronizationContext? _context;
    private readonly Queue<Track> _metadataQueue = new();
    private bool _metadataRunning;
    private bool _disposed;

    private Track? _loaded;
    private int _token;
    private TimeSpan _pendingPosition;
    private int _failStreak;

    public PlayerController(
        IAudioEngine engine,
        Playlist playlist,
        IMetadataReader? metadata = null,
        SynchronizationContext? context = null)
    {
        _engine = engine;
        _metadata = metadata;
        _context = context;
        Playlist = playlist;

        _engine.StateChanged += () => Post(RaiseStateChanged);
        _engine.MediaOpened += token => Post(() => OnOpened(token));
        _engine.MediaEnded += token => Post(() => OnEnded(token));
        _engine.MediaFailed += (token, message) => Post(() => OnFailed(token, message));
        _engine.NextRequested += () => Post(Next);
        _engine.PreviousRequested += () => Post(Previous);
        Playlist.CurrentChanged += OnCurrentChanged;
    }

    /// <summary>The list that is being played.</summary>
    public Playlist Playlist { get; private set; }

    private void OnCurrentChanged(object? sender, EventArgs e) => RaiseStateChanged();

    /// <summary>Goes on in another list, with the same shuffle and repeat. What is playing stops unless a track is started next.</summary>
    public void UseList(Playlist list)
    {
        if (ReferenceEquals(list, Playlist))
        {
            return;
        }

        var old = Playlist;
        old.CurrentChanged -= OnCurrentChanged;
        list.Repeat = old.Repeat;
        list.Shuffle = old.Shuffle;
        Playlist = list;
        list.CurrentChanged += OnCurrentChanged;
        old.Deselect();
    }

    /// <summary>Plays a track of a list, which becomes the one that is being played.</summary>
    public void Play(Track track, Playlist list)
    {
        if (list.Tracks.Contains(track))
        {
            UseList(list);
            Play(track);
        }
    }

    public Track? Current => Playlist.Current;

    public bool IsPlaying => _engine.IsPlaying;

    /// <summary>True when the current track is the one the engine holds (as opposed to merely selected).</summary>
    private bool IsLoaded => _loaded is not null && ReferenceEquals(_loaded, Playlist.Current);

    public TimeSpan Position => IsLoaded ? _engine.Position : _pendingPosition;

    public TimeSpan Duration
    {
        get
        {
            if (IsLoaded && _engine.HasMedia && _engine.Duration > TimeSpan.Zero)
            {
                return _engine.Duration;
            }

            return Playlist.Current?.Duration ?? TimeSpan.Zero;
        }
    }

    public double Volume
    {
        get => _engine.Volume;
        set
        {
            var v = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
            _engine.Volume = v;
            if (v > 0 && _engine.IsMuted)
            {
                _engine.IsMuted = false;
            }

            VolumeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsMuted
    {
        get => _engine.IsMuted;
        set
        {
            _engine.IsMuted = value;
            VolumeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public const double MinSpeed = 0.5;
    public const double MaxSpeed = 2;

    /// <summary>1 is normal. The pitch stays the same.</summary>
    public double Speed
    {
        get => _engine.Speed;
        set
        {
            _engine.Speed = double.IsFinite(value) ? Math.Clamp(Math.Round(value, 2), MinSpeed, MaxSpeed) : 1;
            RaiseStateChanged();
        }
    }

    /// <summary>The part of the current track that is played over and over: from A to B. Forgotten with the track.</summary>
    public TimeSpan? LoopStart { get; private set; }

    public TimeSpan? LoopEnd { get; private set; }

    public bool IsLooping => LoopStart is not null && LoopEnd is not null;

    private static readonly TimeSpan ShortestLoop = TimeSpan.FromMilliseconds(300);
    private long _loopedAt;

    /// <summary>One button for all: the first press marks A, the second B, the third ends the repetition.</summary>
    public void NextLoopStep()
    {
        if (LoopStart is null)
        {
            SetLoopStart();
        }
        else if (LoopEnd is null)
        {
            SetLoopEnd();
        }
        else
        {
            ClearLoop();
        }
    }

    /// <summary>A is here. A B that is not behind it is forgotten.</summary>
    public void SetLoopStart()
    {
        if (Current is null or { IsLive: true })
        {
            return;
        }

        LoopStart = Position;
        LoopEnd = LoopEnd - Position >= ShortestLoop ? LoopEnd : null;
        RaiseStateChanged();
    }

    /// <summary>B is here, and the music goes back to A. Without an A it is the beginning.</summary>
    public void SetLoopEnd()
    {
        var from = LoopStart ?? TimeSpan.Zero;
        if (Current is null or { IsLive: true } || Position - from < ShortestLoop)
        {
            return;
        }

        (LoopStart, LoopEnd) = (from, Position);
        Seek(from);
    }

    public void ClearLoop()
    {
        if (LoopStart is not null || LoopEnd is not null)
        {
            LoopStart = LoopEnd = null;
            RaiseStateChanged();
        }
    }

    /// <summary>To be called often while <see cref="IsLooping"/>: goes back to A once B is reached.</summary>
    public void CheckLoop()
    {
        // Until a jump has arrived, the engine still reports the old place.
        if (LoopStart is { } a && LoopEnd is { } b && IsLoaded && IsPlaying && Position >= b
            && System.Diagnostics.Stopwatch.GetElapsedTime(_loopedAt) > ShortestLoop)
        {
            _loopedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            Seek(a);
        }
    }

    /// <summary>
    /// The file that will follow the current track without anybody doing anything, if the end of this one can blend into it.
    /// </summary>
    public Track? Following => StopAfterCurrent || IsLooping ? null : Playlist.PeekNext();

    /// <summary>Stop when the current track has ended (once); the following track is then selected but not started.</summary>
    public bool StopAfterCurrent { get; set; }

    /// <summary>Play state, current track, position jump, or duration became known.</summary>
    public event EventHandler? StateChanged;

    public event EventHandler? VolumeChanged;

    public event EventHandler<TrackFailedEventArgs>? TrackFailed;

    /// <summary>Tag data finished loading for a batch of tracks (worth saving).</summary>
    public event EventHandler? MetadataLoaded;

    public void Play(Track track)
    {
        if (Playlist.Select(track))
        {
            _failStreak = 0;
            StartCurrent(autoPlay: true, TimeSpan.Zero);
        }
    }

    public void TogglePlayPause()
    {
        if (Playlist.Current is null)
        {
            if (Playlist.MoveNext(userInitiated: true))
            {
                StartCurrent(autoPlay: true, TimeSpan.Zero);
            }

            return;
        }

        if (!IsLoaded)
        {
            // Selected but not opened yet: a restored session, or the list just played through.
            _failStreak = 0;
            StartCurrent(autoPlay: true, _pendingPosition);
            return;
        }

        if (_engine.IsPlaying)
        {
            _engine.Pause();
        }
        else if (Playlist.Current.IsLive)
        {
            StartCurrent(autoPlay: true, TimeSpan.Zero); // back on air, not where the pause began
        }
        else
        {
            _engine.Play();
        }
    }

    public void Next()
    {
        if (Playlist.MoveNext(userInitiated: true))
        {
            _failStreak = 0;
            StartCurrent(autoPlay: true, TimeSpan.Zero);
        }
    }

    public void Previous()
    {
        if (Playlist.Current is not null && IsLoaded && _engine.Position > RestartThreshold)
        {
            Seek(TimeSpan.Zero);
            return;
        }

        if (Playlist.MovePrevious())
        {
            _failStreak = 0;
            StartCurrent(autoPlay: true, TimeSpan.Zero);
        }
    }

    public void Seek(TimeSpan position)
    {
        if (Playlist.Current is null)
        {
            return;
        }

        var duration = Duration;
        if (position < TimeSpan.Zero)
        {
            position = TimeSpan.Zero;
        }
        else if (duration > TimeSpan.Zero && position > duration)
        {
            position = duration;
        }

        if (IsLoaded)
        {
            _engine.Position = position;
        }

        _pendingPosition = position;
        RaiseStateChanged();
    }

    /// <summary>Selects a track without opening it; the first Play resumes from <paramref name="position"/>.</summary>
    public void RestoreSession(Track? track, TimeSpan position)
    {
        if (track is not null && Playlist.Select(track))
        {
            _loaded = null;
            _pendingPosition = position < TimeSpan.Zero ? TimeSpan.Zero : position;
            RaiseStateChanged();
        }
    }

    /// <summary>
    /// Adds files to the playlist. With <paramref name="play"/> the first of them starts right away; otherwise
    /// playback is left alone (an empty player just gets its first track selected).
    /// </summary>
    /// <param name="to">The list to add to, when it is not the one being played.</param>
    public IReadOnlyList<Track> AddPaths(IEnumerable<string> files, bool play, Playlist? to = null)
    {
        to ??= Playlist;
        var tracks = to.Add(files);
        QueueMetadata(tracks);
        if (tracks.Count == 0)
        {
            return tracks;
        }

        if (play)
        {
            Play(tracks[0], to);
        }
        else if (Playlist.Current is null && ReferenceEquals(to, Playlist))
        {
            Playlist.Select(tracks[0]);
        }

        return tracks;
    }

    /// <summary>
    /// Queues files right after the current track without disturbing it. In an empty player "next" means now,
    /// so the first one starts.
    /// </summary>
    public IReadOnlyList<Track> PlayNext(IEnumerable<string> files)
    {
        if (Playlist.Current is null)
        {
            return AddPaths(files, play: true);
        }

        var tracks = Playlist.QueueNext(files);
        QueueMetadata(tracks);
        return tracks;
    }

    public void Remove(IEnumerable<Track> tracks, Playlist? from = null)
    {
        if (from is not null && !ReferenceEquals(from, Playlist))
        {
            foreach (var t in tracks.ToList())
            {
                from.Remove(t);
            }

            return;
        }

        var wasPlaying = IsPlaying;
        var currentRemoved = false;
        foreach (var t in tracks.ToList())
        {
            currentRemoved |= Playlist.Remove(t);
        }

        if (!currentRemoved)
        {
            return;
        }

        if (Playlist.Current is not null && wasPlaying)
        {
            StartCurrent(autoPlay: true, TimeSpan.Zero);
        }
        else
        {
            Unload();
        }
    }

    /// <summary>Lets go of the files while something is done with them, then goes on where the music was.</summary>
    public async Task WithFilesFreeAsync(IReadOnlyCollection<string> files, Func<Task> work)
    {
        var track = _loaded;
        if (track?.File is not { } file || !files.Contains(file, StringComparer.OrdinalIgnoreCase))
        {
            await work();
            return;
        }

        var (position, playing, a, b) = (Position, IsPlaying, LoopStart, LoopEnd);
        _engine.Close();
        _token = 0;
        try
        {
            await work();
        }
        finally
        {
            // Unless the user has gone on to something else in the meantime.
            if (_token == 0 && !_disposed && ReferenceEquals(track, _loaded) && ReferenceEquals(track, Playlist.Current))
            {
                (LoopStart, LoopEnd) = (a, b);
                StartCurrent(playing, position);
            }
        }
    }

    public void Clear()
    {
        Playlist.Clear();
        Unload();
    }

    /// <summary>Reads tags in the background for tracks that do not have them yet.</summary>
    public void QueueMetadata(IEnumerable<Track> tracks)
    {
        if (_metadata is null)
        {
            return;
        }

        foreach (var t in tracks)
        {
            if (!t.MetadataLoaded)
            {
                _metadataQueue.Enqueue(t);
            }
        }

        PumpMetadata();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _metadataQueue.Clear();
        _engine.Dispose();
    }

    private void StartCurrent(bool autoPlay, TimeSpan startAt)
    {
        var track = Playlist.Current;
        if (track is null)
        {
            return;
        }

        if (!ReferenceEquals(track, _loaded))
        {
            LoopStart = LoopEnd = null;
        }

        _loaded = track;
        _pendingPosition = startAt;
        _token = _engine.Open(track.Path, autoPlay, startAt);
        RaiseStateChanged();
    }

    private void Unload()
    {
        _engine.Close();
        _loaded = null;
        LoopStart = LoopEnd = null;
        _token = 0;
        _pendingPosition = TimeSpan.Zero;
        RaiseStateChanged();
    }

    private void OnOpened(int token)
    {
        if (token != _token || _loaded is null)
        {
            return;
        }

        _failStreak = 0;
        _loaded.Failed = false;
        var duration = _engine.Duration;
        if (duration > TimeSpan.Zero)
        {
            _loaded.Duration = duration;
        }

        RaiseStateChanged();
    }

    private void OnEnded(int token)
    {
        if (token != _token)
        {
            return;
        }

        if (IsLooping)
        {
            StartCurrent(autoPlay: true, LoopStart!.Value); // B is the very end
            return;
        }

        if (Playlist.MoveNext(userInitiated: false))
        {
            if (StopAfterCurrent)
            {
                StopAfterCurrent = false;
                Unload();
                return;
            }

            StartCurrent(autoPlay: true, TimeSpan.Zero);
        }
        else
        {
            // Played through: rewind to the top and wait for the user.
            StopAfterCurrent = false;
            Playlist.MoveToStart();
            Unload();
        }
    }

    private void OnFailed(int token, string message)
    {
        if (token != _token || _loaded is null)
        {
            return;
        }

        var failed = _loaded;
        failed.Failed = true;
        TrackFailed?.Invoke(this, new TrackFailedEventArgs(failed, message));

        // Skip over broken files, but stop once every track in a row has failed (e.g. a drive went away).
        _failStreak++;
        if (_failStreak < Playlist.Tracks.Count && Playlist.MoveNextAfterFailure())
        {
            StartCurrent(autoPlay: true, TimeSpan.Zero);
        }
        else
        {
            Unload();
        }
    }

    private async void PumpMetadata()
    {
        if (_metadataRunning || _metadata is null)
        {
            return;
        }

        _metadataRunning = true;
        var any = false;
        try
        {
            while (!_disposed && _metadataQueue.TryDequeue(out var track))
            {
                if (track.MetadataLoaded)
                {
                    continue;
                }

                try
                {
                    var data = await _metadata.ReadAsync(track.Path);
                    if (data is not null)
                    {
                        if (!string.IsNullOrWhiteSpace(data.Title))
                        {
                            track.Title = data.Title;
                        }

                        track.Artist = data.Artist ?? "";
                        track.Album = data.Album ?? "";
                        if (data.Duration > TimeSpan.Zero)
                        {
                            track.Duration = data.Duration;
                        }
                    }
                }
                catch (Exception)
                {
                    // Unreadable tags are not an error; the file name stays as the title.
                }

                track.MetadataLoaded = true;
                any = true;
                if (ReferenceEquals(track, Playlist.Current))
                {
                    RaiseStateChanged();
                }
            }
        }
        finally
        {
            _metadataRunning = false;
            if (any && !_disposed)
            {
                MetadataLoaded?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void RaiseStateChanged()
    {
        if (!_disposed)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Post(Action action)
    {
        if (_context is null)
        {
            action();
        }
        else
        {
            _context.Post(static state => ((Action)state!)(), action);
        }
    }
}
