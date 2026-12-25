using System.Diagnostics;
using System.Text;
using EveryPlayer.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace EveryPlayer.Tests;

/// <summary>
/// Builds a real MP3 (a 3 second tone encoded by Windows, with ID3 tags) once for the playback tests.
/// The file name deliberately contains Korean, '#', '%' and spaces.
/// </summary>
public sealed class Mp3Fixture : IAsyncLifetime
{
    public const double Seconds = 3.0;
    public const string Title = "테스트 곡 Title";
    public const string Artist = "Tést Artist";
    public const string Album = "Album #1";

    private readonly TempFolder _temp = new();

    public string Mp3Path { get; private set; } = "";

    public string BrokenPath { get; private set; } = "";

    public string MissingPath => Path.Combine(_temp.Path, "missing.mp3");

    public async Task InitializeAsync()
    {
        var wav = Path.Combine(_temp.Path, "tone.wav");
        WriteWav(wav, Seconds);

        var source = await StorageFile.GetFileFromPathAsync(wav);
        var folder = await StorageFolder.GetFolderFromPathAsync(_temp.Path);
        var target = await folder.CreateFileAsync("raw.mp3", CreationCollisionOption.ReplaceExisting);
        var prepared = await new MediaTranscoder().PrepareFileTranscodeAsync(
            source, target, MediaEncodingProfile.CreateMp3(AudioEncodingQuality.Medium));
        Assert.True(prepared.CanTranscode, $"Windows cannot encode MP3 here: {prepared.FailureReason}");
        await prepared.TranscodeAsync();

        var audio = StripId3v2(await File.ReadAllBytesAsync(target.Path));
        Mp3Path = Path.Combine(_temp.Path, "한글 노래 #1 100% (test).mp3");
        await File.WriteAllBytesAsync(Mp3Path, [.. BuildId3v2(Title, Artist, Album), .. audio]);

        BrokenPath = Path.Combine(_temp.Path, "broken.mp3");
        await File.WriteAllTextAsync(BrokenPath, "this is not audio data at all, just text. " + new string('z', 4096));
    }

    public Task DisposeAsync()
    {
        _temp.Dispose();
        return Task.CompletedTask;
    }

    private static void WriteWav(string path, double seconds)
    {
        const int rate = 44100;
        var samples = (int)(rate * seconds);
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + samples * 4);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);      // PCM
        w.Write((short)2);      // stereo
        w.Write(rate);
        w.Write(rate * 4);
        w.Write((short)4);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(samples * 4);
        for (var i = 0; i < samples; i++)
        {
            var v = (short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 8000);
            w.Write(v);
            w.Write(v);
        }
    }

    private static byte[] StripId3v2(byte[] data)
    {
        if (data.Length > 10 && data[0] == 'I' && data[1] == 'D' && data[2] == '3')
        {
            var size = (data[6] << 21) | (data[7] << 14) | (data[8] << 7) | data[9];
            return data[(10 + size)..];
        }

        return data;
    }

    private static byte[] BuildId3v2(string title, string artist, string album)
    {
        var frames = new MemoryStream();
        void Frame(string id, string text)
        {
            var body = new List<byte> { 1 };                 // UTF-16 with BOM
            body.AddRange([0xFF, 0xFE]);
            body.AddRange(Encoding.Unicode.GetBytes(text));
            frames.Write(Encoding.ASCII.GetBytes(id));
            frames.Write([(byte)(body.Count >> 24), (byte)(body.Count >> 16), (byte)(body.Count >> 8), (byte)body.Count]);
            frames.Write([0, 0]);
            frames.Write(body.ToArray());
        }

        Frame("TIT2", title);
        Frame("TPE1", artist);
        Frame("TALB", album);

        var size = (int)frames.Length;
        byte[] header =
        [
            (byte)'I', (byte)'D', (byte)'3', 3, 0, 0,
            (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F),
        ];
        return [.. header, .. frames.ToArray()];
    }
}

/// <summary>The real thing: Windows decodes and plays an MP3 (muted) and the engine reports what happened.</summary>
public class PlaybackIntegrationTests(Mp3Fixture fixture) : IClassFixture<Mp3Fixture>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static MediaPlayerEngine MutedEngine() => new() { IsMuted = true };

    private static async Task WaitUntil(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < Timeout, $"Timed out waiting for: {what}");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Mp3_Opens_Plays_Pauses_Seeks_AndEnds()
    {
        using var engine = MutedEngine();
        int opened = 0, ended = 0, openedToken = 0, endedToken = 0;
        string? failure = null;
        engine.MediaOpened += t => { openedToken = t; Interlocked.Increment(ref opened); };
        engine.MediaEnded += t => { endedToken = t; Interlocked.Increment(ref ended); };
        engine.MediaFailed += (_, m) => failure = m;

        var token = engine.Open(fixture.Mp3Path, autoPlay: true, TimeSpan.Zero);
        Assert.True(engine.IsPlaying);
        await WaitUntil(() => opened == 1 || failure is not null, "media opened");
        Assert.Null(failure);
        Assert.Equal(token, openedToken);
        Assert.True(engine.HasMedia);
        Assert.InRange(engine.Duration.TotalSeconds, Mp3Fixture.Seconds - 0.3, Mp3Fixture.Seconds + 0.3);

        await WaitUntil(() => engine.Position > TimeSpan.FromMilliseconds(300), "position advancing");

        engine.Pause();
        Assert.False(engine.IsPlaying);
        await Task.Delay(250);
        var paused = engine.Position;
        await Task.Delay(300);
        Assert.InRange((engine.Position - paused).TotalMilliseconds, -1, 60);

        engine.Position = TimeSpan.FromSeconds(2.2);
        await WaitUntil(() => engine.Position >= TimeSpan.FromSeconds(2.1), "seek applied");

        engine.Play();
        Assert.True(engine.IsPlaying);
        await WaitUntil(() => ended == 1, "media ended");
        Assert.Equal(token, endedToken);
        Assert.False(engine.IsPlaying);
        Assert.Null(failure);
    }

    [Fact]
    public async Task Open_WithStartPosition_ResumesThere_AndStaysPausedWithoutAutoPlay()
    {
        using var engine = MutedEngine();
        var opened = 0;
        engine.MediaOpened += _ => Interlocked.Increment(ref opened);

        engine.Open(fixture.Mp3Path, autoPlay: false, TimeSpan.FromSeconds(1.5));
        Assert.Equal(TimeSpan.FromSeconds(1.5), engine.Position); // reported even before the file is loaded
        await WaitUntil(() => opened == 1, "media opened");
        await Task.Delay(400);

        Assert.False(engine.IsPlaying);
        Assert.InRange(engine.Position.TotalSeconds, 1.4, 1.7);
    }

    [Fact]
    public async Task BrokenAndMissingFiles_ReportFailure_WithTheirToken()
    {
        using var engine = MutedEngine();
        var failures = new List<int>();
        engine.MediaFailed += (t, _) =>
        {
            lock (failures)
            {
                failures.Add(t);
            }
        };

        var first = engine.Open(fixture.MissingPath, autoPlay: true, TimeSpan.Zero);
        await WaitUntil(() => failures.Count == 1, "missing file failure");
        var second = engine.Open(fixture.BrokenPath, autoPlay: true, TimeSpan.Zero);
        await WaitUntil(() => failures.Count == 2, "broken file failure");

        Assert.Equal([first, second], failures);
        Assert.False(engine.IsPlaying);
        Assert.False(engine.HasMedia);
    }

    [Fact]
    public async Task RapidTrackSwitching_OnlyTheLastOpenReportsEvents()
    {
        using var engine = MutedEngine();
        var openedTokens = new List<int>();
        engine.MediaOpened += t =>
        {
            lock (openedTokens)
            {
                openedTokens.Add(t);
            }
        };

        var last = 0;
        for (var i = 0; i < 12; i++)
        {
            last = engine.Open(fixture.Mp3Path, autoPlay: true, TimeSpan.Zero);
        }

        await WaitUntil(() => openedTokens.Contains(last), "last open reported");
        await Task.Delay(300);
        Assert.All(openedTokens, t => Assert.Equal(last, t));
        await WaitUntil(() => engine.Position > TimeSpan.FromMilliseconds(100), "playing after switching");
    }

    [Fact]
    public async Task Close_Unloads_AndVolumeIsClamped()
    {
        using var engine = MutedEngine();
        var opened = 0;
        engine.MediaOpened += _ => Interlocked.Increment(ref opened);
        engine.Open(fixture.Mp3Path, autoPlay: true, TimeSpan.Zero);
        await WaitUntil(() => opened == 1, "media opened");

        engine.Close();
        Assert.False(engine.HasMedia);
        Assert.False(engine.IsPlaying);
        Assert.Equal(TimeSpan.Zero, engine.Duration);
        Assert.Equal(TimeSpan.Zero, engine.Position);

        engine.Volume = 5;
        Assert.Equal(1, engine.Volume);
        engine.Volume = 0.25;
        Assert.Equal(0.25, engine.Volume, 3);
    }

    [Fact]
    public async Task Metadata_ReadsId3Tags_AndDuration()
    {
        var reader = new WindowsMetadataReader();
        var data = await reader.ReadAsync(fixture.Mp3Path);

        Assert.NotNull(data);
        Assert.Equal(Mp3Fixture.Title, data.Title);
        Assert.Equal(Mp3Fixture.Artist, data.Artist);
        Assert.Equal(Mp3Fixture.Album, data.Album);
        Assert.InRange(data.Duration.TotalSeconds, Mp3Fixture.Seconds - 0.3, Mp3Fixture.Seconds + 0.3);

        Assert.Null(await reader.ReadAsync(fixture.MissingPath));
        Assert.Null(await reader.ReadCoverAsync(fixture.Mp3Path, 128)); // the generated file has no cover art
    }

    [Fact]
    public async Task Controller_PlaysTwoRealTracksBackToBack_ThenRewinds()
    {
        var copy = Path.Combine(Path.GetDirectoryName(fixture.Mp3Path)!, $"second-{Guid.NewGuid():N}.mp3");
        File.Copy(fixture.Mp3Path, copy);

        using var player = new PlayerController(MutedEngine(), new Playlist(), new WindowsMetadataReader());
        var failures = new List<string>();
        player.TrackFailed += (_, e) => failures.Add(e.Message);
        player.AddPaths([fixture.Mp3Path, copy], play: false);

        player.TogglePlayPause();
        await WaitUntil(() => player.Position > TimeSpan.FromSeconds(1), "first track playing");
        player.Seek(TimeSpan.FromSeconds(2.5));

        await WaitUntil(() => player.Playlist.CurrentIndex == 1, "advance to second track");
        await WaitUntil(() => player.Position > TimeSpan.FromMilliseconds(300) && player.IsPlaying, "second track playing");
        player.Seek(TimeSpan.FromSeconds(2.5));

        // Without a UI thread the engine events run on pool threads here, so wait for the whole final state: the
        // track is switched a moment before the position is reset.
        await WaitUntil(() => !player.IsPlaying && player.Playlist.CurrentIndex == 0 && player.Position == TimeSpan.Zero,
            "stopped and rewound at the end");
        Assert.Empty(failures);
        Assert.Equal(TimeSpan.Zero, player.Position);
        await WaitUntil(() => player.Playlist.Tracks.All(t => t.MetadataLoaded), "tags loaded");
        Assert.Equal(Mp3Fixture.Title, player.Playlist.Tracks[0].Title);
    }
}
