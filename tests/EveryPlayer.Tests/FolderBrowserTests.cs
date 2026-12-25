using EveryPlayer.Core;

namespace EveryPlayer.Tests;

public class FolderBrowserTests
{
    [Fact]
    public void Files_AreOnlyThoseOfTheFolder_InNaturalOrder()
    {
        using var temp = new TempFolder();
        foreach (var name in new[] { "10.mp3", "2.mp3", "a.txt", "list.m3u", "clip.mkv" })
        {
            File.WriteAllText(Path.Combine(temp.Path, name), "");
        }

        var sub = Directory.CreateDirectory(Path.Combine(temp.Path, "sub")).FullName;
        File.WriteAllText(Path.Combine(sub, "deep.mp3"), "");
        var hidden = Directory.CreateDirectory(Path.Combine(temp.Path, "hidden"));
        hidden.Attributes |= FileAttributes.Hidden;

        Assert.Equal(["2.mp3", "10.mp3", "clip.mkv"], FolderBrowser.Files(temp.Path)!.Select(Path.GetFileName));
        Assert.Equal([("sub", false)], FolderBrowser.Inside(temp.Path).Select(p => (p.Name, p.HasFolders)));
        Assert.Null(FolderBrowser.Files(Path.Combine(temp.Path, "gone")));
        Assert.Empty(FolderBrowser.Inside(Path.Combine(temp.Path, "gone")));
        Assert.Contains(FolderBrowser.Places(), p => p.Kind == PlaceKind.Drive);
    }

    [Theory]
    [InlineData(@"C:\Music\a", @"c:\music", true)]
    [InlineData(@"C:\Music", @"C:\Music\", true)]
    [InlineData(@"C:\Music", @"C:\", true)]
    [InlineData(@"C:\Musical", @"C:\Music", false)]
    [InlineData(@"D:\Music", @"C:\", false)]
    public void IsWithin_ComparesWholeNames(string path, string outer, bool expected) => Assert.Equal(expected, FolderBrowser.IsWithin(path, outer));

    [Fact]
    public void AFolder_IsPlayedLikeAList_ButIsNoPlaylist()
    {
        var engine = new FakeEngine();
        var player = new PlayerController(engine, new Playlist(new Random(1)), new FakeMetadata());
        player.AddPaths([@"C:\m\a.mp3"], play: false);
        var library = new PlaylistLibrary(player.Playlist);
        library.SetFavorite(player.Playlist.Tracks, true);

        var folder = library.OpenFolder(@"C:\m", [@"C:\m\a.mp3", @"C:\m\b.mp3"], library.Main);
        Assert.Equal(2, library.All.Count);
        Assert.Equal([true, false], folder.Items.Tracks.Select(t => t.IsFavorite));
        player.Play(folder.Items.Tracks[0], folder.Items);
        engine.CompleteOpen();
        engine.End();
        Assert.Equal(@"C:\m\b.mp3", engine.CurrentPath);
        library.SetFavorite([folder.Items.Tracks[1]], true);
        Assert.True(folder.Items.Tracks[1].IsFavorite);
        Assert.Equal(3, library.Everywhere(@"c:\M\a.mp3").Count());

        // Seen again while it plays: the same list, up to date, and the music goes on.
        var again = library.OpenFolder(@"c:\M\", [@"C:\m\b.mp3", @"C:\m\c.mp3"], folder);
        Assert.Same(folder, again);
        Assert.Equal(["b", "c"], again.Items.Tracks.Select(t => Path.GetFileNameWithoutExtension(t.Path)));
        Assert.Equal(@"C:\m\b.mp3", player.Current!.Path);
        Assert.NotSame(folder, library.OpenFolder(@"C:\m", [@"C:\m\b.mp3"]));
    }
}
