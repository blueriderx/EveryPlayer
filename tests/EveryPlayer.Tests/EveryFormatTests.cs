using System.Net.Http;
using System.Text;
using EveryPlayer.Core;
using Microsoft.Win32;
using HttpStatusCode = System.Net.HttpStatusCode;

namespace EveryPlayer.Tests;

public class ReorderTests
{
    /// <summary>Against the obvious way to do it, for every selection and every gap of a five-track list.</summary>
    [Fact]
    public void MoveTo_MatchesTakingOutAndPuttingIn()
    {
        for (var mask = 1; mask < 32; mask++)
        {
            for (var gap = 0; gap <= 5; gap++)
            {
                var playlist = new Playlist(new Random(1));
                playlist.Add(Enumerable.Range(0, 5).Select(i => $@"C:\m\{i}.mp3"));
                var all = playlist.Tracks.ToList();
                playlist.Select(all[2]);
                var moving = all.Where((_, i) => (mask >> i & 1) == 1).ToList();
                var expected = all.Take(gap).Except(moving).Concat(moving).Concat(all.Skip(gap).Except(moving)).ToList();
                var changes = 0;
                playlist.Changed += (_, _) => changes++;

                var moved = playlist.MoveTo(moving, gap);

                Assert.Equal(expected, playlist.Tracks);
                Assert.Equal(!expected.SequenceEqual(all), moved);
                Assert.Equal(moved ? 1 : 0, changes);
                Assert.Same(all[2], playlist.Current);
            }
        }
    }

    [Theory]
    [InlineData(-50, 3)]
    [InlineData(9, 3)]
    [InlineData(11, 4)]
    [InlineData(31, 5)]
    [InlineData(500, 6)]
    public void GapAt_IsTheNearestGapBetweenTheVisibleRows(double y, int expected) =>
        Assert.Equal(expected, TrackDrag.GapAt([(3, 0, 20), (4, 20, 40), (5, 40, 60)], y));

    [Theory]
    [InlineData(100, 50, 100, 50)] // where the user put it
    [InlineData(-80, 700, -80, 700)] // also when that is partly off the screen
    [InlineData(300, -60, 300, 0)] // the title bar has to be in reach
    [InlineData(2300, 100, 2300, 100)] // on the second screen
    [InlineData(9000, 100, 1520, 100)] // that screen is gone
    public void Window_OpensWhereItWas_ButInReach(double left, double top, double expectedLeft, double expectedTop) =>
        Assert.Equal((expectedLeft, expectedTop), PlayerWindow.KeepInView(new System.Windows.Rect(left, top, 400, 680),
            new System.Windows.Rect(0, 0, 1920, 1040), new System.Windows.Rect(0, 0, 3840, 1080)));
}

public class PaletteTests
{
    [Fact]
    public void EveryCover_GivesReadableTexts_InBothThemes()
    {
        foreach (var light in new[] { true, false })
        {
            foreach (var s in new[] { 0, 0.3, 0.7, 1 })
            {
                foreach (var l in new[] { 0, 0.1, 0.5, 0.9, 1 })
                {
                    for (var h = 0; h < 360; h += 10)
                    {
                        var t = CoverTheme.Create(new CoverColors(Rgb.FromHsl(h, s, l), Rgb.FromHsl(h + 150, s, l)), light);
                        foreach (var background in new[] { t.Background, t.GlowLeft, t.GlowRight })
                        {
                            Assert.True(Rgb.Contrast(t.Accent, background) >= 4.5, $"{light} {h} {s} {l}");
                        }

                        Assert.True(Rgb.Contrast(t.OnAccent, t.Accent) >= 4.5, $"on accent: {light} {h} {s} {l}");
                    }
                }
            }
        }
    }

    [Fact]
    public void FromPixels_FindsTheVividColour_NotTheLargestArea()
    {
        var pixels = new List<byte>();
        for (var i = 0; i < 1000; i++)
        {
            pixels.AddRange(i % 5 == 0 ? new byte[] { 0x20, 0x30, 0xE0, 0xFF } : [0x80, 0x80, 0x80, 0xFF]);
        }

        var (h, s, _) = CoverColors.FromPixels(pixels.ToArray()).Primary.ToHsl();
        Assert.True(h is < 15 or > 345 && s > 0.6);
        Assert.Equal(0, CoverColors.FromPixels([.. Enumerable.Repeat((byte)0x80, 400)]).Primary.ToHsl().S, 2);
        Assert.Equal(CoverColors.ForName("a.mp3"), CoverColors.ForName("A.MP3"));
        Assert.NotEqual(CoverColors.ForName("a.mp3"), CoverColors.ForName("b.mp3"));
    }
}

public class PlaylistFileTests
{
    [Fact]
    public void Lists_AreRead_WithTheirNames_AndMissingFilesLeftOut()
    {
        using var temp = new TempFolder();
        var one = temp.File(@"음악\하나.mp3");
        var two = temp.File("two words.flac");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var euckr = Encoding.GetEncoding(949);
        string Write(string name, string text, Encoding? encoding = null)
        {
            var path = Path.Combine(temp.Path, name);
            File.WriteAllBytes(path, (encoding ?? new UTF8Encoding(false)).GetBytes(text));
            return path;
        }

        var m3u = Write("a.m3u", "#EXTM3U\r\n#EXTINF:12 logo=\"x,y\",가수 - 노래\r\n음악\\하나.mp3\r\nmissing.mp3\r\nhttp://radio.example/live\r\n", euckr);
        Assert.Equal([new MediaEntry(one, "가수 - 노래"), new MediaEntry("http://radio.example/live")], MediaFiles.Expand([m3u]));

        var pls = Write("a.pls", "[playlist]\nFile2=two words.flac\nTitle2=Two\nFile1=http://radio.example/1\nTitle1=Radio\nNumberOfEntries=2\n");
        Assert.Equal([new MediaEntry("http://radio.example/1", "Radio"), new MediaEntry(two, "Two")], MediaFiles.Expand([pls]));

        var xspf = Write("a.xspf", "<?xml version=\"1.0\"?><playlist xmlns=\"http://xspf.org/ns/0/\"><trackList><track><location>two%20words.flac</location><title>T</title><creator>C</creator></track></trackList></playlist>");
        Assert.Equal([new MediaEntry(two, "T", "C")], MediaFiles.Expand([xspf]));

        var wpl = Write("a.wpl", "<?wpl version=\"1.0\"?><smil><body><seq><media src=\"two words.flac\"/></seq></body></smil>");
        Assert.Equal([new MediaEntry(two)], MediaFiles.Expand([wpl]));
        Assert.Empty(MediaFiles.Expand([Write("bad.xspf", "<not xml")]));
    }

    [Fact]
    public void CueSheet_SplitsAnAlbum_AndFindsTheConvertedFile()
    {
        using var temp = new TempFolder();
        var album = temp.File("Album.flac");
        var cue = Path.Combine(temp.Path, "Album.cue");
        File.WriteAllText(cue, """
            PERFORMER "Band"
            TITLE "The Album"
            FILE "Album.wav" WAVE
              TRACK 01 AUDIO
                TITLE "First"
                INDEX 01 00:00:00
              TRACK 02 AUDIO
                TITLE "Second"
                PERFORMER "Guest"
                INDEX 00 03:58:00
                INDEX 01 04:00:15
            """);

        var tracks = MediaFiles.Expand([cue]);
        Assert.Equal(["First", "Second"], tracks.Select(t => t.Title));
        Assert.Equal(["Band", "Guest"], tracks.Select(t => t.Artist));
        var (sheet, second) = CueSheet.Find(tracks[1].Path)!.Value;
        Assert.Equal("The Album", sheet.Album);
        Assert.Equal(album, second.File);
        Assert.Equal(240.2, second.Start.TotalSeconds, 3);
        Assert.Equal(second.Start, CueSheet.Find(tracks[0].Path)!.Value.Track.End);
        Assert.Null(second.End);
        Assert.Null(CueSheet.Find(cue + "?9"));
    }
}

public class WebMediaTests
{
    private const string Id = "abcdefghij1";

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=" + Id + "&t=12s", true)]
    [InlineData("https://youtu.be/" + Id + "?si=x", true)]
    [InlineData("youtu.be/" + Id, true)]
    [InlineData("https://m.youtube.com/shorts/" + Id, true)]
    [InlineData("https://music.youtube.com/watch?v=" + Id + "&list=RDabc", true)]
    [InlineData("https://www.youtube.com/live/" + Id, true)]
    [InlineData("https://youtube.com.evil.example/watch?v=" + Id, false)]
    [InlineData("https://www.youtube.com/watch?v=<script>", false)]
    public void YouTubeLinks_BecomeOneSpelling(string text, bool video)
    {
        var address = WebMedia.FromInput(text);
        Assert.Equal(video, address == "https://www.youtube.com/watch?v=" + Id);
        Assert.Equal(video, address is not null && WebMedia.IsYouTube(address));
    }

    [Theory]
    [InlineData("jazz radio")]
    [InlineData("KBS")]
    [InlineData("")]
    [InlineData("음악")]
    public void PlainWords_AreNotAddresses(string text) => Assert.Null(WebMedia.FromInput(text));

    [Fact]
    public async Task Client_ReadsStations_TriesTheNextServer_AndFollowsStationLists()
    {
        var asked = new List<string>();
        using var web = new WebClient(new Handler(request =>
        {
            var url = request.RequestUri!.ToString();
            asked.Add(url);
            if (url.EndsWith(".pls", StringComparison.Ordinal))
            {
                return Text("[playlist]\nFile1=http://stream.example/live\nTitle1=Real name\n");
            }

            return asked.Count == 1 ? new HttpResponseMessage(HttpStatusCode.BadGateway) : Text("""
                [{"name":" One ","url":"http://a.example/x.pls","url_resolved":"http://a.example/x?expires=1","country":"Korea","tags":"pop,k-pop,hits,more","codec":"MP3","bitrate":128},
                 {"name":"Same","url":"http://a.example/x.pls"},{"name":"","url":"http://b.example"},{"name":"No link","url":"ftp://c"}]
                """);
        }));

        var station = Assert.Single(await web.FindStationsAsync("a&b", "KR", CancellationToken.None));
        Assert.Equal(("One", "http://a.example/x.pls"), (station.Name, station.Url));
        Assert.Equal("Korea · MP3 128k · pop, k-pop, hits", station.Details);
        Assert.Equal(2, asked.Count);
        Assert.Contains("name=a%26b", asked[1]);
        Assert.Equal(new MediaEntry("http://stream.example/live", "Real name"), await web.ResolveAsync("http://x.example/s.pls", CancellationToken.None));
        Assert.Equal(new MediaEntry("http://x.example/live"), await web.ResolveAsync("http://x.example/live", CancellationToken.None));

        static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(answer(request));
    }

    [Fact]
    public void AStationOnAir_HasNoLength()
    {
        var station = new Track("https://radio.example/live") { Duration = TimeSpan.MaxValue };
        Assert.Equal(TimeSpan.Zero, station.Duration);
        Assert.True(station.IsLive);
        Assert.Equal("LIVE", station.DurationText);
    }

    [Fact]
    public void EngineSwitch_KeepsOnlyOnePlaying_AndTokensApart()
    {
        var files = new FakeEngine();
        var youTube = new FakeEngine();
        var created = 0;
        using var engine = new EngineSwitch(files, () => { created++; return youTube; }) { Volume = 0.3 };
        var opened = new List<int>();
        engine.MediaOpened += opened.Add;

        var a = engine.Open(@"C:\a.mp3", true, default);
        files.CompleteOpen();
        Assert.Equal(0, created);
        var b = engine.Open("https://www.youtube.com/watch?v=" + Id, true, default);
        youTube.CompleteOpen();
        Assert.Equal([a, b], opened);
        Assert.NotEqual(a, b);
        Assert.False(files.IsPlaying);
        Assert.True(engine.IsPlaying);
        Assert.Equal(0.3, youTube.Volume);

        engine.Open(@"C:\b.mp3", true, default);
        Assert.False(youTube.IsPlaying);
        Assert.Equal(1, created);
    }
}

public sealed class FormerNameTests : IDisposable
{
    private readonly string _name = @"Software\EveryPlayer.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;
    private readonly TempFolder _temp = new();

    public FormerNameTests() => _root = Registry.CurrentUser.CreateSubKey(_name);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_name, false);
        _temp.Dispose();
    }

    [Fact]
    public void Settings_AreCopiedOnce_AndTheOldOnesStay()
    {
        var old = _temp.File("TaskPlayer/settings.json");
        File.WriteAllText(old, "old");
        var directory = Path.Combine(_temp.Path, "EveryPlayer");
        var current = Path.Combine(directory, "settings.json");

        FormerName.AdoptSettings(directory);
        Assert.Equal("old", File.ReadAllText(current));
        File.WriteAllText(current, "new");
        FormerName.AdoptSettings(directory);
        Assert.Equal("new", File.ReadAllText(current));
        Assert.True(File.Exists(old));
    }

    [Fact]
    public void Autostart_IsTakenOver_OnlyWhenTheOldPlayerIsGone()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var exe = _temp.File("TaskPlayer.exe");
        using var key = _root.CreateSubKey(run);
        Assert.False(FormerName.TakeAutostart(_root));
        key.SetValue("TaskPlayer", $"\"{exe}\"");
        Assert.False(FormerName.TakeAutostart(_root));
        File.Delete(exe);
        Assert.True(FormerName.TakeAutostart(_root));
        Assert.Null(key.GetValue("TaskPlayer"));
    }

    [Fact]
    public void Registration_RemovesOnlyWhatTheOldPlayerMade()
    {
        _root.CreateSubKey(@"Software\TaskPlayer\Capabilities").Dispose();
        _root.CreateSubKey(@"Software\Classes\Directory\shell\TaskPlayer.1Play\command").Dispose();
        _root.CreateSubKey(@"Software\Classes\TaskPlayer.mp3").Dispose();
        _root.CreateSubKey(@"Software\Classes\Directory\shell\Other").Dispose();

        FormerName.RemoveRegistration(_root);

        Assert.Null(_root.OpenSubKey(@"Software\Classes\Directory\shell\TaskPlayer.1Play"));
        Assert.Null(_root.OpenSubKey(@"Software\Classes\TaskPlayer.mp3"));
        Assert.NotNull(_root.OpenSubKey(@"Software\Classes\Directory\shell\Other"));
    }
}

/// <summary>
/// Plays real files of every kind, muted. The clips are not part of the project: EVERYPLAYER_CLIPS names a folder
/// with one short clip per format, otherwise only what can be made here is tested.
/// </summary>
public class EveryFormatPlaybackTests
{
    private sealed record Outcome(string Name, bool Opened, bool Moved, bool Picture, double Seconds, string? Error);

    private static async Task<Outcome> TryAsync(string path)
    {
        using var engine = new MediaPlayerEngine { IsMuted = true };
        var opened = false;
        string? error = null;
        var frames = 0;
        engine.MediaOpened += _ => Volatile.Write(ref opened, true);
        engine.MediaFailed += (_, m) => Volatile.Write(ref error, m);
        engine.FrameAvailable += () => Interlocked.Increment(ref frames);
        engine.Open(path, true, TimeSpan.Zero);
        var video = MediaFiles.IsVideo(path);
        var picture = false;
        for (var i = 0; i < 100 && error is null && !(engine.Position.TotalSeconds > 0.4 && (!video || picture)); i++)
        {
            await Task.Delay(100);
            if (video && !picture && Volatile.Read(ref frames) > 2 && engine.VideoSize is { Width: > 0 })
            {
                var pixels = new byte[160 * 90 * 4];
                picture = engine.CopyFrame(pixels, 160, 90) && pixels.Distinct().Count() > 8;
            }
        }

        return new Outcome(Path.GetFileName(path), opened, engine.Position.TotalSeconds > 0.4, picture, engine.Duration.TotalSeconds, error);
    }

    [Fact]
    public async Task EveryClip_Plays_AndEveryVideoShowsPictures()
    {
        var folder = Environment.GetEnvironmentVariable("EVERYPLAYER_CLIPS");
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        var results = new List<Outcome>();
        foreach (var batch in Directory.GetFiles(Path.GetFullPath(folder)).Chunk(8))
        {
            results.AddRange(await Task.WhenAll(batch.Select(TryAsync)));
        }

        await File.WriteAllLinesAsync(Path.Combine(Path.GetTempPath(), "EveryPlayerTests", "formats.txt"), results.Select(r => r.ToString()));
        var bad = results.Where(r => !r.Opened || !r.Moved || (MediaFiles.IsVideo(r.Name) && !r.Picture)).ToList();
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    /// <summary>One second of DSD silence, written by hand: there is no encoder for it here.</summary>
    [Fact]
    public async Task Dsf_Plays()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "silence.dsf");
        const int rate = 2822400, block = 4096;
        var blocks = rate / 8 / block + 1;
        using (var w = new BinaryWriter(File.Create(path)))
        {
            var data = 2L * blocks * block;
            w.Write("DSD "u8); w.Write(28L); w.Write(28 + 52 + 12 + data); w.Write(0L);
            w.Write("fmt "u8); w.Write(52L); w.Write(1); w.Write(0); w.Write(2); w.Write(2); w.Write(rate); w.Write(1);
            w.Write((long)rate); w.Write(block); w.Write(0);
            w.Write("data"u8); w.Write(12 + data);
            w.Write(Enumerable.Repeat((byte)0x69, (int)data).ToArray());
        }

        var result = await TryAsync(path);
        Assert.True(result is { Opened: true, Moved: true, Seconds: > 0.9 and < 1.2 }, result.ToString());
    }

    [Fact]
    public void EveryRegisteredFormat_HasAnIcon()
    {
        var assembly = typeof(App).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetName().Name + ".g.resources")!;
        using var reader = new System.Resources.ResourceReader(stream);
        var names = reader.Cast<System.Collections.DictionaryEntry>().Select(r => (string)r.Key).ToHashSet();
        Assert.All(MediaFiles.Extensions, e => Assert.Contains($"assets/fileicons/{e[1..]}.ico", names));
    }

    [Fact]
    public void VideoView_NeverEnlarges_AndKeepsTheProportions()
    {
        Assert.Equal((1280, 720), VideoView.Fit(3840, 2160, 1280, 1280));
        Assert.Equal((320, 240), VideoView.Fit(320, 240, 1920, 1080));
        Assert.Equal((1920, 1080), VideoView.Fit(3840, 2160, 3840, 2160));
    }
}
