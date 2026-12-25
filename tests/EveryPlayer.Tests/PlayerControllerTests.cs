using EveryPlayer.Core;

namespace EveryPlayer.Tests;

/// <summary>An engine that records what it was asked to do and lets the test fire the media events.</summary>
internal sealed class FakeEngine : IAudioEngine
{
    private int _token;

    public List<(string Path, bool AutoPlay, TimeSpan StartAt)> Opens { get; } = [];
    public HashSet<string> Broken { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? CurrentPath { get; private set; }
    public int CurrentToken => _token;
    public bool Disposed { get; private set; }

    public bool IsPlaying { get; private set; }
    public bool HasMedia { get; private set; }
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; set; }
    public double Volume { get; set; } = 1;
    public bool IsMuted { get; set; }
    public double Speed { get; set; } = 1;

    public event Action? StateChanged;
    public event Action<int>? MediaOpened;
    public event Action<int>? MediaEnded;
    public event Action<int, string>? MediaFailed;
    public event Action? NextRequested;
    public event Action? PreviousRequested;

    public int Open(string path, bool autoPlay, TimeSpan startAt)
    {
        _token++;
        Opens.Add((path, autoPlay, startAt));
        CurrentPath = path;
        HasMedia = false;
        IsPlaying = autoPlay;
        Position = startAt;
        StateChanged?.Invoke();
        return _token;
    }

    public void Play()
    {
        IsPlaying = true;
        StateChanged?.Invoke();
    }

    public void Pause()
    {
        IsPlaying = false;
        StateChanged?.Invoke();
    }

    public void Close()
    {
        _token++;
        CurrentPath = null;
        HasMedia = false;
        IsPlaying = false;
        Position = TimeSpan.Zero;
        StateChanged?.Invoke();
    }

    public void Dispose() => Disposed = true;

    /// <summary>Completes the pending open: success, or failure for paths listed in <see cref="Broken"/>.</summary>
    public void CompleteOpen(TimeSpan? duration = null)
    {
        if (CurrentPath is not null && Broken.Contains(CurrentPath))
        {
            IsPlaying = false;
            MediaFailed?.Invoke(_token, "broken");
            return;
        }

        HasMedia = true;
        Duration = duration ?? TimeSpan.FromMinutes(3);
        MediaOpened?.Invoke(_token);
    }

    public void End(int? token = null)
    {
        IsPlaying = false;
        MediaEnded?.Invoke(token ?? _token);
    }

    public void RaiseNext() => NextRequested?.Invoke();

    public void RaisePrevious() => PreviousRequested?.Invoke();
}

internal sealed class FakeMetadata : IMetadataReader
{
    public Task<TrackMetadata?> ReadAsync(string path) =>
        Task.FromResult<TrackMetadata?>(path.Contains("notags")
            ? new TrackMetadata(null, null, null, TimeSpan.Zero)
            : new TrackMetadata("T:" + Path.GetFileNameWithoutExtension(path), "Artist", "Album", TimeSpan.FromSeconds(95)));

    public Task<byte[]?> ReadCoverAsync(string path, int size) => Task.FromResult<byte[]?>(null);
}

public class PlayerControllerTests
{
    private static readonly string[] Three = [@"C:\m\a.mp3", @"C:\m\b.mp3", @"C:\m\c.mp3"];

    private static (PlayerController Player, FakeEngine Engine) Make(params string[] paths)
    {
        var engine = new FakeEngine();
        var player = new PlayerController(engine, new Playlist(new Random(1)), new FakeMetadata());
        if (paths.Length > 0)
        {
            player.AddPaths(paths, play: false);
        }

        return (player, engine);
    }

    [Fact]
    public void AddWithoutPlay_SelectsFirstTrack_ButDoesNotOpenIt()
    {
        var (player, engine) = Make(Three);

        Assert.Equal(Three[0], player.Current!.Path);
        Assert.Empty(engine.Opens);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public void AddWithPlay_StartsFirstAddedTrack()
    {
        var (player, engine) = Make(Three);
        player.AddPaths([@"C:\m\d.mp3", @"C:\m\e.mp3"], play: true);

        Assert.Equal(@"C:\m\d.mp3", engine.CurrentPath);
        Assert.True(player.IsPlaying);
    }

    [Fact]
    public void AddWithoutPlay_DoesNotInterruptPlayback()
    {
        var (player, engine) = Make(Three);
        player.TogglePlayPause();
        engine.CompleteOpen();
        player.AddPaths([@"C:\m\d.mp3"], play: false);

        Assert.Single(engine.Opens);
        Assert.Equal(Three[0], player.Current!.Path);
    }

    [Fact]
    public void Toggle_OpensSelectedTrack_ThenPausesAndResumes()
    {
        var (player, engine) = Make(Three);

        player.TogglePlayPause();
        Assert.Equal((Three[0], true, TimeSpan.Zero), engine.Opens.Single());
        engine.CompleteOpen();

        player.TogglePlayPause();
        Assert.False(player.IsPlaying);
        player.TogglePlayPause();
        Assert.True(player.IsPlaying);
        Assert.Single(engine.Opens);
    }

    [Fact]
    public void Toggle_OnEmptyPlaylist_DoesNothing()
    {
        var (player, engine) = Make();
        player.TogglePlayPause();
        player.Next();
        player.Previous();
        Assert.Empty(engine.Opens);
    }

    [Fact]
    public void TrackEnd_AdvancesToNext_AndPlaysIt()
    {
        var (player, engine) = Make(Three);
        player.TogglePlayPause();
        engine.CompleteOpen();
        engine.End();

        Assert.Equal(Three[1], engine.CurrentPath);
        Assert.True(player.IsPlaying);
    }

    [Fact]
    public void EndOfList_WithoutRepeat_RewindsToFirstTrack_AndStops()
    {
        var (player, engine) = Make(Three);
        player.Play(player.Playlist.Tracks[2]);
        engine.CompleteOpen();
        engine.End();

        Assert.False(player.IsPlaying);
        Assert.Equal(Three[0], player.Current!.Path);
        Assert.Null(engine.CurrentPath);
        Assert.Equal(TimeSpan.Zero, player.Position);

        player.TogglePlayPause();
        Assert.Equal(Three[0], engine.CurrentPath);
        Assert.True(player.IsPlaying);
    }

    [Fact]
    public void RepeatOne_ReplaysSameTrackOnEnd()
    {
        var (player, engine) = Make(Three);
        player.Playlist.Repeat = RepeatMode.One;
        player.Play(player.Playlist.Tracks[1]);
        engine.CompleteOpen();
        engine.End();

        Assert.Equal(2, engine.Opens.Count);
        Assert.Equal(Three[1], engine.CurrentPath);
        Assert.True(player.IsPlaying);
    }

    [Fact]
    public void StaleEndEvent_FromReplacedTrack_IsIgnored()
    {
        var (player, engine) = Make(Three);
        player.TogglePlayPause();
        engine.CompleteOpen();
        var oldToken = engine.CurrentToken;

        player.Next();                // now on b
        engine.End(oldToken);         // a's "ended" arrives late

        Assert.Equal(Three[1], player.Current!.Path);
        Assert.Equal(2, engine.Opens.Count);
    }

    [Fact]
    public void Previous_RestartsTrackWhenPastThreshold_OtherwiseGoesBack()
    {
        var (player, engine) = Make(Three);
        player.Play(player.Playlist.Tracks[1]);
        engine.CompleteOpen();

        engine.Position = TimeSpan.FromSeconds(10);
        player.Previous();
        Assert.Equal(TimeSpan.Zero, engine.Position);
        Assert.Equal(Three[1], player.Current!.Path);

        engine.Position = TimeSpan.FromSeconds(1);
        player.Previous();
        Assert.Equal(Three[0], player.Current!.Path);
        Assert.Equal(Three[0], engine.CurrentPath);
    }

    [Fact]
    public void BrokenTrack_IsMarkedAndSkipped()
    {
        var (player, engine) = Make(Three);
        engine.Broken.Add(Three[0]);
        var failures = new List<string>();
        player.TrackFailed += (_, e) => failures.Add(e.Track.Path);

        player.TogglePlayPause();
        engine.CompleteOpen(); // a fails -> b opens
        engine.CompleteOpen(); // b opens fine

        Assert.Equal([Three[0]], failures);
        Assert.True(player.Playlist.Tracks[0].Failed);
        Assert.Equal(Three[1], player.Current!.Path);
        Assert.True(player.IsPlaying);
    }

    [Theory]
    [InlineData(RepeatMode.Off)]
    [InlineData(RepeatMode.All)]
    [InlineData(RepeatMode.One)]
    public void AllTracksBroken_StopsInsteadOfLoopingForever(RepeatMode repeat)
    {
        var (player, engine) = Make(Three);
        player.Playlist.Repeat = repeat;
        foreach (var p in Three)
        {
            engine.Broken.Add(p);
        }

        player.TogglePlayPause();
        for (var i = 0; i < 50 && engine.CurrentPath is not null; i++)
        {
            engine.CompleteOpen();
        }

        Assert.Null(engine.CurrentPath);
        Assert.False(player.IsPlaying);
        Assert.True(engine.Opens.Count <= Three.Length);
    }

    [Fact]
    public void RestoreSession_ResumesFromSavedPosition_OnFirstPlay()
    {
        var (player, engine) = Make(Three);
        var saved = TimeSpan.FromSeconds(42);
        player.RestoreSession(player.Playlist.Tracks[1], saved);

        Assert.Empty(engine.Opens);
        Assert.Equal(saved, player.Position);

        player.TogglePlayPause();
        Assert.Equal((Three[1], true, saved), engine.Opens.Single());
    }

    [Fact]
    public void Seek_BeforeOpening_MovesTheResumePoint_AndClampsToDuration()
    {
        var (player, engine) = Make(Three);
        player.Current!.Duration = TimeSpan.FromSeconds(100);

        player.Seek(TimeSpan.FromSeconds(500));
        Assert.Equal(TimeSpan.FromSeconds(100), player.Position);
        player.Seek(TimeSpan.FromSeconds(-5));
        Assert.Equal(TimeSpan.Zero, player.Position);

        player.Seek(TimeSpan.FromSeconds(30));
        player.TogglePlayPause();
        Assert.Equal(TimeSpan.FromSeconds(30), engine.Opens.Single().StartAt);
    }

    [Fact]
    public void RemovingPlayingTrack_ContinuesWithNext_RemovingLastOneStops()
    {
        var (player, engine) = Make(Three);
        player.TogglePlayPause();
        engine.CompleteOpen();

        player.Remove([player.Current!]);
        Assert.Equal(Three[1], engine.CurrentPath);
        Assert.True(player.IsPlaying);

        player.Remove(player.Playlist.Tracks.ToList());
        Assert.Null(player.Current);
        Assert.Null(engine.CurrentPath);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public void RemovingCurrentTrackWhilePaused_SelectsNextWithoutPlaying()
    {
        var (player, engine) = Make(Three);
        player.Remove([player.Current!]);

        Assert.Equal(Three[1], player.Current!.Path);
        Assert.False(player.IsPlaying);
        Assert.Null(engine.CurrentPath);
    }

    [Fact]
    public void Clear_UnloadsEverything()
    {
        var (player, engine) = Make(Three);
        player.TogglePlayPause();
        engine.CompleteOpen();
        player.Clear();

        Assert.Empty(player.Playlist.Tracks);
        Assert.Null(engine.CurrentPath);
        Assert.Equal(TimeSpan.Zero, player.Duration);
    }

    [Fact]
    public void Volume_IsClamped_AndRaisingItUnmutes()
    {
        var (player, engine) = Make();
        var changes = 0;
        player.VolumeChanged += (_, _) => changes++;

        player.Volume = 1.7;
        Assert.Equal(1, engine.Volume);
        player.Volume = -1;
        Assert.Equal(0, engine.Volume);
        player.Volume = double.NaN;
        Assert.Equal(0, engine.Volume);

        player.IsMuted = true;
        player.Volume = 0.4;
        Assert.False(engine.IsMuted);
        Assert.Equal(5, changes);
    }

    [Fact]
    public void SystemMediaKeys_DriveNextAndPrevious()
    {
        var (player, engine) = Make(Three);
        player.TogglePlayPause();
        engine.CompleteOpen();

        engine.RaiseNext();
        Assert.Equal(Three[1], player.Current!.Path);
        engine.CompleteOpen();
        engine.RaisePrevious();
        Assert.Equal(Three[0], player.Current!.Path);
    }

    [Fact]
    public void Metadata_IsAppliedInBackground_AndFileNameIsKeptWhenThereAreNoTags()
    {
        var (player, _) = Make(@"C:\m\song.mp3", @"C:\m\notags.mp3");
        var a = player.Playlist.Tracks[0];
        var b = player.Playlist.Tracks[1];

        Assert.Equal("T:song", a.Title);
        Assert.Equal("Artist", a.Artist);
        Assert.Equal("1:35", a.DurationText);
        Assert.True(a.MetadataLoaded);

        Assert.Equal("notags", b.Title);
        Assert.Equal("", b.Artist);
        Assert.Equal("", b.DurationText);
        Assert.True(b.MetadataLoaded);
    }

    [Fact]
    public void Opened_FillsInDuration_AndStateChangedFires()
    {
        var (player, engine) = Make(@"C:\m\notags.mp3");
        var states = 0;
        player.StateChanged += (_, _) => states++;

        player.TogglePlayPause();
        engine.CompleteOpen(TimeSpan.FromSeconds(61));

        Assert.Equal("1:01", player.Current!.DurationText);
        Assert.Equal(TimeSpan.FromSeconds(61), player.Duration);
        Assert.True(states >= 2);
    }

    [Fact]
    public void Dispose_DisposesEngine_AndSilencesEvents()
    {
        var (player, engine) = Make(Three);
        var states = 0;
        player.StateChanged += (_, _) => states++;
        player.Dispose();
        engine.Play();

        Assert.True(engine.Disposed);
        Assert.Equal(0, states);
    }
}
