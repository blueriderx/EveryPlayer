using System.Text;
using EveryPlayer.Core;

namespace EveryPlayer.Tests;

public class LyricsTests
{
    private static readonly byte[] Mp3Frame = [0xFF, 0xFB, 0x90, 0x00];

    private static byte[] Id3(byte version, byte flags, params (string Id, byte[] Body)[] frames)
    {
        var all = frames.SelectMany(f => (byte[])
            [.. Encoding.ASCII.GetBytes(f.Id), .. version == 4 ? Safe(f.Body.Length) : Big(f.Body.Length), 0, 0, .. f.Body]).ToArray();
        return [.. "ID3"u8, version, 0, flags, .. Safe(all.Length + 20), .. all, .. new byte[20], .. Mp3Frame];
    }

    private static byte[] Safe(int n) => [(byte)(n >> 21 & 127), (byte)(n >> 14 & 127), (byte)(n >> 7 & 127), (byte)(n & 127)];

    private static byte[] Big(int n) => [(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n];

    private static Lyrics? Read(byte[] file, string name = "song.mp3")
    {
        using var temp = new TempFolder();
        var path = temp.File(name);
        File.WriteAllBytes(path, file);
        return LyricsReader.Read(path);
    }

    [Fact]
    public void Lrc_SortsRepeatedStamps_AppliesOffset_AndDropsTagsAndWordStamps()
    {
        var l = Lyrics.Parse("[ti:제목]\r\n[offset:500]\r\n[00:10.50][01:00]후렴\r\n[00:05.5]<00:05.5>첫 <00:06.0>줄\r\n[00:20:25]\r\nnot timed")!;

        Assert.True(l.IsSynced);
        Assert.Equal(["첫 줄", "후렴", "", "후렴"], l.Lines.Select(x => x.Text));
        Assert.Equal([5.0, 10.0, 19.75, 59.5], l.Lines.Select(x => x.Time!.Value.TotalSeconds));
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, 0)]
    [InlineData(2.9, 0)]
    [InlineData(3, 2)]
    [InlineData(500, 3)]
    public void IndexAt_FindsTheLineBeingSung(double seconds, int expected) =>
        Assert.Equal(expected, Lyrics.Parse("[0:01]a\n[0:03]b\n[0:03]c\n[0:09]d")!.IndexAt(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void PlainText_KeepsInnerBlankLines_AndHasNoTiming()
    {
        var l = Lyrics.Parse("\n\n[Verse 1]\none\n\ntwo\n\n")!;
        Assert.False(l.IsSynced);
        Assert.Equal(["[Verse 1]", "one", "", "two"], l.Lines.Select(x => x.Text));
        Assert.Equal(-1, l.IndexAt(TimeSpan.FromSeconds(9)));
        Assert.Null(Lyrics.Parse(" \r\n "));
        Assert.Null(Lyrics.Parse("[ti:only a title]"));
    }

    [Fact]
    public void Sidecar_IsReadInUtf8Utf16AndKoreanCodePage_AndWinsOverTheTag()
    {
        const string text = "[00:01.00]안녕 세상";
        var korean = CodePagesEncodingProvider.Instance.GetEncoding(949)!;
        foreach (var bytes in new[]
                 {
                     Encoding.UTF8.GetBytes(text), [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)],
                     [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)], korean.GetBytes(text),
                 })
        {
            using var temp = new TempFolder();
            var path = temp.File("노래 #1.mp3");
            File.WriteAllBytes(path, Id3(3, 0, ("USLT", [0, .. "eng"u8, 0, .. "tag"u8])));
            File.WriteAllBytes(Path.ChangeExtension(path, ".lrc"), bytes);
            Assert.Equal("안녕 세상", Assert.Single(LyricsReader.Read(path)!.Lines).Text);
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Mp3_Uslt_IsRead_BehindLargerFrames(byte version)
    {
        byte[] utf16 = [1, .. "kor"u8, 0xFF, 0xFE, 0, 0, 0xFF, 0xFE, .. Encoding.Unicode.GetBytes("첫 줄\n둘째 줄")];
        var l = Read(Id3(version, 0, ("APIC", new byte[70_000].Select(_ => (byte)7).ToArray()), ("USLT", utf16)))!;
        Assert.Equal(["첫 줄", "둘째 줄"], l.Lines.Select(x => x.Text));
        Assert.False(l.IsSynced);
    }

    [Fact]
    public void Mp3_Sylt_IsPreferred()
    {
        byte[] sylt = [3, .. "eng"u8, 2, 1, 0, .. "one"u8, 0, .. Big(1500), .. "\ntwo"u8, 0, .. Big(61_000)];
        var l = Read(Id3(4, 0, ("USLT", [3, .. "eng"u8, 0, .. "plain"u8]), ("SYLT", sylt)))!;
        Assert.Equal([(1.5, "one"), (61.0, "two")], l.Lines.Select(x => (x.Time!.Value.TotalSeconds, x.Text)));
    }

    [Fact]
    public void Flac_Comment_IsRead()
    {
        byte[] Text(string s) => [.. BitConverter.GetBytes(Encoding.UTF8.GetByteCount(s)), .. Encoding.UTF8.GetBytes(s)];
        byte[] block = [.. Text("vendor"), .. BitConverter.GetBytes(2), .. Text("TITLE=x"), .. Text("Lyrics=[00:02.00]가사")];
        byte[] flac = [.. "fLaC"u8, 0, 0, 0, 34, .. new byte[34], 0x84, .. Big(block.Length)[1..], .. block];
        Assert.Equal("가사", Assert.Single(Read(flac, "a.flac")!.Lines).Text);
    }

    [Fact]
    public void DamagedFiles_HaveNoLyrics_ButNeverThrow()
    {
        var good = Id3(3, 0, ("USLT", [1, .. "kor"u8, 0xFF, 0xFE, 0, 0, 0xFF, 0xFE, 0x41, 0]));
        byte[] flac = [.. "fLaC"u8, 0x84, 0, 0, 12, 255, 255, 255, 127, 9, 9, 9, 9, 1, 1, 1, 1];
        var random = new Random(5);
        for (var i = 0; i < 3000; i++)
        {
            var data = (byte[])(i % 2 == 0 ? good : flac).Clone();
            for (var n = 0; n < 4; n++)
            {
                data[random.Next(4, data.Length)] = (byte)random.Next(256);
            }

            LyricsReader.FromTags(new MemoryStream(data[..random.Next(1, data.Length + 1)]));
        }

        Assert.Null(LyricsReader.Read(@"C:\does not exist\missing.mp3"));
    }
}

public class ScreenFeatureTests
{
    private static Playlist Make(int count)
    {
        var p = new Playlist(new Random(1));
        p.Add(Enumerable.Range(1, count).Select(i => $@"C:\m\{i}.mp3"));
        return p;
    }

    private static string Order(Playlist p) => string.Concat(p.Tracks.Select(t => t.Title));

    [Fact]
    public void Shift_MovesTheSelectionTogether_AndStopsAtTheEdges()
    {
        var p = Make(5);
        var picked = new[] { p.Tracks[3], p.Tracks[1] }; // 4 and 2, picked in that order
        Assert.True(p.Shift(picked, up: true));
        Assert.Equal("21435", Order(p));
        Assert.True(p.Shift(picked, up: true));
        Assert.Equal("24135", Order(p));
        Assert.False(p.Shift(picked, up: true));
        Assert.True(p.Shift(picked, up: false));
        Assert.Equal("12435", Order(p));
    }

    [Fact]
    public void Matches_NeedsEveryWord_InAnyField()
    {
        var t = new Track(@"C:\m\03 file.mp3") { Title = "새벽 산책", Artist = "The Band", Album = "Night" };
        Assert.True(t.Matches("band 산책"));
        Assert.True(t.Matches("NIGHT 03"));
        Assert.False(t.Matches("band 저녁"));
    }

    [Fact]
    public void SleepTimer_PausesOnce_AndTheChoicesExcludeEachOther()
    {
        var now = new DateTime(2026, 1, 1);
        var engine = new FakeEngine();
        var player = new PlayerController(engine, Make(3));
        var sleep = new SleepTimer(player, () => now);
        player.TogglePlayPause();

        sleep.Set(15);
        Assert.Equal(15, sleep.Remaining!.Value.TotalMinutes);
        sleep.Set(30);
        Assert.Equal(30, sleep.Minutes);
        now = now.AddMinutes(29);
        Assert.False(sleep.Check());
        now = now.AddMinutes(1);
        Assert.True(sleep.Check());
        Assert.False(player.IsPlaying);
        Assert.False(sleep.Check());
        Assert.Null(sleep.Remaining);
        Assert.Null(sleep.Minutes);

        sleep.Set(60);
        sleep.SetEndOfTrack();
        Assert.True(sleep.AtEndOfTrack);
        Assert.Null(sleep.Remaining);
        sleep.Set(15);
        Assert.False(sleep.AtEndOfTrack);
        sleep.Off();
        Assert.Null(sleep.Remaining);
        Assert.False(sleep.AtEndOfTrack);
    }

    [Fact]
    public void StopAfterCurrent_SelectsTheNextTrackWithoutStartingIt()
    {
        var engine = new FakeEngine();
        var player = new PlayerController(engine, Make(3)) { StopAfterCurrent = true };
        player.TogglePlayPause();
        engine.CompleteOpen();
        engine.End();

        Assert.Single(engine.Opens);
        Assert.False(player.IsPlaying);
        Assert.Equal(1, player.Playlist.CurrentIndex);
        Assert.False(player.StopAfterCurrent);
        player.TogglePlayPause();
        Assert.Equal(@"C:\m\2.mp3", engine.CurrentPath);
    }
}
