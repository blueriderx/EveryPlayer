using System.Diagnostics;
using EveryPlayer.Core;

namespace EveryPlayer.Tests;

[Collection("What the process plays")] // one at a time: they measure all the sound the process makes
public sealed class SoundTests : IDisposable
{
    private int _channels = 1;
    private readonly string _dir = Directory.CreateTempSubdirectory("everyplayer 소리 ").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Silence_IsFound_BeforeAndAfterTheSound()
    {
        var file = Wave("it's [1], 50% #a;b.wav", (0, 2), (440, 3), (0, 4));

        Assert.InRange(Silence.Before(file, TimeSpan.Zero).TotalSeconds, 1.85, 2.0);
        Assert.InRange(Silence.Before(file, TimeSpan.FromSeconds(1)).TotalSeconds, 0.85, 1.0);
        Assert.InRange(Silence.After(file, TimeSpan.FromSeconds(9)).TotalSeconds, 3.6, 3.8);
    }

    [Fact]
    public void Silence_LeavesAlone_WhatHasNone_OrNothingElse()
    {
        var full = Wave("full.wav", (440, 3), (0, 0.4));
        Assert.Equal(TimeSpan.Zero, Silence.Before(full, TimeSpan.Zero));
        Assert.Equal(TimeSpan.Zero, Silence.After(full, TimeSpan.FromSeconds(3.4)));

        var empty = Wave("empty.wav", (0, 3));
        Assert.Equal(TimeSpan.Zero, Silence.Before(empty, TimeSpan.Zero));
        Assert.Equal(TimeSpan.Zero, Silence.After(empty, TimeSpan.FromSeconds(3)));

        Assert.Equal(TimeSpan.Zero, Silence.Before(Path.Combine(_dir, "missing.mp3"), TimeSpan.Zero));
        Assert.Equal(TimeSpan.Zero, Silence.After(Path.Combine(_dir, "missing.mp3"), TimeSpan.FromSeconds(3)));
    }

    [Theory]
    [InlineData(62, 1)]
    [InlineData(1000, 5)]
    [InlineData(16000, 9)]
    public void Equalizer_ChangesItsBand_AndLeavesTheOthers(int frequency, int band)
    {
        var gains = new double[10];
        gains[band] = -12;
        var inside = Wave("in.wav", (frequency, 1));
        var outside = Wave("out.wav", (band == 5 ? 62 : 1000, 1));

        Assert.InRange(Level(inside, gains) - Level(inside, null), -12.6, -11.4);
        Assert.InRange(Level(outside, gains) - Level(outside, null), -0.5, 0.5);
    }

    [Fact]
    public void Equalizer_EveryPreset_IsUnderstood_AndNeverClips()
    {
        var file = Wave("loud.wav", 0.99, (62, 1));
        Assert.All(Equalizer.Presets, p =>
        {
            Assert.Equal(p.Gains, Equalizer.Clean(p.Gains));
            Assert.InRange(Peak(file, p.Gains), 0.2, 0.96);
        });
        Assert.InRange(Peak(file, [.. Enumerable.Repeat(12.0, 10)]), 0.5, 0.96);
        Assert.Equal([12, -12, 0, 0, 0, 0, 0, 0, 0, 0], Equalizer.Clean([99, -99, double.NaN]));
    }

    private static double Level(string file, double[]? gains)
    {
        double sum = 0;
        var count = 0;
        Assert.True(AudioReader.Read(file, TimeSpan.FromSeconds(0.3), s =>
        {
            foreach (var x in s)
            {
                sum += x * x;
                count++;
            }

            return true;
        }, gains is null ? "" : Equalizer.Filters(gains), 44100));
        return 10 * Math.Log10(sum / count);
    }

    private static double Peak(string file, double[] gains)
    {
        var peak = 0f;
        Assert.True(AudioReader.Read(file, TimeSpan.Zero, s =>
        {
            foreach (var x in s)
            {
                peak = Math.Max(peak, Math.Abs(x));
            }

            return true;
        }, Equalizer.Filters(gains), 44100));
        return peak;
    }

    private string Wave(string name, params (double Frequency, double Seconds)[] parts) => Wave(name, 0.4, parts);

    private string Wave(string name, double loudness, params (double Frequency, double Seconds)[] parts)
    {
        const int rate = 44100;
        var samples = parts.SelectMany(p => Enumerable.Range(0, (int)(p.Seconds * rate))
            .SelectMany(i => Enumerable.Repeat(i, _channels)).Select(i => (short)(p.Frequency == 0 ? 0 : 32767 * loudness * Math.Sin(2 * Math.PI * p.Frequency * i / rate)))).ToArray();
        var path = Path.Combine(_dir, name);
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)_channels); w.Write(rate); w.Write(rate * 2 * _channels); w.Write((short)(2 * _channels)); w.Write((short)16);
        w.Write("data"u8); w.Write(samples.Length * 2);
        foreach (var s in samples)
        {
            w.Write(s);
        }

        return path;
    }

    [Fact]
    public void Spectrum_ShowsATone_AtItsPlace_HoweverSoft_AndNothingInSilence()
    {
        foreach (var loudness in new[] { 0.5, 0.005 })
        {
            var spectrum = new Spectrum();
            var bands = new double[Spectrum.Bands];
            var wave = new double[Spectrum.WavePoints];
            spectrum.Read(bands, wave);
            Assert.All(bands, b => Assert.Equal(0, b));

            var samples = Enumerable.Range(0, 8192).SelectMany(i =>
                Enumerable.Repeat((short)(32767 * loudness * Math.Sin(2 * Math.PI * 1000 * i / SoundCapture.Rate)), 2)).ToArray();
            spectrum.Add(samples);
            spectrum.Read(bands, wave);
            Assert.InRange(Array.IndexOf(bands, bands.Max()), 24, 26); // 1 kHz between 40 Hz and 16 kHz
            Assert.InRange(bands.Max(), 0.99, 1);
            Assert.True(bands.Count(b => b > 0.5) <= 4);
            Assert.InRange(wave.Max(), 0.9, 1);

            spectrum.Read(bands, wave); // nothing new has come: paused
            Assert.All(bands.Concat(wave), b => Assert.Equal(0, b));
            spectrum.Add(new short[8192]);
            spectrum.Read(bands, wave);
            Assert.All(bands, b => Assert.Equal(0, b));
        }
    }

    /// <summary>Plays a very soft tone for real: run with EVERYPLAYER_LIVE set.</summary>
    [Fact]
    public async Task Live_TheAppHearsItself()
    {
        if (Environment.GetEnvironmentVariable("EVERYPLAYER_LIVE") is not { Length: > 0 })
        {
            return;
        }

        var file = Wave("tone.wav", (1000, 6));
        using var engine = new MediaPlayerEngine { Volume = 0.01 };
        long received = 0;
        var loudest = 0;
        using var capture = new SoundCapture(s =>
        {
            Interlocked.Add(ref received, s.Length / 2);
            foreach (var x in s)
            {
                loudest = Math.Max(loudest, Math.Abs((int)x));
            }
        });
        engine.Open(file, autoPlay: true, TimeSpan.Zero);
        await Task.Delay(2500);
        var result = $"problem {capture.Problem}, frames {received}, loudest {loudest}, position {engine.Position}";
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "EveryPlayerTests", "capture.txt"), result);
        Assert.True(capture.Problem is null && received > 44100 && loudest > 5, result);
    }

    /// <summary>The equalizer and the skipping in the real player, measured on what comes out: run with EVERYPLAYER_LIVE set.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Live_Equalizer_AndSilence(int channels)
    {
        _channels = channels;
        if (Environment.GetEnvironmentVariable("EVERYPLAYER_LIVE") is not { Length: > 0 })
        {
            return;
        }

        var log = new List<string>();
        var level = 0.0;
        using var engine = new MediaPlayerEngine { Volume = 0.02 };
        using var capture = new SoundCapture(s =>
        {
            var sum = 0.0;
            foreach (var x in s)
            {
                sum += (double)x * x;
            }

            level = Math.Sqrt(sum / Math.Max(1, s.Length));
        });
        var opened = 0;
        var ended = new TaskCompletionSource<TimeSpan>();
        engine.MediaOpened += _ => opened++;
        engine.MediaEnded += _ => ended.TrySetResult(engine.Position);

        engine.Open(Wave("tone.wav", (1000, 20)), autoPlay: true, TimeSpan.Zero);
        await Until(() => level > 20, "sound");
        await Task.Delay(500);
        var plain = level;
        var cut = new double[10];
        cut[5] = -12;
        await Change("on (another decoder)", cut, l => l < plain * 0.4);
        Assert.InRange(engine.Position.TotalSeconds, 0.5, 6);
        await Change("other gains", new double[10], l => l > plain * 0.8);
        await Change("other gains", cut, l => l < plain * 0.4);
        await Change("off", null, l => l > plain * 0.8);
        Assert.True(engine.IsPlaying);

        engine.SkipSilence = true;
        opened = 0;
        engine.Open(Wave("gaps.wav", (0, 3), (1000, 2), (0, 5)), autoPlay: true, TimeSpan.Zero);
        await Until(() => opened > 0, "opens");
        await Task.Delay(300);
        log.Add($"starts at {engine.Position.TotalSeconds:0.00} s");
        Assert.InRange(engine.Position.TotalSeconds, 2.8, 3.8);
        var end = await ended.Task.WaitAsync(TimeSpan.FromSeconds(6));
        log.Add($"ends at {end.TotalSeconds:0.00} s");
        Assert.InRange(end.TotalSeconds, 5.2, 5.7);
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "EveryPlayerTests", $"equalizer-{channels}.txt"), log);

        async Task Change(string what, double[]? gains, Func<double, bool> heard)
        {
            var clock = Stopwatch.StartNew();
            engine.SetEqualizer(gains);
            await Until(() => heard(level) && level > 1, what);
            log.Add($"{what}: heard after {clock.ElapsedMilliseconds} ms");
            await Task.Delay(400);
            Assert.True(heard(level), $"{what} does not last: {level}, before {plain}");
        }

        async Task Until(Func<bool> done, string what)
        {
            for (var i = 0; i < 250 && !done(); i++)
            {
                await Task.Delay(20);
            }

            Assert.True(done(), $"{what}: level {level}; {string.Join("; ", log)}; {engine.Position}, opened {opened}, {engine.SourceName}");
        }
    }

    /// <summary>What the real music needs: run with EVERYPLAYER_MUSIC set to a folder. Nothing is played.</summary>
    [Fact]
    public void Silence_InRealMusic()
    {
        if (Environment.GetEnvironmentVariable("EVERYPLAYER_MUSIC") is not { Length: > 0 } music)
        {
            return;
        }

        var log = new List<string>();
        foreach (var entry in MediaFiles.Expand([music]).Take(12))
        {
            var duration = TimeSpan.Zero;
            AudioReader.Read(entry.Path, TimeSpan.Zero, s =>
            {
                duration += TimeSpan.FromSeconds(s.Length / 2.0 / AudioReader.Rate);
                return true;
            });
            var clock = Stopwatch.StartNew();
            var before = Silence.Before(entry.Path, TimeSpan.Zero);
            var first = clock.ElapsedMilliseconds;
            var after = Silence.After(entry.Path, duration);
            log.Add($"{duration:mm\\:ss} before {before.TotalSeconds:0.00} s ({first} ms), after {after.TotalSeconds:0.00} s ({clock.ElapsedMilliseconds - first} ms) {Path.GetExtension(entry.Path)}");
        }

        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "EveryPlayerTests", "silence.txt"), log);
    }
}
