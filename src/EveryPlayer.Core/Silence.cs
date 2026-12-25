namespace EveryPlayer.Core;

/// <summary>Finds the silence before the first and after the last sound of a file.</summary>
internal static class Silence
{
    private const float Threshold = 0.00316f; // -50 dB
    private const int BlockFrames = AudioReader.Rate / 100;
    private static readonly TimeSpan LongestIntro = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BeforeSound = TimeSpan.FromMilliseconds(60);
    private static readonly TimeSpan AfterSound = TimeSpan.FromMilliseconds(300); // lets a last note fade
    private static readonly TimeSpan WorthIt = TimeSpan.FromMilliseconds(500);

    /// <summary>How much silence to leave out from <paramref name="start"/> on; zero when there is hardly any, or nothing else.</summary>
    public static TimeSpan Before(string file, TimeSpan start)
    {
        var meter = new Meter();
        AudioReader.Read(file, start, samples =>
        {
            meter.Add(samples);
            return meter.FirstSound < 0 && meter.Position < LongestIntro.TotalSeconds;
        });
        var silence = TimeSpan.FromSeconds(Math.Max(0, meter.FirstSound)) - BeforeSound;
        return silence > TimeSpan.Zero ? silence : TimeSpan.Zero;
    }

    /// <summary>How long before the end of the file the last sound is over; zero when that is not worth acting on.</summary>
    public static TimeSpan After(string file, TimeSpan duration)
    {
        // The time is counted back from the real end, so it does not matter that seeking is not exact in some formats.
        foreach (var window in new[] { 20.0, 300.0 })
        {
            var from = Math.Max(0, duration.TotalSeconds - window);
            var meter = new Meter();
            if (!AudioReader.Read(file, TimeSpan.FromSeconds(from), samples =>
            {
                meter.Add(samples);
                return true;
            }))
            {
                return TimeSpan.Zero;
            }

            if (meter.LastSound >= 0)
            {
                var silence = TimeSpan.FromSeconds(meter.Position - meter.LastSound) - AfterSound;
                return silence > WorthIt ? silence : TimeSpan.Zero;
            }

            if (from <= 0)
            {
                break;
            }
        }

        return TimeSpan.Zero;
    }

    /// <summary>Measures the level in steps of a hundredth of a second, so that a single click does not count as sound.</summary>
    private sealed class Meter
    {
        private double _sum;
        private int _inBlock;
        private long _frames;

        public double Position => _frames / (double)AudioReader.Rate;

        public double FirstSound { get; private set; } = -1;

        public double LastSound { get; private set; } = -1;

        public void Add(ReadOnlySpan<float> samples)
        {
            for (var i = 0; i + 1 < samples.Length; i += AudioReader.Channels)
            {
                _sum += Math.Max(samples[i] * samples[i], samples[i + 1] * samples[i + 1]);
                _frames++;
                if (++_inBlock < BlockFrames)
                {
                    continue;
                }

                if (Math.Sqrt(_sum / BlockFrames) > Threshold)
                {
                    LastSound = Position;
                    if (FirstSound < 0)
                    {
                        FirstSound = Position - BlockFrames / (double)AudioReader.Rate;
                    }
                }

                _sum = 0;
                _inBlock = 0;
            }
        }
    }
}
