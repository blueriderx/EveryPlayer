using System.Globalization;

namespace EveryPlayer.Core;

/// <summary>The ten bands of the equalizer, and how FFmpeg is told about them.</summary>
public static class Equalizer
{
    public const double MaxGain = 12;

    public static readonly IReadOnlyList<int> Frequencies = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    /// <summary>The curves to choose from. The names are translated by the window.</summary>
    public static readonly IReadOnlyList<(string Name, double[] Gains)> Presets =
    [
        ("Flat", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Bass", [6, 5, 4, 2, 0, 0, 0, 0, 0, 0]),
        ("Treble", [0, 0, 0, 0, 0, 1, 2, 4, 5, 6]),
        ("Vocal", [-3, -2, -1, 1, 3, 4, 3, 2, 0, -1]),
        ("Rock", [4, 3, 2, 0, -1, -1, 1, 2, 3, 4]),
        ("Pop", [-1, 0, 2, 3, 3, 1, 0, -1, -1, -1]),
        ("Jazz", [3, 2, 1, 2, -1, -1, 0, 1, 2, 3]),
        ("Classical", [3, 2, 1, 1, 0, 0, 0, 1, 2, 3]),
        ("Dance", [5, 4, 2, 0, 0, -1, 1, 2, 3, 3]),
        ("Night", [-5, -3, -1, 0, 2, 3, 2, 1, -1, -3]),
    ];

    /// <summary>Ten finite gains within the limits, whatever was given.</summary>
    public static double[] Clean(IReadOnlyList<double>? gains) =>
        [.. Enumerable.Range(0, Frequencies.Count).Select(i =>
            gains is not null && i < gains.Count && double.IsFinite(gains[i]) ? Math.Clamp(gains[i], -MaxGain, MaxGain) : 0)];

    /// <summary>
    /// The filters for these gains. Everything is first made quieter by half of the largest boost, and a limiter catches
    /// what would still be too loud, so that a boost never distorts.
    /// </summary>
    public static string Filters(IReadOnlyList<double> gains)
    {
        var clean = Clean(gains);
        var room = Math.Max(0, clean.Max()) / 2;
        var bands = Frequencies.Select((f, i) => (f, g: clean[i])).Where(b => b.g != 0)
            .Select(b => string.Create(CultureInfo.InvariantCulture, $"equalizer=f={b.f}:t=o:w=1:g={b.g:0.#}"));
        return string.Join(',',
        [
            // Without named channels, as many files have them, the bands would silently do nothing.
            "aformat=sample_fmts=fltp:channel_layouts=mono|stereo|2.1|quad|5.0|5.1|6.1|7.1",
            string.Create(CultureInfo.InvariantCulture, $"volume=-{room:0.##}dB"), .. bands, "alimiter=limit=0.95:level=0",
        ]);
    }
}
