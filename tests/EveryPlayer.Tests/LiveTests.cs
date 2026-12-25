using System.Windows.Controls;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EveryPlayer.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace EveryPlayer.Tests;

/// <summary>
/// The whole player with real music, a real station and a real YouTube video: muted, in a window that is outside
/// the screen and never active. Needs the internet and a folder with music, so it only runs when EVERYPLAYER_LIVE
/// names that folder - and alone, because there can be only one application object in a process.
/// </summary>
public class LiveTests
{
    private const string Video = "https://www.youtube.com/watch?v=aqz-KE-bpKQ"; // Big Buck Bunny, by the Blender Foundation

    private static readonly string OutDir = Environment.GetEnvironmentVariable("EVERYPLAYER_RENDER_DIR") ?? Path.GetTempPath();

    [Fact]
    public void Files_Radio_AndYouTube_Play()
    {
        var music = Environment.GetEnvironmentVariable("EVERYPLAYER_LIVE");
        if (string.IsNullOrEmpty(music))
        {
            return;
        }

        var log = new List<string>();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var frame = new DispatcherFrame();
            _ = Run();
            Dispatcher.PushFrame(frame);

            async Task Run()
            {
                try
                {
                    await PlayEverythingAsync(music, log);
                }
                catch (Exception e)
                {
                    failure = e;
                }

                frame.Continue = false;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        File.WriteAllLines(Path.Combine(OutDir, "live.txt"), log);
        Assert.True(failure is null, string.Join(Environment.NewLine, log) + Environment.NewLine + failure);
    }

    [System.Runtime.InteropServices.DllImport("user32", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    private static async Task PlayEverythingAsync(string music, List<string> log)
    {
        using var temp = new TempFolder();
        App.Headless = true;
        var app = new App();
        app.InitializeComponent();
        void Set(string field, object value) => typeof(App).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(app, value);
        var files = new FadingEngine { IsMuted = true, Resolve = async url => (await app.Web.ResolveAsync(url, CancellationToken.None)).Path };
        Set("_files", files);
        Set("_store", new SettingsStore(temp.Path));
        var createYouTube = typeof(App).GetMethod("CreateYouTube", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var metadata = new MetadataReader(app.Web);
        using var player = new PlayerController(new EngineSwitch(files, () => (IAudioEngine)createYouTube.Invoke(app, null)!),
            new Playlist(), metadata, SynchronizationContext.Current);
        app.Player = player;
        app.Sleep = new SleepTimer(player);
        player.IsMuted = true;
        var failures = new List<string>();
        player.TrackFailed += (_, e) => failures.Add(e.Track.Path + ": " + e.Message);
        TrackThumb.Source = new Thumbnails(metadata);
        Theme.Apply(false, Color.FromRgb(0x00, 0x78, 0xD4));

        var window = new PlayerWindow(app) { ShowActivated = false, Topmost = false, Left = -20000, Top = -20000 };
        window.Show();
        player.StateChanged += (_, _) => window.UpdateState();

        // Music from the folder.
        var entries = MediaFiles.Expand([music]).OrderBy(e => MediaFiles.IsVideo(e.Path)).Take(40).ToList();
        Assert.NotEmpty(entries);
        var track = player.AddPaths(entries.Select(e => e.Path), play: true)[0];
        await Wait(() => player.Position.TotalSeconds > 1, "music plays", 15);
        await Wait(() => player.Playlist.Tracks.All(t => t.MetadataLoaded), "tags of 40 files", 20);
        await ShowCover(track);
        await Task.Delay(500);
        Save("live-music");
        log.Add($"music: {track.Duration}, cover {app.Cover is not null}");

        // The effects, with the music almost inaudible, and what they cost.
        SpectrumView.ListenInTests = true;
        var effects = (SpectrumView)window.FindName("Effects");
        player.IsMuted = false;
        player.Volume = 0.01;
        player.Seek(TimeSpan.FromSeconds(60));
        var tiny = new SpectrumView { Width = 30, Height = 30 }; // as in the taskbar player, at the same time
        var second = new Window { Content = tiny, ShowActivated = false, ShowInTaskbar = false, Width = 200, Height = 100, Left = -20000, Top = -19000 };
        second.Show();
        var before = await CpuAsync();
        foreach (var effect in Enum.GetValues<CoverEffect>().Skip(1))
        {
            app.SetCoverEffect(effect);
            window.UpdateState();
            tiny.Set(effect, true, app.Art);
            var highest = 0.0;
            var highestTiny = 0.0;
            var lowest = 1.0;
            await Task.Delay(400);
            for (var i = 0; i < 30; i++)
            {
                await Task.Delay(30);
                highestTiny = Math.Max(highestTiny, tiny.Level);
                (lowest, highest) = (Math.Min(lowest, effects.Level), Math.Max(highest, effects.Level));
            }

            log.Add($"effect {effect}: level {lowest:0.00} to {highest:0.00}, {await CpuAsync():0}% of one core (without {before:0}%)");
            Save($"live-effect-{effect}");
            Assert.True(highestTiny > 0.5, $"the second {effect} does not move: {highestTiny}");
            Assert.True(highest > 0.5 && highest - lowest > 0.03, $"{effect} does not move: {lowest} to {highest}");
        }

        second.Close();

        // One window: wide and narrow, minimised into the tray and back.
        window.Width = 1100;
        window.UpdateLayout();
        await Task.Delay(100);
        Assert.Equal(1, Grid.GetColumn((UIElement)window.FindName("SidePanel")));
        window.Width = 400;
        window.UpdateLayout();
        await Task.Delay(100);
        Assert.Equal(0, Grid.GetColumn((UIElement)window.FindName("SidePanel")));
        SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle, 0x0112, 0xF020, 0);
        await Task.Delay(300);
        Assert.False(window.IsVisible);
        Assert.True(player.IsPlaying, "the music goes on in the tray");
        window.Show();
        Assert.Equal(WindowState.Normal, window.WindowState);
        player.IsMuted = true;
        app.SetCoverEffect(CoverEffect.Cover);
        window.UpdateState();

        static async Task<double> CpuAsync()
        {
            var (cpu, time) = (Environment.CpuUsage.TotalTime, System.Diagnostics.Stopwatch.StartNew());
            await Task.Delay(1000);
            return (Environment.CpuUsage.TotalTime - cpu) / time.Elapsed * 100;
        }

        // Radio.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var stations = await app.Web.FindStationsAsync("", "KR", CancellationToken.None);
        log.Add($"stations: {stations.Count} in {clock.ElapsedMilliseconds} ms");
        Assert.NotEmpty(stations);
        window.ShowPage(PlayerPage.Streaming);
        window.ShowStations(stations);
        var playing = 0;
        foreach (var station in stations.Take(10))
        {
            failures.Clear();
            var radio = player.AddPaths([station.Url], play: true)[0];
            clock.Restart();
            while (clock.Elapsed.TotalSeconds < 10 && failures.Count == 0 && !(player.Position.TotalSeconds > 0.5 && player.IsPlaying))
            {
                await Task.Delay(50);
            }

            var ok = failures.Count == 0 && player.Position.TotalSeconds > 0.5;
            playing += ok ? 1 : 0;
            log.Add($"radio {(ok ? "plays" : "FAILS")} after {clock.ElapsedMilliseconds} ms, {station.Codec}, live {radio.IsLive}, {string.Join(";", failures).Split(": ")[^1]}");
        }

        Save("live-radio");
        Assert.True(playing >= 7, $"only {playing} of 10 stations play");

        // YouTube, in YouTube's own player.
        failures.Clear();
        var video = player.AddPaths([Video], play: true)[0];
        clock.Restart();
        await Wait(() => failures.Count > 0 || player.Position.TotalSeconds > 2, "YouTube plays", 40);
        Assert.True(failures.Count == 0, string.Join(";", failures));
        await Wait(() => video.MetadataLoaded, "YouTube title", 10);
        log.Add($"youtube: {clock.ElapsedMilliseconds} ms, \"{video.Title}\" by {video.Artist}, {player.Duration}");
        await ShowCover(video);
        Assert.True(player.Duration.TotalSeconds > 600);
        await Task.Delay(1000);
        Save("live-youtube");
        var web = (WebView2)app.YouTubeView!;
        await using (var file = File.Create(Path.Combine(OutDir, "live-youtube-view.png")))
        {
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
        }

        player.Seek(TimeSpan.FromSeconds(120));
        await Wait(() => player.Position.TotalSeconds is > 120.5 and < 140, "YouTube seeks", 15);
        player.TogglePlayPause();
        await Task.Delay(700);
        var stopped = player.Position;
        await Task.Delay(700);
        Assert.True(Math.Abs((player.Position - stopped).TotalSeconds) < 0.1 && !player.IsPlaying, "YouTube pauses");

        // Back to a file: the video has to fall silent.
        player.Play(track);
        await Wait(() => player.Position.TotalSeconds is > 0.5 and < 100, "music after the video", 15);
        await Wait(() => !app.HasVideo || MediaFiles.IsVideo(track.Path), "the cover is back", 5);
        Assert.Contains("true", await web.ExecuteScriptAsync("[-1,0,2,5].includes(player.getPlayerState())"));

        // A video file, with its pictures in the window.
        if (Environment.GetEnvironmentVariable("EVERYPLAYER_CLIPS") is { Length: > 0 } clips)
        {
            failures.Clear();
            player.AddPaths([Path.GetFullPath(Path.Combine(clips, "clip.mkv"))], play: true);
            await Wait(() => failures.Count > 0 || (app.HasVideo && player.Position.TotalSeconds > 1), "video plays", 15);
            Assert.True(failures.Count == 0, string.Join(";", failures));
            await Task.Delay(300);
            Save("live-video");
            (window.Left, window.Top, window.Width, window.Height) = (-20000, -20000, 1920, 1040);
            window.UpdateLayout();
            await Task.Delay(500);
            Save("live-video-full");

            // How smoothly a real video runs in a window of about 1300 x 730.
            if (MediaFiles.Expand([music]).FirstOrDefault(e => MediaFiles.IsVideo(e.Path)) is { } real)
            {
                var came = 0;
                files.FrameAvailable += () => Interlocked.Increment(ref came);
                player.AddPaths([real.Path], play: true);
                await Wait(() => failures.Count > 0 || (app.HasVideo && player.Position.TotalSeconds > 1), "real video plays", 15);
                var (shown, first, cpu) = (window.VideoSurface!.Shown, came, Environment.CpuUsage.TotalTime);
                clock.Restart();
                await Task.Delay(4000);
                var seconds = clock.Elapsed.TotalSeconds;
                log.Add($"video {files.VideoSize}: {(came - first) / seconds:0.0} pictures/s decoded, {(window.VideoSurface!.Shown - shown) / seconds:0.0} shown, "
                        + $"area {window.VideoSurface!.ActualWidth:0}x{window.VideoSurface!.ActualHeight:0}, {(Environment.CpuUsage.TotalTime - cpu).TotalSeconds / seconds * 100:0}% of one core");
                Save("live-real-video");
                Assert.True(window.VideoSurface!.Shown > shown, "the pictures reach the window");
            }
        }

        window.Hide();
        Assert.Empty(failures);

        async Task ShowCover(Track of)
        {
            var bytes = await metadata.ReadCoverAsync(of.Path, 560);
            var image = bytes is null ? null : Art.Decode(bytes, 560);
            app.SetArt(image, image is null ? Art.ColorsFor(of) : Art.ColorsOf(image));
            window.UpdateState();
        }

        async Task Wait(Func<bool> condition, string what, int seconds)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            while (!condition())
            {
                Assert.True(started.Elapsed.TotalSeconds < seconds, "timed out: " + what + " " + string.Join(";", failures));
                await Task.Delay(50);
            }

            log.Add($"{what}: {started.ElapsedMilliseconds} ms");
        }

        void Save(string name)
        {
            var content = (FrameworkElement)window.Content;
            var bitmap = new RenderTargetBitmap((int)(content.ActualWidth * 1.5), (int)(content.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(content);
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
            using var file = File.Create(Path.Combine(OutDir, name + ".png"));
            encoder.Save(file);
        }
    }
}
