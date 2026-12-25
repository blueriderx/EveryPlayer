using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using EveryPlayer.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace EveryPlayer;

/// <summary>
/// Plays YouTube with YouTube's own embedded player, the way its terms ask for: the video stays visible with its
/// controls, and nothing is downloaded or separated. Everything here runs on the UI thread.
/// </summary>
internal sealed class YouTubeEngine : IAudioEngine
{
    /// <summary>The page with the player is served from memory under this name; ".invalid" can never be a real site.</summary>
    private const string Origin = "https://music-player.invalid";

    private readonly string _dataDirectory;
    private WebView2? _view;
    private bool _pageReady;
    private bool _starting;
    private bool _disposed;
    private object? _waiting;   // the command to send once the page is up
    private int _token;
    private bool _opened;
    private bool _wantPlaying;
    private TimeSpan _position;
    private TimeSpan _duration;
    private long _positionAt;
    private bool _moving;
    private double _volume = 1;
    private bool _muted;
    private double _speed = 1;

    public YouTubeEngine(string dataDirectory)
    {
        _dataDirectory = dataDirectory;
        View = CreateView();
    }

    /// <summary>Has to be in a window that is on screen for the player to start.</summary>
    public FrameworkElement View { get; }

    /// <summary>A video is about to play, so the place where it shows must be visible.</summary>
    public event Action? Opening;

    /// <summary>The full-screen button of the player was pressed, or full screen was left.</summary>
    public event Action<bool>? FullScreenChanged;

    public event Action? StateChanged;

    public event Action<int>? MediaOpened;

    public event Action<int>? MediaEnded;

    public event Action<int, string>? MediaFailed;

    // The media keys belong to the browser part here; it has no "next".
    public event Action? NextRequested { add { } remove { } }

    public event Action? PreviousRequested { add { } remove { } }

    public bool IsPlaying => _wantPlaying;

    public bool HasMedia => _opened;

    /// <summary>The page reports a few times per second; in between the clock fills in.</summary>
    public TimeSpan Position
    {
        get => _opened && _moving ? _position + Stopwatch.GetElapsedTime(_positionAt) * _speed : _position;
        set
        {
            _position = value;
            _positionAt = Stopwatch.GetTimestamp();
            Send(new { cmd = "seek", at = value.TotalSeconds });
        }
    }

    public TimeSpan Duration => _duration;

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            SendVolume();
        }
    }

    public bool IsMuted
    {
        get => _muted;
        set
        {
            _muted = value;
            SendVolume();
        }
    }

    public double Speed
    {
        get => _speed;
        set
        {
            _speed = value;
            Send(new { cmd = "speed", rate = value });
        }
    }

    public int Open(string path, bool autoPlay, TimeSpan startAt)
    {
        var token = ++_token;
        _opened = false;
        _moving = false;
        _wantPlaying = autoPlay;
        _position = startAt;
        _duration = TimeSpan.Zero;
        var (video, list) = WebMedia.YouTube(path) ?? default;
        var command = new { cmd = "open", token, video, list, at = startAt.TotalSeconds, play = autoPlay, volume = _volume * 100, muted = _muted, rate = _speed };
        Opening?.Invoke();
        if (_pageReady)
        {
            Send(command);
        }
        else
        {
            _waiting = command;
            _ = StartAsync();
        }

        StateChanged?.Invoke();
        return token;
    }

    public void Play()
    {
        _wantPlaying = true;
        Send(new { cmd = "play" });
        StateChanged?.Invoke();
    }

    public void Pause()
    {
        _wantPlaying = false;
        _moving = false;
        Send(new { cmd = "pause" });
        StateChanged?.Invoke();
    }

    public void Close()
    {
        _token++;
        _opened = _wantPlaying = _moving = false;
        _position = _duration = TimeSpan.Zero;
        _waiting = null;
        Send(new { cmd = "stop" });
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        _disposed = true;
        _pageReady = false;
        _view?.Dispose();
    }

    private WebView2 CreateView()
    {
        _view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black };
        return _view;
    }

    private async Task StartAsync()
    {
        if (_starting || _view is null)
        {
            return;
        }

        _starting = true;
        try
        {
            // Pressing play in our window is the user's consent; the browser part cannot know about it.
            var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_dataDirectory, "webview"), options);
            await _view.EnsureCoreWebView2Async(environment);
            if (_disposed)
            {
                return;
            }

            var core = _view.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.AddWebResourceRequestedFilter(Origin + "/*", CoreWebView2WebResourceContext.Document);
            core.WebResourceRequested += (_, e) => e.Response = environment.CreateWebResourceResponse(
                new MemoryStream(Encoding.UTF8.GetBytes(Page)), 200, "OK",
                "Content-Type: text/html; charset=utf-8\r\nReferrer-Policy: strict-origin-when-cross-origin");
            core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin + "/", StringComparison.Ordinal);
            core.NewWindowRequested += (_, e) =>
            {
                // "Watch on YouTube" and the like: the user's own browser is the place for that.
                e.Handled = true;
                if (e.IsUserInitiated && WebMedia.IsWeb(e.Uri))
                {
                    Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true })?.Dispose();
                }
            };
            core.ContainsFullScreenElementChanged += (_, _) => FullScreenChanged?.Invoke(core.ContainsFullScreenElement);
            core.WebMessageReceived += (_, e) =>
            {
                if (e.Source.StartsWith(Origin + "/", StringComparison.Ordinal))
                {
                    OnMessage(e.WebMessageAsJson);
                }
            };
            core.ProcessFailed += (_, e) =>
            {
                _pageReady = false;
                Fail(_token, "browser process: " + e.ProcessFailedKind);
                _view?.Reload();
            };
            core.Navigate(Origin + "/player");
        }
        catch (Exception e)
        {
            _starting = false;
            Log.Error("youtube player", e);
            Fail(_token, e.Message); // most likely the WebView2 runtime is missing
        }
    }

    private void OnMessage(string json)
    {
        using var document = JsonDocument.Parse(json);
        var message = document.RootElement;
        var kind = message.GetProperty("k").GetString();
        if (kind == "ready")
        {
            _pageReady = true;
            if (_waiting is { } command)
            {
                _waiting = null;
                Send(command);
            }

            return;
        }

        if (kind == "offline")
        {
            _starting = false; // try again with the next video
            Fail(_token, "youtube.com cannot be reached");
            return;
        }

        if (message.GetProperty("token").GetInt32() != _token)
        {
            return;
        }

        switch (kind)
        {
            case "time":
                _position = TimeSpan.FromSeconds(message.GetProperty("t").GetDouble());
                _positionAt = Stopwatch.GetTimestamp();
                _duration = TimeSpan.FromSeconds(message.GetProperty("d").GetDouble());
                if (!_opened && _duration > TimeSpan.Zero)
                {
                    _opened = true;
                    MediaOpened?.Invoke(_token);
                }

                break;
            case "state":
                const int ended = 0, playing = 1, paused = 2;
                var state = message.GetProperty("s").GetInt32();
                _moving = state == playing;
                if (state is playing or paused && _wantPlaying != (state == playing))
                {
                    _wantPlaying = state == playing;
                }

                StateChanged?.Invoke();
                if (state == ended)
                {
                    _wantPlaying = false;
                    MediaEnded?.Invoke(_token);
                }

                break;
            case "error":
                Fail(_token, "youtube error " + message.GetProperty("c").GetInt32().ToString(CultureInfo.InvariantCulture));
                break;
        }
    }

    private void Fail(int token, string message)
    {
        _wantPlaying = _moving = _opened = false;
        MediaFailed?.Invoke(token, message);
        StateChanged?.Invoke();
    }

    private void SendVolume() => Send(new { cmd = "volume", volume = _volume * 100, muted = _muted });

    private void Send(object command)
    {
        if (_pageReady && !_disposed)
        {
            _view?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(command));
        }
    }

    private const string Page = """
        <!doctype html><html><head><meta charset="utf-8">
        <style>html,body,#p{margin:0;width:100%;height:100%;background:#000;overflow:hidden}</style></head>
        <body><div id="p"></div><script>
        let player, token = 0, list = false, rate = 1;
        const post = m => chrome.webview.postMessage(Object.assign({ token }, m));
        const time = () => {
          if (player && player.getDuration) post({ k: 'time', t: player.getCurrentTime() || 0, d: player.getDuration() || 0 });
        };
        const sound = c => { player.setVolume(c.volume); c.muted ? player.mute() : player.unMute(); };
        const run = {
          open(c) {
            token = c.token; list = !c.video; rate = c.rate; sound(c);
            if (list) player[c.play ? 'loadPlaylist' : 'cuePlaylist']({ listType: 'playlist', list: c.list });
            else player[c.play ? 'loadVideoById' : 'cueVideoById']({ videoId: c.video, startSeconds: c.at });
          },
          speed(c) { rate = c.rate; player.setPlaybackRate(rate); },
          play() { player.playVideo(); }, pause() { player.pauseVideo(); }, stop() { player.stopVideo(); },
          seek(c) { player.seekTo(c.at, true); }, volume: sound
        };
        chrome.webview.addEventListener('message', e => run[e.data.cmd](e.data));
        function onYouTubeIframeAPIReady() {
          player = new YT.Player('p', { width: '100%', height: '100%',
            playerVars: { playsinline: 1, rel: 0, origin: location.origin },
            events: {
              onReady() { post({ k: 'ready' }); setInterval(time, 250); },
              onStateChange(e) {
                // A playlist goes on by itself; only its last video is the end.
                const all = list && player.getPlaylist && player.getPlaylist();
                if (e.data === 0 && all && player.getPlaylistIndex() < all.length - 1) return;
                if (e.data === 1 && player.getPlaybackRate() !== rate) player.setPlaybackRate(rate); // each video starts at 1
                time(); post({ k: 'state', s: e.data });
              },
              onError(e) { post({ k: 'error', c: e.data }); }
            } });
        }
        const api = document.createElement('script');
        api.src = 'https://www.youtube.com/iframe_api';
        api.onerror = () => post({ k: 'offline' });
        document.head.append(api);
        </script></body></html>
        """;
}
