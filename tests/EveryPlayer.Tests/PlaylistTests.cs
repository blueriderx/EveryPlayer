using EveryPlayer.Core;

namespace EveryPlayer.Tests;

public class PlaylistTests
{
    private static Playlist Make(int count, int seed = 1)
    {
        var p = new Playlist(new Random(seed));
        p.Add(Enumerable.Range(1, count).Select(i => $@"C:\music\{i:00}.mp3"));
        return p;
    }

    [Fact]
    public void Add_SkipsDuplicates_CaseInsensitively_AndReturnsExistingTrack()
    {
        var p = Make(2);
        var result = p.Add([@"C:\MUSIC\01.MP3", @"C:\music\03.mp3"]);

        Assert.Equal(3, p.Tracks.Count);
        Assert.Same(p.Tracks[0], result[0]);
        Assert.Same(p.Tracks[2], result[1]);
    }

    [Fact]
    public void MoveNext_WalksInOrder_AndStopsAtEndWithoutRepeat()
    {
        var p = Make(3);
        Assert.True(p.MoveNext(false));
        Assert.Equal(0, p.CurrentIndex);
        Assert.True(p.MoveNext(false));
        Assert.True(p.MoveNext(false));
        Assert.Equal(2, p.CurrentIndex);

        Assert.False(p.MoveNext(false));
        Assert.Equal(2, p.CurrentIndex);
    }

    [Fact]
    public void MoveNext_RepeatAll_WrapsToStart()
    {
        var p = Make(2);
        p.Repeat = RepeatMode.All;
        p.Select(p.Tracks[1]);

        Assert.True(p.MoveNext(false));
        Assert.Equal(0, p.CurrentIndex);
    }

    [Fact]
    public void MoveNext_RepeatOne_StaysOnAutoAdvance_ButNextButtonMovesOn()
    {
        var p = Make(3);
        p.Repeat = RepeatMode.One;
        p.Select(p.Tracks[1]);

        Assert.True(p.MoveNext(userInitiated: false));
        Assert.Equal(1, p.CurrentIndex);

        Assert.True(p.MoveNext(userInitiated: true));
        Assert.Equal(2, p.CurrentIndex);
    }

    [Fact]
    public void NextButton_WrapsAtEnd_EvenWithoutRepeat()
    {
        var p = Make(3);
        p.Select(p.Tracks[2]);

        Assert.True(p.MoveNext(userInitiated: true));
        Assert.Equal(0, p.CurrentIndex);
    }

    [Fact]
    public void MovePrevious_StaysOnFirst_UnlessRepeatAll()
    {
        var p = Make(3);
        p.Select(p.Tracks[0]);
        Assert.True(p.MovePrevious());
        Assert.Equal(0, p.CurrentIndex);

        p.Repeat = RepeatMode.All;
        Assert.True(p.MovePrevious());
        Assert.Equal(2, p.CurrentIndex);
    }

    [Fact]
    public void EmptyPlaylist_HasNothingToMoveTo()
    {
        var p = new Playlist();
        Assert.False(p.MoveNext(true));
        Assert.False(p.MovePrevious());
        Assert.False(p.MoveToStart());
        Assert.Null(p.Current);
        Assert.Equal(-1, p.CurrentIndex);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(42)]
    public void Shuffle_PlaysEveryTrackExactlyOncePerPass_StartingWithCurrent(int seed)
    {
        var p = Make(20, seed);
        p.Select(p.Tracks[5]);
        p.Shuffle = true;

        var played = new List<Track> { p.Current! };
        while (p.MoveNext(false))
        {
            played.Add(p.Current!);
        }

        Assert.Same(p.Tracks[5], played[0]);
        Assert.Equal(20, played.Count);
        Assert.Equal(20, played.Distinct().Count());
        Assert.NotEqual(p.Tracks.Skip(5).Concat(p.Tracks.Take(5)), played);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(11)]
    public void Shuffle_RepeatAll_StartsNewPass_WithoutImmediateRepeat(int seed)
    {
        var p = Make(4, seed);
        p.Shuffle = true;
        p.Repeat = RepeatMode.All;
        p.MoveNext(false);

        Track? previous = p.Current;
        for (var i = 0; i < 200; i++)
        {
            Assert.True(p.MoveNext(false));
            Assert.NotSame(previous, p.Current);
            previous = p.Current;
        }
    }

    [Fact]
    public void Shuffle_PreviousWalksBackThroughWhatWasPlayed()
    {
        var p = Make(10, 5);
        p.Shuffle = true;
        p.MoveNext(false);
        var first = p.Current;
        p.MoveNext(false);
        var second = p.Current;
        p.MoveNext(false);

        p.MovePrevious();
        Assert.Same(second, p.Current);
        p.MovePrevious();
        Assert.Same(first, p.Current);
    }

    [Fact]
    public void Shuffle_TracksAddedLater_AreStillPlayedInThisPass()
    {
        var p = Make(5, 9);
        p.Shuffle = true;
        p.MoveNext(false);
        p.MoveNext(false);
        var added = p.Add([@"C:\music\new1.mp3", @"C:\music\new2.mp3"]);

        var upcoming = new List<Track>();
        while (p.MoveNext(false))
        {
            upcoming.Add(p.Current!);
        }

        Assert.Contains(added[0], upcoming);
        Assert.Contains(added[1], upcoming);
        Assert.Equal(5, upcoming.Count); // 3 old ones left + 2 new
    }

    [Fact]
    public void Remove_BeforeCurrent_KeepsCurrentTrack()
    {
        var p = Make(4);
        p.Select(p.Tracks[2]);
        var current = p.Current;

        Assert.False(p.Remove(p.Tracks[0]));
        Assert.Same(current, p.Current);
        Assert.Equal(1, p.CurrentIndex);
    }

    [Fact]
    public void Remove_Current_MovesToFollowingTrack_OrPreviousAtEnd_OrNone()
    {
        var p = Make(3);
        p.Select(p.Tracks[1]);
        var following = p.Tracks[2];

        Assert.True(p.Remove(p.Tracks[1]));
        Assert.Same(following, p.Current);

        var remaining = p.Tracks[0];
        Assert.True(p.Remove(following));
        Assert.Same(remaining, p.Current);

        Assert.True(p.Remove(remaining));
        Assert.Null(p.Current);
        Assert.Empty(p.Tracks);
    }

    [Fact]
    public void IsCurrentFlag_FollowsCurrentTrack()
    {
        var p = Make(3);
        p.Select(p.Tracks[0]);
        p.MoveNext(true);

        Assert.False(p.Tracks[0].IsCurrent);
        Assert.True(p.Tracks[1].IsCurrent);
        p.Clear();
        Assert.Null(p.Current);
    }

    [Fact]
    public void MoveNextAfterFailure_IgnoresRepeatOne_AndStopsAtEndWithoutRepeatAll()
    {
        var p = Make(2);
        p.Repeat = RepeatMode.One;
        p.Select(p.Tracks[0]);

        Assert.True(p.MoveNextAfterFailure());
        Assert.Equal(1, p.CurrentIndex);
        Assert.False(p.MoveNextAfterFailure());
    }

    [Fact]
    public void Events_FireOnCurrentAndContentChanges()
    {
        var p = new Playlist();
        int current = 0, changed = 0;
        p.CurrentChanged += (_, _) => current++;
        p.Changed += (_, _) => changed++;

        p.Add([@"C:\a.mp3", @"C:\b.mp3"]);
        Assert.Equal(1, changed);
        p.Select(p.Tracks[0]);
        Assert.Equal(1, current);
        p.Select(p.Tracks[0]);
        Assert.Equal(1, current); // same track: no event
        p.Shuffle = true;
        p.Repeat = RepeatMode.All;
        Assert.True(changed >= 4);
    }
}
