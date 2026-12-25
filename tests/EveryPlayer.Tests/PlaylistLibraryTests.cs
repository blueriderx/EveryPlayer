using EveryPlayer.Core;

namespace EveryPlayer.Tests;

public class PlaylistLibraryTests
{
    private static (PlayerController Player, FakeEngine Engine, PlaylistLibrary Library) Make()
    {
        var engine = new FakeEngine();
        var player = new PlayerController(engine, new Playlist(new Random(1)), new FakeMetadata());
        player.AddPaths([@"C:\m\a.mp3", @"C:\m\b.mp3", @"C:\m\c.mp3"], play: false);
        return (player, engine, new PlaylistLibrary(player.Playlist));
    }

    [Fact]
    public void Favorites_AreMarkedInEveryList()
    {
        var (player, _, library) = Make();
        var changes = 0;
        library.Changed += () => changes++;
        var b = player.Playlist.Tracks[1];
        library.SetFavorite([b], true);
        library.SetFavorite([b], true);
        Assert.True(b.IsFavorite);
        Assert.True(changes > 0);
        var copy = Assert.Single(library.Favorites.Items.Tracks);
        Assert.NotSame(b, copy);
        Assert.Equal(("T:b", "Artist", true, true), (copy.Title, copy.Artist, copy.MetadataLoaded, copy.IsFavorite));

        var list = library.Create("x");
        library.CopyTo(list, player.Playlist.Tracks);
        Assert.Equal([false, true, false], list.Items.Tracks.Select(t => t.IsFavorite));
        list.Items.Add([@"c:\M\B.mp3"]); // the same file
        Assert.Equal(3, list.Items.Tracks.Count);

        library.Favorites.Items.Clear();
        Assert.All(library.All.SelectMany(l => l.Items.Tracks), t => Assert.False(t.IsFavorite));
    }

    [Fact]
    public void Lists_AreNamed_AndOnlyOwnOnesDeleted()
    {
        var (_, _, library) = Make();
        var one = library.Create("New");
        var two = library.Create("New");
        Assert.Equal(("New", "New 2"), (one.Name, two.Name));
        library.Rename(two, "  Jazz ");
        library.Rename(one, "jazz");
        library.Rename(one, "  ");
        library.Rename(library.Main, "x");
        Assert.Equal(("jazz 2", "Jazz", ""), (one.Name, two.Name, library.Main.Name));
        Assert.False(library.Delete(library.Main));
        Assert.False(library.Delete(library.Favorites));
        Assert.True(library.Delete(one));
        Assert.Equal(3, library.All.Count);
    }

    [Fact]
    public void PlayingFromAnotherList_GoesOnThere_WithTheSameModes()
    {
        var (player, engine, library) = Make();
        player.Play(player.Playlist.Tracks[0]);
        player.Playlist.Repeat = RepeatMode.All;
        var list = library.Create("x");
        player.AddPaths([@"C:\n\1.mp3", @"C:\n\2.mp3"], play: false, list.Items);
        Assert.Equal(@"C:\m\a.mp3", engine.CurrentPath); // adding elsewhere does not disturb
        Assert.Null(list.Items.Current);

        var states = 0;
        player.StateChanged += (_, _) => states++;
        player.Play(list.Items.Tracks[1], list.Items);
        Assert.Equal(@"C:\n\2.mp3", engine.CurrentPath);
        Assert.Null(library.Main.Items.Current);
        Assert.All(library.Main.Items.Tracks, t => Assert.False(t.IsCurrent));
        engine.CompleteOpen();
        engine.End();
        Assert.Equal(@"C:\n\1.mp3", engine.CurrentPath); // repeat all came along

        states = 0;
        library.Main.Items.Select(library.Main.Items.Tracks[0]);
        Assert.Equal(0, states); // the old list has no say any more

        player.Remove([library.Main.Items.Tracks[0]], library.Main.Items);
        Assert.Equal((2, @"C:\n\1.mp3"), (library.Main.Items.Tracks.Count, engine.CurrentPath));
        player.Remove([list.Items.Tracks[0]], list.Items);
        Assert.Equal(@"C:\n\2.mp3", engine.CurrentPath);
    }

    [Fact]
    public void Settings_KeepTheLists_AndReadOldFiles()
    {
        using var temp = new TempFolder();
        var store = new SettingsStore(temp.Path);
        store.Save(new AppSettings
        {
            Tracks = [new() { Path = "a" }],
            Favorites = [new() { Path = "a", Loudness = -12.5 }, new() { Path = " " }],
            Lists = [new() { Name = "Jazz", Tracks = [new() { Path = "b" }, new() { Path = "c" }] }, new() { Name = "" }],
            PlayingList = 2, ShownList = 1, CurrentIndex = 1, CrossfadeSeconds = 99, Levelling = true,
        });
        var loaded = store.Load();
        Assert.Equal((2, 1, 1, 12.0, true), (loaded.PlayingList, loaded.ShownList, loaded.CurrentIndex, loaded.CrossfadeSeconds, loaded.Levelling));
        Assert.Equal(-12.5, Assert.Single(loaded.Favorites).Loudness);
        Assert.Equal(["b", "c"], Assert.Single(loaded.Lists).Tracks.Select(t => t.Path));

        File.WriteAllText(store.FilePath, """{"Tracks":[{"Path":"x"},null],"CurrentIndex":0,"PlayingList":7,"Lists":[null],"Favorites":null}""");
        loaded = store.Load();
        Assert.Equal((0, 0), (loaded.PlayingList, loaded.CurrentIndex));
        Assert.Single(loaded.Tracks);
        Assert.Empty(loaded.Favorites);
        Assert.Empty(loaded.Lists);
    }
}
