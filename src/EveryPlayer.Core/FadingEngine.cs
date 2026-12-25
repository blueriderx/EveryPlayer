namespace EveryPlayer.Core;

/// <summary>
/// Plays files and radio. For crossfades there are two players that take turns: near the end of a track the running one
/// says that it is over, and the next track starts on the other one while the first fades out.
/// </summary>
public sealed class FadingEngine : IAudioEngine, IVideoSource
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(25);

    private readonly object _gate = new();
    private readonly MediaPlayerEngine[] _players = new MediaPlayerEngine[2]; // the second is made for the first fade
    private readonly Timer _timer;
    private int _active;
    private bool _fading;
    private long _fadeStarted; // 0 until the new track can be heard
    private bool _disposed;

    private Func<string, (string Title, string Artist)>? _describe;
    private Func<string, Task<string>>? _resolve;
    private bool _skipSilence;
    private bool _levelling;
    private bool _canFade;
    private TimeSpan _crossfade;
    private IReadOnlyList<double>? _equalizer;
    private double _speed = 1;
    private double _volume = 1;
    private bool _muted;

    public FadingEngine()
    {
        _timer = new Timer(_ => Fade());
        _players[0] = Create(0);
    }

    public Func<string, (string Title, string Artist)>? Describe { get => _describe; set => Each(p => p.Describe = value, () => _describe = value); }

    public Func<string, Task<string>>? Resolve { get => _resolve; set => Each(p => p.Resolve = value, () => _resolve = value); }

    /// <summary>Leaves out the silence at the beginning and the end of music files.</summary>
    public bool SkipSilence { get => _skipSilence; set => Each(p => p.SkipSilence = value, () => _skipSilence = value); }

    /// <summary>Plays all files equally loud.</summary>
    public bool Levelling { get => _levelling; set => Each(p => p.Levelling = value, () => _levelling = value); }

    /// <summary>How long one track blends into the next; zero for not at all.</summary>
    public TimeSpan Crossfade { get => _crossfade; set => Each(p => p.EndEarlyBy = value, () => _crossfade = value); }

    /// <summary>Whether another file follows the current one. To be kept up to date; without a next track the last one plays to its end.</summary>
    public bool CanFade { get => _canFade; set => Each(p => p.MayEndEarly = value, () => _canFade = value); }

    public double Speed { get => _speed; set => Each(p => p.Speed = value, () => _speed = value); }

    public double Volume { get => _volume; set => Each(p => p.Volume = value, () => _volume = Math.Clamp(value, 0, 1)); }

    public bool IsMuted { get => _muted; set => Each(p => p.IsMuted = value, () => _muted = value); }

    public void SetEqualizer(IReadOnlyList<double>? gains) => Each(p => p.SetEqualizer(gains), () => _equalizer = gains);

    public event Action? StateChanged;

    public event Action<int>? MediaOpened;

    public event Action<int>? MediaEnded;

    public event Action<int, string>? MediaFailed;

    public event Action? NextRequested;

    public event Action? PreviousRequested;

    public event Action? FrameAvailable;

    /// <summary>The one that plays the current track.</summary>
    internal MediaPlayerEngine Active => _players[_active];

    internal bool IsFading => _fading;

    public bool IsPlaying => Active.IsPlaying;

    public bool HasMedia => Active.HasMedia;

    public TimeSpan Position
    {
        get => Active.Position;
        set => Active.Position = value;
    }

    public TimeSpan Duration => Active.Duration;

    public (int Width, int Height) VideoSize => Active.VideoSize;

    public bool CopyFrame(byte[] pixels, int width, int height) => Active.CopyFrame(pixels, width, height);

    public int Open(string path, bool autoPlay, TimeSpan startAt)
    {
        StopFading();
        var number = _active;
        if (autoPlay && Active.EndedEarly && !WebMedia.IsWeb(path) && !MediaFiles.IsVideo(path))
        {
            number = 1 - _active;
            var next = _players[number] ??= Create(number);
            next.FadeLevel = 0;
            Active.CommandsEnabled = false;
            next.CommandsEnabled = true;
            lock (_gate)
            {
                _fading = true;
                _fadeStarted = 0;
                _active = number;
            }
        }

        return Token(Active.Open(path, autoPlay, startAt), number);
    }

    public void Play() => Active.Play();

    public void Pause()
    {
        StopFading();
        Active.Pause();
    }

    public void Close()
    {
        StopFading();
        Active.Close();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _fading = false;
        }

        _timer.Dispose();
        foreach (var player in _players)
        {
            player?.Dispose();
        }
    }

    /// <summary>Finishes a fade at once: the old track is gone, the new one at its full volume.</summary>
    private void StopFading()
    {
        lock (_gate)
        {
            if (!_fading || _disposed)
            {
                return;
            }

            _fading = false;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        _players[1 - _active].Close();
        Active.FadeLevel = 1;
    }

    private void Fade()
    {
        double done;
        MediaPlayerEngine from, to;
        lock (_gate)
        {
            if (!_fading || _disposed)
            {
                return;
            }

            done = System.Diagnostics.Stopwatch.GetElapsedTime(_fadeStarted) / _crossfade;
            (from, to) = (_players[1 - _active], _players[_active]);
        }

        if (!(done < 1))
        {
            StopFading();
            return;
        }

        // Equal power: together they stay as loud as one.
        to.FadeLevel = Math.Sin(done * Math.PI / 2);
        from.FadeLevel = Math.Cos(done * Math.PI / 2);
    }

    private static int Token(int inner, int number) => inner * 2 + number;

    private void Each(Action<MediaPlayerEngine> set, Action remember)
    {
        remember();
        foreach (var player in _players)
        {
            if (player is not null)
            {
                set(player);
            }
        }
    }

    private MediaPlayerEngine Create(int number)
    {
        var player = new MediaPlayerEngine
        {
            Describe = _describe, Resolve = _resolve, SkipSilence = _skipSilence, Levelling = _levelling, EndEarlyBy = _crossfade,
            MayEndEarly = _canFade, Speed = _speed, Volume = _volume, IsMuted = _muted, CommandsEnabled = number == _active,
        };
        player.SetEqualizer(_equalizer);
        player.StateChanged += () => IfActive(() => StateChanged?.Invoke());
        player.MediaOpened += token =>
        {
            lock (_gate)
            {
                if (_fading && !_disposed && number == _active && _fadeStarted == 0)
                {
                    _fadeStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                    _timer.Change(TimeSpan.Zero, Step);
                }
            }

            IfActive(() => MediaOpened?.Invoke(Token(token, number)));
        };
        player.MediaEnded += token => IfActive(() => MediaEnded?.Invoke(Token(token, number)));
        player.MediaFailed += (token, message) => IfActive(() => MediaFailed?.Invoke(Token(token, number), message));
        player.NextRequested += () => IfActive(() => NextRequested?.Invoke());
        player.PreviousRequested += () => IfActive(() => PreviousRequested?.Invoke());
        player.FrameAvailable += () => IfActive(() => FrameAvailable?.Invoke());
        return player;

        void IfActive(Action raise)
        {
            if (number == _active)
            {
                raise();
            }
        }
    }
}
