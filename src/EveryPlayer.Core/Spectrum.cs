using System.Numerics;

namespace EveryPlayer.Core;

/// <summary>
/// Turns the latest sound into the levels of frequency bands and a wave, both ready to be drawn: 0 is nothing and 1 as
/// loud as the music has been lately, whatever the volume of the player.
/// </summary>
public sealed class Spectrum
{
    public const int Bands = 48;
    public const int WavePoints = 128;

    private const int Size = 4096;
    private const double Lowest = 40;
    private const double Highest = 16000;
    private const double Range = 42; // decibels from nothing to full
    private const double Quietest = -84; // below this it is noise, not music played softly

    private readonly object _gate = new();
    private readonly float[] _ring = new float[Size];
    private readonly double[] _window = [.. Enumerable.Range(0, Size).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1)))];
    private readonly (int From, int To)[] _bins;
    private readonly Complex[] _work = new Complex[Size];
    private int _at;
    private long _received;
    private long _seen = -1;
    private double _loudest = Quietest;
    private double _peak = 1e-4;

    public Spectrum()
    {
        _bins = new (int, int)[Bands];
        for (var i = 0; i < Bands; i++)
        {
            var from = (int)Math.Round(Edge(i) * Size / SoundCapture.Rate);
            _bins[i] = (from, Math.Max(from + 1, (int)Math.Round(Edge(i + 1) * Size / SoundCapture.Rate)));
        }

        static double Edge(int band) => Lowest * Math.Pow(Highest / Lowest, band / (double)Bands);
    }

    /// <summary>Takes in interleaved stereo samples.</summary>
    public void Add(ReadOnlySpan<short> samples)
    {
        lock (_gate)
        {
            for (var i = 0; i + 1 < samples.Length; i += 2)
            {
                _ring[_at] = (samples[i] + samples[i + 1]) / 65536f;
                _at = (_at + 1) % Size;
            }

            _received += samples.Length / 2;
        }
    }

    /// <summary>Works out the levels of this moment. Both spans are filled with zeros when there is nothing to hear.</summary>
    public void Read(Span<double> bands, Span<double> wave)
    {
        lock (_gate)
        {
            if (_received == _seen)
            {
                bands.Clear(); // nothing has come in since the last time: paused
                wave.Clear();
                return;
            }

            _seen = _received;
            for (var i = 0; i < Size; i++)
            {
                _work[i] = _ring[(_at + i) % Size] * _window[i];
            }

            // The wave starts where it crosses zero upwards, so that a steady tone stands still.
            const int step = 8, search = Size / 4;
            var start = _at + Size - WavePoints * step - search;
            var offset = 0;
            while (offset < search - 1 && !(_ring[(start + offset) % Size] <= 0 && _ring[(start + offset + 1) % Size] > 0))
            {
                offset++;
            }

            var peak = 0.0;
            for (var i = 0; i < wave.Length; i++)
            {
                wave[i] = _ring[(start + offset + i * step) % Size];
                peak = Math.Max(peak, Math.Abs(wave[i]));
            }

            _peak = Math.Max(Math.Max(peak, _peak * 0.995), 1e-4);
            foreach (ref var w in wave)
            {
                w /= _peak;
            }
        }

        Transform(_work);
        Span<double> levels = stackalloc double[Bands];
        var loudest = double.NegativeInfinity;
        for (var i = 0; i < Bands; i++)
        {
            var power = 0.0;
            for (var bin = _bins[i].From; bin < _bins[i].To; bin++)
            {
                var value = _work[bin].Magnitude / (Size / 4.0);
                power = Math.Max(power, value * value);
            }

            // High notes carry less energy; the tilt makes them as visible as the low ones.
            levels[i] = 10 * Math.Log10(power + 1e-20) + 14.0 * i / Bands;
            loudest = Math.Max(loudest, levels[i]);
        }

        _loudest = Math.Max(Math.Max(loudest, _loudest - 0.05), Quietest);
        for (var i = 0; i < bands.Length && i < Bands; i++)
        {
            bands[i] = Math.Clamp((levels[i] - _loudest + Range) / Range, 0, 1);
        }

        if (loudest <= Quietest)
        {
            bands.Clear();
        }
    }

    /// <summary>The fast Fourier transform, in place.</summary>
    private static void Transform(Complex[] x)
    {
        var n = x.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (x[i], x[j]) = (x[j], x[i]);
            }
        }

        for (var length = 2; length <= n; length <<= 1)
        {
            var turn = Complex.FromPolarCoordinates(1, -2 * Math.PI / length);
            for (var i = 0; i < n; i += length)
            {
                var w = Complex.One;
                for (var k = 0; k < length / 2; k++)
                {
                    var (a, b) = (x[i + k], x[i + k + length / 2] * w);
                    x[i + k] = a + b;
                    x[i + k + length / 2] = a - b;
                    w *= turn;
                }
            }
        }
    }
}
