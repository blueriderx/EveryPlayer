using System.Diagnostics;
using System.Security.Cryptography;
using EveryPlayer.Core;

namespace EveryPlayer.Tests;

/// <summary>Writes tags into files made on the spot by the ffmpeg program; without it on the PC only the text part is tested.</summary>
public sealed class TagEditorTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("¾Æ¸®¶û", "아리랑")]
    [InlineData("Motörhead", "Motörhead")]
    [InlineData("Café", "Café")]
    [InlineData("Beyoncé & Jay", "Beyoncé & Jay")]
    [InlineData("아리랑", "아리랑")]
    [InlineData("plain", "plain")]
    [InlineData(null, null)]
    public void KoreanInTheOldCodePage_IsRecognised(string? stored, string? expected) => Assert.Equal(expected, TagEditor.Text(stored));

    private string? Make(string name, string arguments)
    {
        var path = Path.Combine(_temp.Path, name);
        try
        {
            using var process = Process.Start(new ProcessStartInfo("ffmpeg", $"-v error -f lavfi -i \"sine=440:duration=3\" {arguments} \"{path}\"") { UseShellExecute = false, CreateNoWindow = true })!;
            process.WaitForExit();
            return process.ExitCode == 0 ? path : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static string SoundOf(string path)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Assert.True(AudioReader.Read(path, TimeSpan.Zero, s =>
        {
            hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(s));
            return true;
        }, rate: 44100));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static readonly byte[] Picture = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Theory]
    [InlineData("a.mp3", "-id3v2_version 3 -write_id3v1 1")]
    [InlineData("b.flac", "")]
    [InlineData("c.m4a", "-c:a aac")]
    [InlineData("d.ogg", "-c:a libvorbis")]
    [InlineData("e.opus", "-c:a libopus")]
    [InlineData("f.wma", "-c:a wmav2")]
    [InlineData("g.wav", "")]
    [InlineData("h.aiff", "-write_id3v2 1")]
    [InlineData("i.aiff", "-map_metadata -1 -metadata author=Somebody")]
    public async Task Write_ChangesTheTags_ButNotTheSound(string name, string arguments)
    {
        if (Make(name, arguments + " -metadata title=Old -metadata artist=Somebody -metadata album=Before") is not { } path)
        {
            return;
        }

        Assert.True(string.IsNullOrEmpty(TagEditor.Read(path).AlbumArtist));
        var sound = SoundOf(path);
        var before = TagEditor.Read(path);
        TagEditor.Write(path, new TagValues { Title = "새벽 산책", Genre = "록", Year = 2024, Number = 7, Cover = Picture });
        var after = TagEditor.Read(path);
        Assert.Equal(("새벽 산책", before.Artist, before.Album, "록", 2024u, 7u), (after.Title, after.Artist, after.Album, after.Genre, after.Year!.Value, after.Number!.Value));
        Assert.Equal("Somebody", after.Artist);
        Assert.Equal(Picture, after.Cover);
        Assert.Equal(sound, SoundOf(path));

        TagEditor.Write(path, new TagValues { Artist = "A, B", Album = "", Cover = [] });
        after = TagEditor.Read(path);
        Assert.Equal(("새벽 산책", "A, B", true, 0), (after.Title, after.Artist, string.IsNullOrEmpty(after.Album), after.Cover!.Length));
        Assert.True(string.IsNullOrEmpty(after.AlbumArtist), name + after.AlbumArtist);
        Assert.Equal(sound, SoundOf(path));
        Assert.Equal([path], Directory.GetFiles(_temp.Path)); // nothing is left lying about

        // Windows, and so the list, reads the same.
        var read = await new MetadataReader(new WebClient()).ReadAsync(path);
        Assert.True(read!.Title == "새벽 산책", $"{name}: {read}");
        Assert.Equal("A, B", read.Artist);
    }

    /// <summary>What Explorer and other programs see, without the help of the app.</summary>
    [Theory]
    [InlineData("새벽 산책")]
    [InlineData("록")]
    [InlineData("가")]
    [InlineData("사랑의 인사 (Inst.)")]
    public async Task WindowsReadsWav(string text)
    {
        if (Make("w.wav", "-metadata title=Old") is not { } path)
        {
            return;
        }

        TagEditor.Write(path, new TagValues { Title = text, Artist = text, Album = text, Genre = text, Year = 2024 });
        var read = await new WindowsMetadataReader().ReadAsync(path);
        Assert.Equal((text, text, text), (read!.Title, read.Artist, read.Album));
        Assert.Equal(text, TagEditor.Read(path).Genre);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void ANameWithASlash_StaysOneName(int version)
    {
        if (Make("x.mp3", $"-id3v2_version {version} -metadata artist=AC/DC -metadata title=T") is not { } path)
        {
            return;
        }

        Assert.Equal("AC/DC", TagEditor.Read(path).Artist);
        TagEditor.Write(path, new TagValues { Title = "x" });
        Assert.Equal("AC/DC", TagEditor.Read(path).Artist);
        TagEditor.Write(path, new TagValues { Artist = "Hall/Oates" });
        Assert.Equal("Hall/Oates", TagEditor.Read(path).Artist);
    }

    /// <summary>A tag of version 2.2 with a volume field that later versions do not know, as found in a real file.</summary>
    [Fact]
    public void AnOldTag_IsBroughtUpToDate_WithoutLosingAnything()
    {
        if (Make("old.mp3", "-id3v2_version 0 -write_id3v1 0 -map_metadata -1") is not { } path)
        {
            return;
        }

        static byte[] Frame(string id, params byte[] data) => [.. System.Text.Encoding.ASCII.GetBytes(id), 0, 0, (byte)data.Length, .. data];
        static byte[] Words(string text) => [0, .. System.Text.Encoding.ASCII.GetBytes(text), 0];
        byte[] frames = [.. Frame("TP1", Words("Band")), .. Frame("RVA", 0, 16, 1, 1, 1, 1, 0, 0, 0, 0), .. Frame("TCO", Words("(17)")), .. Frame("TT2", Words("One")), .. Frame("TAL", Words("First"))];
        File.WriteAllBytes(path, [.. "ID3"u8, 2, 0, 0, 0, 0, 0, (byte)frames.Length, .. frames, .. File.ReadAllBytes(path)]);
        TagEditor.Write(path, new TagValues { Year = 1988 });
        var read = TagEditor.Read(path);
        Assert.Equal(("One", "Band", "First", "Rock", 1988u), (read.Title, read.Artist, read.Album, read.Genre, read.Year!.Value));
    }

    [Fact]
    public void Write_ThatFails_LeavesTheFileAlone()
    {
        var path = Path.Combine(_temp.Path, "broken.mp3");
        File.WriteAllText(path, "this is no music");
        var bytes = File.ReadAllBytes(path);
        Assert.ThrowsAny<Exception>(() => TagEditor.Write(Path.Combine(_temp.Path, "missing.mp3"), new TagValues { Title = "x" }));
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.Throws<UnauthorizedAccessException>(() => TagEditor.Write(path, new TagValues { Title = "x" }));
        File.SetAttributes(path, FileAttributes.Normal);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        if (Make("used.mp3", "") is not { } used)
        {
            return;
        }

        bytes = File.ReadAllBytes(used);
        using (File.Open(used, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<IOException>(() => TagEditor.Write(used, new TagValues { Title = "x" }));
        }

        Assert.Equal(bytes, File.ReadAllBytes(used));
        Assert.Equal(2, Directory.GetFiles(_temp.Path).Length);
    }

    /// <summary>The file that is being played, muted: set EVERYPLAYER_LIVE.</summary>
    [Fact]
    public async Task Live_TheFileThatIsPlayed_CanBeChanged()
    {
        if (Environment.GetEnvironmentVariable("EVERYPLAYER_LIVE") is not { Length: > 0 } || Make("play.mp3", "") is not { } path)
        {
            return;
        }

        using var engine = new FadingEngine { IsMuted = true };
        using var player = new PlayerController(engine, new Playlist());
        player.AddPaths([path], play: true);
        await Task.Delay(1500);
        var position = player.Position;
        Assert.True(position > TimeSpan.FromSeconds(0.5), position.ToString());
        await player.WithFilesFreeAsync([path], () => Task.Run(() => TagEditor.Write(path, new TagValues { Title = "바뀐 제목" })));
        await Task.Delay(500);
        Assert.Equal("바뀐 제목", TagEditor.Read(path).Title);
        Assert.True(player.IsPlaying && player.Position > position, $"{player.IsPlaying} {player.Position}, before {position}");
    }
}
