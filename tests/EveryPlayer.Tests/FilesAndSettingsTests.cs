using EveryPlayer.Core;

namespace EveryPlayer.Tests;

public sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "EveryPlayerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string relative, string content = "x")
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

public class MediaFilesTests
{
    [Theory]
    [InlineData(@"C:\a\song.mp3", true)]
    [InlineData(@"C:\a\SONG.MP3", true)]
    [InlineData(@"C:\a\song.flac", true)]
    [InlineData(@"C:\a\cover.jpg", false)]
    [InlineData(@"C:\a\noextension", false)]
    [InlineData(@"C:\a\song.mp3.txt", false)]
    public void IsSupported_GoesByExtension(string path, bool expected) =>
        Assert.Equal(expected, MediaFiles.IsSupported(path));

    [Fact]
    public void NaturalComparer_SortsNumbersByValue()
    {
        string[] names = ["track10.mp3", "track2.mp3", "Track1.mp3", "track02b.mp3", "a.mp3", "10.mp3", "9.mp3"];
        var sorted = names.OrderBy(n => n, NaturalComparer.Instance).ToArray();

        Assert.Equal(["9.mp3", "10.mp3", "a.mp3", "Track1.mp3", "track2.mp3", "track02b.mp3", "track10.mp3"], sorted);
    }

    [Fact]
    public void NaturalComparer_IsAConsistentOrdering()
    {
        string?[] values = [null, "", "1", "01", "001", "a", "A", "a1", "a01", "a1b", "b", "10", "9", "가", "나2", "나10"];
        foreach (var x in values)
        {
            Assert.Equal(0, NaturalComparer.Instance.Compare(x, x));
            foreach (var y in values)
            {
                Assert.Equal(
                    Math.Sign(NaturalComparer.Instance.Compare(x, y)),
                    -Math.Sign(NaturalComparer.Instance.Compare(y, x)));
            }
        }
    }

    [Fact]
    public void Expand_WalksFoldersRecursively_KeepsOnlyAudio_InNaturalOrder()
    {
        using var temp = new TempFolder();
        temp.File(@"album\10 - ten.mp3");
        temp.File(@"album\2 - two.mp3");
        temp.File(@"album\cover.jpg");
        temp.File(@"album\disc2\1 - one.flac");
        var single = temp.File("loose.wav");
        temp.File("notes.txt");

        var result = MediaFiles.Expand(
        [
            System.IO.Path.Combine(temp.Path, "album"),
            single,
            System.IO.Path.Combine(temp.Path, "notes.txt"),
            System.IO.Path.Combine(temp.Path, "missing.mp3"),
            "",
        ]);

        Assert.Equal(
            ["2 - two.mp3", "10 - ten.mp3", "1 - one.flac", "loose.wav"],
            result.Select(e => System.IO.Path.GetFileName(e.Path)));
    }
}

public class TimeFormatTests
{
    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(9, "0:09")]
    [InlineData(187, "3:07")]
    [InlineData(3599, "59:59")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-5, "0:00")]
    public void Short_FormatsLikeAPlayer(int seconds, string expected) =>
        Assert.Equal(expected, TimeFormat.Short(TimeSpan.FromSeconds(seconds)));
}

public class SettingsStoreTests
{
    [Fact]
    public void Load_WithoutFile_GivesDefaults()
    {
        using var temp = new TempFolder();
        var settings = new SettingsStore(temp.Path).Load();

        Assert.Equal(0.7, settings.Volume);
        Assert.True(settings.BarVisible);
        Assert.Empty(settings.Tracks);
        Assert.Equal(-1, settings.CurrentIndex);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsEverything()
    {
        using var temp = new TempFolder();
        var store = new SettingsStore(System.IO.Path.Combine(temp.Path, "nested", "folder"));
        store.Save(new AppSettings
        {
            Volume = 0.35,
            Muted = true,
            Shuffle = true,
            Repeat = RepeatMode.One,
            CurrentIndex = 1,
            PositionSeconds = 12.5,
            BarVisible = false,
            BarOffset = 40,
            Window = new SavedWindow { Left = -500, Top = 20, Width = 900, Height = 600, Maximized = true },
            BarWidth = 260, BarCompact = true, CoverEffect = CoverEffect.Ring, SkipSilence = true, EqualizerOn = true, EqualizerGains = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
            Tracks =
            [
                new SavedTrack { Path = @"C:\음악\하나.mp3", Title = "하나", Artist = "가수", DurationSeconds = 200, MetadataLoaded = true },
                new SavedTrack { Path = @"C:\m\two #2 100%.mp3" },
            ],
        });

        var loaded = store.Load();
        Assert.Equal(0.35, loaded.Volume);
        Assert.True(loaded.Muted);
        Assert.True(loaded.Shuffle);
        Assert.Equal(RepeatMode.One, loaded.Repeat);
        Assert.Equal(1, loaded.CurrentIndex);
        Assert.Equal(12.5, loaded.PositionSeconds);
        Assert.False(loaded.BarVisible);
        Assert.Equal(40, loaded.BarOffset);
        Assert.True(loaded.Window is { Left: -500, Top: 20, Width: 900, Height: 600, Maximized: true });
        Assert.Equal(260, loaded.BarWidth);
        Assert.Equal((true, CoverEffect.Ring, true, true, 140.0), (loaded.BarCompact, loaded.CoverEffect, loaded.SkipSilence, loaded.EqualizerOn, loaded.ShownBarWidth));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], loaded.EqualizerGains!);
        Assert.Equal(@"C:\음악\하나.mp3", loaded.Tracks[0].Path);
        Assert.Equal("가수", loaded.Tracks[0].Artist);
        Assert.True(loaded.Tracks[0].MetadataLoaded);
        Assert.Equal(@"C:\m\two #2 100%.mp3", loaded.Tracks[1].Path);
        Assert.False(File.Exists(store.FilePath + ".tmp"));
    }

    [Fact]
    public void Load_DamagedFile_StartsFresh_AndKeepsACopy()
    {
        using var temp = new TempFolder();
        var store = new SettingsStore(temp.Path);
        File.WriteAllText(store.FilePath, "{ this is not json");

        var settings = store.Load();

        Assert.Equal(0.7, settings.Volume);
        Assert.True(File.Exists(store.FilePath + ".bad"));
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public void Load_OutOfRangeValues_AreSanitized()
    {
        using var temp = new TempFolder();
        var store = new SettingsStore(temp.Path);
        File.WriteAllText(store.FilePath, """
            {
              "Volume": 9, "BarWidth": 5, "BarOffset": -3, "Window": { "Left": 10, "Width": 0 }, "PositionSeconds": -1,
              "Repeat": 77, "CurrentIndex": 12, "Tracks": [ { "Path": "" }, null, { "Path": "C:\\a.mp3" } ]
            }
            """);

        var s = store.Load();

        Assert.Equal(1, s.Volume);
        Assert.Equal(160, s.BarWidth);
        Assert.Null(s.BarOffset);
        Assert.Null(s.Window); // of no use without a size
        Assert.Equal(0, s.PositionSeconds);
        Assert.Equal(RepeatMode.Off, s.Repeat);
        Assert.Single(s.Tracks);
        Assert.Equal(0, s.CurrentIndex);
    }

    [Fact]
    public void ResolveDirectory_PrefersWritableAppFolder_ElseFallsBack()
    {
        using var temp = new TempFolder();
        Assert.Equal(temp.Path, SettingsStore.ResolveDirectory(temp.Path, @"C:\fallback"));

        var missing = System.IO.Path.Combine(temp.Path, "does-not-exist");
        Assert.Equal(@"C:\fallback", SettingsStore.ResolveDirectory(missing, @"C:\fallback"));

        // An installed copy uses the per-user folder even though its own folder is writable.
        temp.File(SettingsStore.InstalledMarker);
        Assert.Equal(@"C:\fallback", SettingsStore.ResolveDirectory(temp.Path, @"C:\fallback"));
    }
}
