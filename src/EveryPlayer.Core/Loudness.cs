using System.Collections.Concurrent;

namespace EveryPlayer.Core;

/// <summary>
/// How loud a track is as a whole, measured the way broadcasters do (ITU-R BS.1770, "LUFS"), and by how much it has to be
/// turned up or down to be as loud as the others. The files themselves are never changed.
/// </summary>
public static class Loudness
{
    public const double Target = -16; // LUFS; most streaming services are near this
    private const double MaxBoost = 12;
    private const int Rate = 48000; // the filters of the standard are given for this rate
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(10); // enough to know a concert or a film

    /// <summary>What has been measured already, by playlist path. NaN: there is nothing to measure.</summary>
    private static readonly ConcurrentDictionary<string, double> Results = new(StringComparer.OrdinalIgnoreCase);

    public static double? Known(string path) => Results.TryGetValue(path, out var lufs) ? lufs : null;

    /// <summary>A result from last time.</summary>
    public static void Remember(string path, double lufs) => Results.TryAdd(path, lufs);

    public static void Forget(string path) => Results.TryRemove(path, out _);

    /// <summary>The factor for the volume; 1 when nothing is known.</summary>
    public static double Gain(double? lufs) =>
        lufs is { } l && double.IsFinite(l) ? Math.Pow(10, Math.Min(Target - l, MaxBoost) / 20) : 1;

    /// <summary>Measures a playlist entry, or takes what is known. Blocks for the time it takes to decode the file.</summary>
    internal static double Of(string path, string file, TimeSpan start, TimeSpan? end) =>
        Results.GetOrAdd(path, _ => Measure(file, start, end) ?? double.NaN);

    /// <summary>The integrated loudness in LUFS, or null for silence and unreadable files.</summary>
    internal static double? Measure(string file, TimeSpan start = default, TimeSpan? end = null)
    {
        var length = end is { } e && e - start < Longest ? e - start : Longest;
        var left = (long)(length.TotalSeconds * Rate);
        var meter = new Meter();
        return AudioReader.Read(file, start, samples =>
        {
            var take = (int)Math.Min(left, samples.Length / 2);
            meter.Add(samples[..(take * 2)]);
            left -= take;
            return left > 0;
        }, rate: Rate) ? meter.Result() : null;
    }

    private sealed class Meter
    {
        private const int StepFrames = Rate / 10; // blocks of 400 ms that overlap by three quarters
        private readonly List<double> _steps = [];
        private Filter _left;
        private Filter _right;
        private double _sum;
        private int _inStep;

        public void Add(ReadOnlySpan<float> samples)
        {
            for (var i = 0; i + 1 < samples.Length; i += 2)
            {
                var l = _left.Next(samples[i]);
                var r = _right.Next(samples[i + 1]);
                _sum += l * l + r * r;
                if (++_inStep == StepFrames)
                {
                    _steps.Add(_sum / StepFrames);
                    _sum = 0;
                    _inStep = 0;
                }
            }
        }

        public double? Result()
        {
            var blocks = new List<double>();
            for (var i = 3; i < _steps.Count; i++)
            {
                blocks.Add((_steps[i] + _steps[i - 1] + _steps[i - 2] + _steps[i - 3]) / 4);
            }

            // Pauses do not count: first what is nearly silent, then what is much quieter than the rest.
            var heard = blocks.Where(b => Lufs(b) > -70).ToList();
            if (heard.Count == 0)
            {
                return null;
            }

            var gate = Lufs(heard.Average()) - 10;
            return Lufs(heard.Where(b => Lufs(b) > gate).Average());
        }

        private static double Lufs(double power) => -0.691 + 10 * Math.Log10(Math.Max(power, 1e-12));
    }

    /// <summary>The "K" weighting for 48 kHz from the standard: a shelf for the head, then a high-pass.</summary>
    private struct Filter
    {
        private double _a1, _a2, _b1, _b2;

        public double Next(double x)
        {
            var v = x + 1.69065929318241 * _a1 - 0.73248077421585 * _a2;
            var y = 1.53512485958697 * v - 2.69169618940638 * _a1 + 1.19839281085285 * _a2;
            (_a2, _a1) = (_a1, v);
            var w = y + 1.99004745483398 * _b1 - 0.99007225036621 * _b2;
            var z = w - 2 * _b1 + _b2;
            (_b2, _b1) = (_b1, w);
            return z;
        }
    }
}
