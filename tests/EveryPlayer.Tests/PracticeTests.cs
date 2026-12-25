using System.Diagnostics;
using EveryPlayer.Core;

namespace EveryPlayer.Tests;

/// <summary>Speed, A-B repeat, equal loudness and crossfades. The "Live" ones play very soft tones: set EVERYPLAYER_LIVE.</summary>
[Collection("What the process plays")] // one at a time: they measure all the sound the process makes
public sealed class PracticeTests : IDisposable
{
    private static readonly bool Live = Environment.GetEnvironmentVariable("EVERYPLAYER_LIVE") is { Length: > 0 };
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Tone(string name, double hertz, double seconds, double amplitude = 0.5, double silenceAfter = 0)
    {
        const int rate = 48000;
        var path = Path.Combine(_temp.Path, name);
        using var w = new BinaryWriter(File.Create(path));
        var frames = (int)((seconds + silenceAfter) * rate);
        w.Write("RIFF"u8);
        w.Write(36 + frames * 4);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)2);
        w.Write(rate);
        w.Write(rate * 4);
        w.Write((short)4);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(frames * 4);
        for (var i = 0; i < frames; i++)
        {
            var s = i < seconds * rate ? (short)(32767 * amplitude * Math.Sin(2 * Math.PI * hertz * i / rate)) : (short)0;
            w.Write(s);
            w.Write(s);
        }

        return path;
    }

    // ---- without sound --------------------------------------------------------------------------------

    /// <summary>The reference of EBU Tech 3341: a stereo sine of 1 kHz at -23 dBFS measures -23 LUFS, and pauses do not count.</summary>
    [Theory]
    [InlineData(-23, 0)]
    [InlineData(-33, 0)]
    [InlineData(-9, 0)]
    [InlineData(-23, 8)]
    public void Loudness_MeetsTheReference(double level, double silence)
    {
        var file = Tone("ref.wav", 1000, 10, Math.Pow(10, level / 20), silence);
        Assert.InRange(Loudness.Measure(file)!.Value, level - 0.15, level + 0.15);
        Assert.InRange(Loudness.Measure(file, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5))!.Value, level - 0.15, level + 0.15);
    }

    [Fact]
    public void Loudness_OfNothing_ChangesNothing()
    {
        Assert.Null(Loudness.Measure(Tone("silent.wav", 1000, 3, 0)));
        Assert.Null(Loudness.Measure(Path.Combine(_temp.Path, "missing.wav")));
        Assert.Equal(1, Loudness.Gain(null));
        Assert.Equal(1, Loudness.Gain(double.NaN));
        Assert.Equal(Math.Pow(10, -8 / 20.0), Loudness.Gain(-8), 3);
        Assert.Equal(Loudness.Gain(-28), Loudness.Gain(-50)); // whispers are not blown up without limit
    }

    private static (PlayerController Player, FakeEngine Engine) Playing(double seconds = 100)
    {
        var engine = new FakeEngine();
        var player = new PlayerController(engine, new Playlist(new Random(1)), new FakeMetadata());
        player.AddPaths([@"C:\m\a.mp3", @"C:\m\b.mp3"], play: true);
        engine.CompleteOpen(TimeSpan.FromSeconds(seconds));
        return (player, engine);
    }

    [Fact]
    public void Loop_RunsFromAToB_UntilItIsEnded()
    {
        var (player, engine) = Playing();
        engine.Position = TimeSpan.FromSeconds(10);
        player.NextLoopStep();
        Assert.Equal((10.0, false), (player.LoopStart!.Value.TotalSeconds, player.IsLooping));

        engine.Position = TimeSpan.FromSeconds(10.1);
        player.NextLoopStep(); // too short to be meant
        Assert.False(player.IsLooping);

        engine.Position = TimeSpan.FromSeconds(20);
        player.NextLoopStep();
        Assert.True(player.IsLooping);
        Assert.Equal(10, engine.Position.TotalSeconds);
        Assert.Null(player.Following); // nothing may blend in

        engine.Position = TimeSpan.FromSeconds(19.9);
        player.CheckLoop();
        Assert.Equal(19.9, engine.Position.TotalSeconds, 3);
        engine.Position = TimeSpan.FromSeconds(20.01);
        player.CheckLoop();
        Assert.Equal(10, engine.Position.TotalSeconds);

        player.NextLoopStep();
        Assert.Null(player.LoopStart);
        Assert.NotNull(player.Following);
    }

    [Fact]
    public void Loop_ToTheVeryEnd_StartsAgainAtA_AndIsForgottenWithTheTrack()
    {
        var (player, engine) = Playing();
        engine.Position = TimeSpan.FromSeconds(90);
        player.SetLoopStart();
        engine.Position = TimeSpan.FromSeconds(100);
        player.SetLoopEnd();
        engine.End();
        Assert.Equal((@"C:\m\a.mp3", 90.0), (engine.Opens[^1].Path, engine.Opens[^1].StartAt.TotalSeconds));
        Assert.True(player.IsLooping);

        engine.CompleteOpen();
        player.Next();
        Assert.False(player.IsLooping);
        Assert.Null(player.LoopStart);

        engine.CompleteOpen();
        engine.Position = TimeSpan.FromSeconds(8);
        player.SetLoopEnd(); // only B: from the beginning
        Assert.Equal((0.0, 8.0), (player.LoopStart!.Value.TotalSeconds, player.LoopEnd!.Value.TotalSeconds));
        engine.Position = TimeSpan.FromSeconds(30);
        player.SetLoopStart(); // A behind B: a new part begins
        Assert.Equal((30.0, null), (player.LoopStart!.Value.TotalSeconds, player.LoopEnd));
    }

    [Fact]
    public void Speed_StaysWithinItsLimits()
    {
        var (player, engine) = Playing();
        player.Speed = 0.754;
        Assert.Equal(0.75, engine.Speed);
        player.Speed = 9;
        Assert.Equal(PlayerController.MaxSpeed, engine.Speed);
        player.Speed = 0;
        Assert.Equal(PlayerController.MinSpeed, engine.Speed);
        player.Speed = double.NaN;
        Assert.Equal(1, engine.Speed);
    }

    [Fact]
    public void PeekNext_TellsWhatReallyFollows()
    {
        foreach (var shuffle in new[] { false, true })
        {
            foreach (var repeat in Enum.GetValues<RepeatMode>())
            {
                var list = new Playlist(new Random(5));
                Assert.Null(list.PeekNext());
                list.Add(Enumerable.Range(0, 5).Select(i => $@"C:\m\{i}.mp3"));
                list.Select(list.Tracks[2]);
                (list.Shuffle, list.Repeat) = (shuffle, repeat);
                for (var i = 0; i < 12; i++)
                {
                    var expected = list.PeekNext();
                    var moved = list.MoveNext(userInitiated: false);
                    if (expected is not null)
                    {
                        Assert.True(moved);
                        Assert.Same(expected, list.Current);
                    }
                    else
                    {
                        Assert.True(!moved || shuffle);
                    }
                }
            }
        }
    }

    // ---- measured on what comes out -------------------------------------------------------------------

    /// <summary>Level and pitch of what the app plays.</summary>
    private sealed class Ear : IDisposable
    {
        private readonly SoundCapture _capture;
        private readonly object _gate = new();
        private readonly List<short> _heard = [];

        public Ear() => _capture = new SoundCapture(s =>
        {
            lock (_gate)
            {
                for (var i = 0; i < s.Length; i += 2)
                {
                    _heard.Add(s[i]);
                }
            }
        });

        public short[] Take()
        {
            lock (_gate)
            {
                var all = _heard.ToArray();
                _heard.Clear();
                return all;
            }
        }

        public static double Level(ReadOnlySpan<short> s)
        {
            var sum = 0.0;
            foreach (var x in s)
            {
                sum += (double)x * x;
            }

            return Math.Sqrt(sum / Math.Max(1, s.Length));
        }

        /// <summary>How much of a frequency is in the sound (Goertzel).</summary>
        public static double Part(ReadOnlySpan<short> s, double hertz)
        {
            double re = 0, im = 0;
            for (var i = 0; i < s.Length; i++)
            {
                var (sin, cos) = Math.SinCos(2 * Math.PI * hertz * i / SoundCapture.Rate);
                re += s[i] * cos;
                im += s[i] * sin;
            }

            return Math.Sqrt(2 * (re * re + im * im)) / Math.Max(1, s.Length);
        }

        public static double Pitch(short[] s) => Enumerable.Range(200, 1000).Select(h => (double)h).MaxBy(h => Part(s, h));

        public void Dispose() => _capture.Dispose();
    }

    private static void Report(string name, IEnumerable<string> lines) =>
        File.WriteAllLines(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "EveryPlayerTests")).FullName, name + ".txt"), lines);

    [Fact]
    public async Task Live_Speed_KeepsThePitch()
    {
        if (!Live)
        {
            return;
        }

        var log = new List<string>();
        foreach (var equalizer in new[] { false, true }) // decoded by Windows, and by FFmpeg
        {
            using var engine = new FadingEngine { Volume = 0.03, Speed = 0.75 };
            engine.SetEqualizer(equalizer ? new double[10] : null);
            using var ear = new Ear();
            engine.Open(Tone($"speed{equalizer}.wav", 500, 60), true, TimeSpan.Zero);
            await Task.Delay(1500);
            foreach (var speed in new[] { 0.75, 0.5, 1.25, 2, 1 })
            {
                engine.Speed = speed;
                await Task.Delay(500);
                ear.Take();
                var (from, clock) = (engine.Position, Stopwatch.StartNew());
                await Task.Delay(700);
                var real = (engine.Position - from) / clock.Elapsed;
                var sound = ear.Take();
                var pitch = Ear.Pitch(sound);
                log.Add($"equalizer {equalizer}, speed {speed}: runs at {real:0.00}, pitch {pitch} Hz of 500, level {Ear.Level(sound):0}");
                Assert.True(Math.Abs(real - speed) < 0.12 && Math.Abs(pitch - 500) <= 6 && Ear.Level(sound) > 20, string.Join("; ", log));
            }
        }

        Report("speed", log);
    }

    [Fact]
    public async Task Live_Levelling_MakesLoudAndSoftAlike()
    {
        if (!Live)
        {
            return;
        }

        var log = new List<string>();
        using var engine = new FadingEngine { Volume = 0.05 };
        using var ear = new Ear();
        var loud = Tone("loud.wav", 1000, 30, 0.7); // -3 LUFS
        var soft = Tone("soft.wav", 1000, 30, 0.07); // -23 LUFS
        var levels = new List<double>();
        foreach (var on in new[] { false, true })
        {
            engine.Levelling = on;
            foreach (var file in new[] { loud, soft })
            {
                engine.Open(file, true, TimeSpan.Zero);
                await Task.Delay(1500);
                ear.Take();
                await Task.Delay(400);
                levels.Add(Ear.Level(ear.Take()));
                log.Add($"levelling {on}, {Path.GetFileName(file)}: {levels[^1]:0}");
            }
        }

        engine.Levelling = false; // the running track changes gently
        await Task.Delay(300);
        ear.Take();
        await Task.Delay(400);
        log.Add($"off again: {Ear.Level(ear.Take()):0}");
        Report("levelling", log);
        Assert.InRange(levels[0] / levels[1], 9, 11);
        Assert.InRange(levels[2] / levels[3], 0.9, 1.1);
    }

    [Fact]
    public async Task Live_Loop_ReturnsInTime()
    {
        if (!Live)
        {
            return;
        }

        var file = Tone("loop.wav", 440, 30);
        using var engine = new FadingEngine { Volume = 0.02 };
        using var player = new PlayerController(engine, new Playlist());
        player.AddPaths([file], play: true);
        await Task.Delay(1500);
        player.Seek(TimeSpan.FromSeconds(5));
        await Task.Delay(400);
        player.SetLoopStart();
        player.Seek(TimeSpan.FromSeconds(6));
        await Task.Delay(400);
        player.SetLoopEnd();
        var (a, b) = (player.LoopStart!.Value.TotalSeconds, player.LoopEnd!.Value.TotalSeconds);
        var highest = 0.0;
        var jumps = 0;
        var last = 0.0;
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 5;)
        {
            await Task.Delay(15);
            player.CheckLoop();
            var at = player.Position.TotalSeconds;
            jumps += at < last - 0.5 ? 1 : 0;
            (last, highest) = (at, Math.Max(highest, at));
        }

        Report("loop", [$"A {a:0.00}, B {b:0.00}: {jumps} jumps in 5 s, never beyond {highest:0.000}"]);
        Assert.True(jumps >= 3 && highest < b + 0.12, $"{a} {b} {jumps} {highest}");
    }

    [Fact]
    public async Task Live_Crossfade_BlendsTwoTracks_ButPlaysTheLastToItsEnd()
    {
        if (!Live)
        {
            return;
        }

        using var engine = new FadingEngine { Volume = 0.03, Crossfade = TimeSpan.FromSeconds(2) };
        using var player = new PlayerController(engine, new Playlist());
        using var ear = new Ear();
        player.StateChanged += (_, _) => engine.CanFade = player.Following is not null;
        var clock = Stopwatch.StartNew();
        player.AddPaths([Tone("one.wav", 500, 7), Tone("two.wav", 800, 7)], play: true);
        var log = new List<string>();
        var parts = new List<(double Time, double One, double Two)>();
        double? secondStarted = null;
        while (clock.Elapsed.TotalSeconds < 15.5 && !(player.Current == player.Playlist.Tracks[0] && secondStarted is not null))
        {
            await Task.Delay(100);
            var sound = ear.Take();
            var time = clock.Elapsed.TotalSeconds;
            if (player.Current == player.Playlist.Tracks[1])
            {
                secondStarted ??= time;
            }

            if (sound.Length > 1000)
            {
                parts.Add((time, Ear.Part(sound, 500), Ear.Part(sound, 800)));
                log.Add($"{time:0.0} s: one {parts[^1].One:0}, two {parts[^1].Two:0}, track {player.Playlist.CurrentIndex + 1}, at {player.Position.TotalSeconds:0.0}{(engine.IsFading ? " fading" : "")}");
            }
        }

        var full = parts.Max(p => p.One);
        var both = parts.Where(p => p.One > full * 0.2 && p.Two > full * 0.2).ToList();
        var power = both.Select(p => Math.Sqrt(p.One * p.One + p.Two * p.Two) / full).ToList();
        var twoFor = parts.Count(p => p.Two > full * 0.5) * 0.1;
        log.Add($"both for {both.Count * 0.1:0.0} s, together {power.DefaultIfEmpty().Min():0.00} to {power.DefaultIfEmpty().Max():0.00} of one; ended after {clock.Elapsed.TotalSeconds:0.0} s; playing {player.IsPlaying}");
        Report("crossfade", log);
        Assert.InRange(both.Count, 10, 20);
        Assert.All(power, p => Assert.InRange(p, 0.8, 1.2));
        Assert.False(player.IsPlaying);
        Assert.InRange(clock.Elapsed.TotalSeconds, 11.5, 13.8); // 7 + 7 - 2, and the time for opening
    }

    /// <summary>What the user's own music measures, and how long that takes: set EVERYPLAYER_MUSIC. Nothing is played.</summary>
    [Fact]
    public void Loudness_OfRealMusic()
    {
        if (Environment.GetEnvironmentVariable("EVERYPLAYER_MUSIC") is not { Length: > 0 } music)
        {
            return;
        }

        Report("loudness", MediaFiles.Expand([music]).Take(12).Select(entry =>
        {
            var clock = Stopwatch.StartNew();
            var lufs = Loudness.Measure(entry.Path);
            return $"{lufs:0.0} LUFS, gain {20 * Math.Log10(Loudness.Gain(lufs)):0.0} dB, {clock.ElapsedMilliseconds} ms {Path.GetExtension(entry.Path)}";
        }));
    }
}
