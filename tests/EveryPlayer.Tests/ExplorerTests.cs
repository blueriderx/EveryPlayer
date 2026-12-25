using Microsoft.Win32;
using EveryPlayer.Core;
using EveryPlayer.Explorer;

namespace EveryPlayer.Tests;

public class PlayerCommandTests
{
    [Fact]
    public void Parse_SeparatesSwitchesFilesAndMode()
    {
        var c = PlayerCommand.Parse(["--SHOW", @"C:\a b.mp3", "--Play-Next", "", @"C:\-- c.mp3"]);

        Assert.Equal(["--show"], c.Switches);
        Assert.Equal([@"C:\a b.mp3", @"C:\-- c.mp3"], c.Paths);
        Assert.Equal(AddMode.Next, c.Mode);
        Assert.Equal(AddMode.Append, PlayerCommand.Parse(["--add", "x.mp3"]).Mode);
        Assert.Equal(AddMode.Play, PlayerCommand.Parse(["x.mp3"]).Mode);
    }
}

public class QueueNextTests
{
    private static string P(int i) => $@"C:\music\{i:00}.mp3";

    private static Playlist Make(int count, int current)
    {
        var p = new Playlist(new Random(3));
        p.Add(Enumerable.Range(1, count).Select(P));
        p.Select(p.Tracks[current - 1]);
        return p;
    }

    private static int[] Order(Playlist p) =>
        p.Tracks.Select(t => int.Parse(Path.GetFileNameWithoutExtension(t.Path))).ToArray();

    [Fact]
    public void QueueNext_InsertsNewAndMovesExisting_BehindTheCurrentTrack()
    {
        var p = Make(5, current: 3);
        p.QueueNext([P(1), P(9), P(5), P(3), P(9)]);

        Assert.Equal([2, 3, 1, 9, 5, 4], Order(p));
        Assert.Equal(P(3), p.Current!.Path);
    }

    [Fact]
    public void QueueNext_LaterRequestPlaysFirst()
    {
        var p = Make(3, current: 1);
        p.QueueNext([P(7)]);
        p.QueueNext([P(8)]);
        Assert.Equal([1, 8, 7, 2, 3], Order(p));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(10)]
    public void QueueNext_WithShuffle_PlaysThemNext_AndEveryTrackOnce(int current)
    {
        var p = Make(10, current);
        p.Shuffle = true;
        p.MoveNext(false);
        p.MoveNext(false);
        var played = 3;
        var queued = p.QueueNext([P(20), P(21), P(22)]);

        foreach (var expected in queued)
        {
            Assert.True(p.MoveNext(false));
            Assert.Same(expected, p.Current);
            played++;
        }

        while (p.MoveNext(false))
        {
            played++;
        }

        Assert.Equal(13, played);
    }

    [Fact]
    public void PlayNext_LeavesTheCurrentTrackAlone_ButStartsAnEmptyPlayer()
    {
        var engine = new FakeEngine();
        var player = new PlayerController(engine, new Playlist());

        player.PlayNext([P(1), P(2)]);
        Assert.Equal(P(1), Assert.Single(engine.Opens).Path);
        engine.CompleteOpen();

        player.PlayNext([P(5)]);
        Assert.Single(engine.Opens);
        engine.End();
        Assert.Equal(P(5), engine.CurrentPath);
    }
}

/// <summary>Runs against a private key, never against the real file types of the PC running the tests.</summary>
[Collection("language")] // the registered names follow it, and the render tests switch it
public sealed class ShellRegistrationTests : IDisposable
{
    private const string Exe = @"C:\Program Files\Tést\EveryPlayer.exe";
    private const string RootPath = @"Software\EveryPlayer.Tests";
    private readonly string _name = RootPath + @"\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;
    private readonly TempFolder _temp = new();

    public ShellRegistrationTests() => _root = Registry.CurrentUser.CreateSubKey(_name);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_name, false);
        _temp.Dispose();
    }

    private ShellRegistration Make(string exe = Exe) => new(_root, exe, Path.Combine(_temp.Path, "icons"));

    private string? Read(string key, string name = "")
    {
        using var k = _root.OpenSubKey(key);
        return k?.GetValue(name) as string;
    }

    private static List<string> Dump(RegistryKey key, string path = "")
    {
        var lines = key.GetValueNames().Select(n => $"{path}|{n}={key.GetValue(n)}").ToList();
        foreach (var name in key.GetSubKeyNames())
        {
            using var sub = key.OpenSubKey(name)!;
            lines.Add(path + @"\" + name);
            lines.AddRange(Dump(sub, path + @"\" + name));
        }

        return lines;
    }

    [Fact]
    public void Register_CoversEveryFormatAndFolders()
    {
        Make().Register();

        foreach (var e in MediaFiles.Extensions)
        {
            Assert.Equal($"\"{Exe}\" \"%1\"", Read($@"Software\Classes\EveryPlayer{e}\shell\open\command"));
            Assert.Equal("", Read($@"Software\Classes\{e}\OpenWithProgids", "EveryPlayer" + e));
            Assert.Equal("EveryPlayer" + e, Read(@"Software\EveryPlayer\Capabilities\FileAssociations", e));
            Assert.True(new FileInfo(Read($@"Software\Classes\EveryPlayer{e}\DefaultIcon")!).Length > 1000);
            AssertVerbs($@"Software\Classes\SystemFileAssociations\{e}\shell");
        }

        AssertVerbs(@"Software\Classes\Directory\shell");
        Assert.Equal(@"Software\EveryPlayer\Capabilities", Read(@"Software\RegisteredApplications", "EveryPlayer"));

        void AssertVerbs(string host)
        {
            Assert.Equal($"\"{Exe}\" --play-next \"%1\"", Read(host + @"\EveryPlayer.2Next\command"));
            Assert.Equal($"\"{Exe}\" --add \"%1\"", Read(host + @"\EveryPlayer.3Add\command"));
            foreach (var id in new[] { "1Play", "2Next", "3Add" })
            {
                var clsid = Read($@"{host}\EveryPlayer.{id}\command", "DelegateExecute");
                Assert.Equal($"\"{Exe}\"", Read($@"Software\Classes\CLSID\{clsid}\LocalServer32"));
            }
        }
    }

    [Fact]
    public void Unregister_RestoresExactlyWhatWasThere()
    {
        void Put(string key, string name, string value)
        {
            using var k = _root.CreateSubKey(key);
            k.SetValue(name, value);
        }

        Put(@"Software\Classes\.mp3", "", "Other.mp3");
        Put(@"Software\Classes\.mp3\OpenWithProgids", "Other.mp3", "");
        Put(@"Software\Classes\Directory\shell\other", "", "Other");
        Put(@"Software\Classes\SystemFileAssociations\.flac\shell\other\command", "", "x");
        Put(@"Software\RegisteredApplications", "Other", "y");
        Put(@"Software\EveryPlayer", "ExePath", "z");
        Put(@"Software\Classes\CLSID\{0}", "", "w");
        _root.CreateSubKey(@"Software\Classes\SystemFileAssociations\.aac\shell").Dispose(); // empty, but not ours
        var before = Dump(_root);

        var registration = Make();
        registration.Register();
        registration.Register(); // an update registers again
        Assert.Equal("Other.mp3", Read(@"Software\Classes\.mp3"));
        registration.Unregister();

        Assert.Equal(before, Dump(_root));
        Assert.False(Directory.Exists(_temp.Path));
        registration.Unregister(); // twice does no harm
    }

    [Fact]
    public void IsCurrent_NoticesAMovedProgramAndMissingPieces()
    {
        var registration = Make();
        Assert.False(registration.IsCurrent());
        registration.Register();
        Assert.True(registration.IsCurrent());
        Assert.True(registration.IsOurs());

        var moved = Make(@"D:\elsewhere\EveryPlayer.exe");
        Assert.False(moved.IsCurrent());
        Assert.False(moved.IsOurs());

        _root.DeleteSubKeyTree(@"Software\Classes\EveryPlayer.ogg");
        Assert.False(registration.IsCurrent());
    }
}
