namespace EveryPlayer.Core;

/// <summary>
/// Two players behind one interface: files and radio go to the first, YouTube to the second, which is only created
/// when a video is played. The other one is always silent. Tokens stay unique by carrying the player's number.
/// </summary>
public sealed class EngineSwitch : IAudioEngine
{
    private readonly IAudioEngine _files;
    private readonly Func<IAudioEngine> _createYouTube;
    private IAudioEngine? _youTube;
    private IAudioEngine _active;

    public EngineSwitch(IAudioEngine files, Func<IAudioEngine> createYouTube)
    {
        _files = _active = files;
        _createYouTube = createYouTube;
        Connect(files, 0);
    }

    public event Action? StateChanged;

    public event Action<int>? MediaOpened;

    public event Action<int>? MediaEnded;

    public event Action<int, string>? MediaFailed;

    public event Action? NextRequested;

    public event Action? PreviousRequested;

    public bool IsPlaying => _active.IsPlaying;

    public bool HasMedia => _active.HasMedia;

    public TimeSpan Position
    {
        get => _active.Position;
        set => _active.Position = value;
    }

    public TimeSpan Duration => _active.Duration;

    public double Volume
    {
        get => _files.Volume;
        set
        {
            _files.Volume = value;
            if (_youTube is not null)
            {
                _youTube.Volume = value;
            }
        }
    }

    public bool IsMuted
    {
        get => _files.IsMuted;
        set
        {
            _files.IsMuted = value;
            if (_youTube is not null)
            {
                _youTube.IsMuted = value;
            }
        }
    }

    public double Speed
    {
        get => _files.Speed;
        set
        {
            _files.Speed = value;
            if (_youTube is not null)
            {
                _youTube.Speed = value;
            }
        }
    }

    public int Open(string path, bool autoPlay, TimeSpan startAt)
    {
        var next = WebMedia.IsYouTube(path) ? _youTube ??= CreateYouTube() : _files;
        if (!ReferenceEquals(next, _active))
        {
            var previous = _active;
            _active = next;
            previous.Close();
        }

        return Token(next.Open(path, autoPlay, startAt), ReferenceEquals(next, _files) ? 0 : 1);
    }

    public void Play() => _active.Play();

    public void Pause() => _active.Pause();

    public void Close() => _active.Close();

    public void Dispose()
    {
        _files.Dispose();
        _youTube?.Dispose();
    }

    private static int Token(int inner, int number) => inner * 2 + number;

    private IAudioEngine CreateYouTube()
    {
        var engine = _createYouTube();
        engine.Volume = _files.Volume;
        engine.IsMuted = _files.IsMuted;
        engine.Speed = _files.Speed;
        Connect(engine, 1);
        return engine;
    }

    private void Connect(IAudioEngine engine, int number)
    {
        engine.StateChanged += () =>
        {
            if (ReferenceEquals(engine, _active))
            {
                StateChanged?.Invoke();
            }
        };
        engine.MediaOpened += token => MediaOpened?.Invoke(Token(token, number));
        engine.MediaEnded += token => MediaEnded?.Invoke(Token(token, number));
        engine.MediaFailed += (token, message) => MediaFailed?.Invoke(Token(token, number), message);
        engine.NextRequested += () => NextRequested?.Invoke();
        engine.PreviousRequested += () => PreviousRequested?.Invoke();
    }
}
