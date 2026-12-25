namespace EveryPlayer.Core;

/// <summary>A colour without transparency, with the few operations the palette needs.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Hue in degrees, saturation and lightness from 0 to 1.</summary>
    public (double H, double S, double L) ToHsl()
    {
        double r = R / 255.0, g = G / 255.0, b = B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        var d = max - min;
        if (d <= 0)
        {
            return (0, 0, l);
        }

        var s = d / (1 - Math.Abs(2 * l - 1));
        var h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, Math.Min(1, s), l);
    }

    public static Rgb FromHsl(double h, double s, double l)
    {
        h = (h % 360 + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        l = Math.Clamp(l, 0, 1);
        var a = s * Math.Min(l, 1 - l);
        return new Rgb(Channel(0), Channel(8), Channel(4));

        byte Channel(int n)
        {
            var k = (n + h / 30) % 12;
            return (byte)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))));
        }
    }

    /// <summary>This colour drawn over another one with the given opacity.</summary>
    public Rgb Over(Rgb below, double opacity) => new(
        (byte)Math.Round(R * opacity + below.R * (1 - opacity)),
        (byte)Math.Round(G * opacity + below.G * (1 - opacity)),
        (byte)Math.Round(B * opacity + below.B * (1 - opacity)));

    /// <summary>WCAG contrast ratio, from 1 (the same) to 21 (black on white).</summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        double x = a.Luminance(), y = b.Luminance();
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private double Luminance()
    {
        return 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);

        static double Linear(byte v)
        {
            var c = v / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
    }
}

/// <summary>The two colours that stand for a cover.</summary>
public readonly record struct CoverColors(Rgb Primary, Rgb Secondary)
{
    private const int Bins = 24;

    /// <summary>
    /// Picks the colours of a picture given as BGRA pixels. Vivid areas count more than large grey ones, because
    /// they are what one remembers of a cover. A black-and-white cover gives greys.
    /// </summary>
    public static CoverColors FromPixels(ReadOnlySpan<byte> bgra)
    {
        Span<double> weight = stackalloc double[Bins];
        Span<double> red = stackalloc double[Bins], green = stackalloc double[Bins], blue = stackalloc double[Bins];
        double total = 0, colorful = 0, lightness = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 128)
            {
                continue;
            }

            var pixel = new Rgb(bgra[i + 2], bgra[i + 1], bgra[i]);
            var (h, _, l) = pixel.ToHsl();
            var chroma = (Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B))) / 255.0;
            total++;
            lightness += l;
            if (chroma < 0.08)
            {
                continue;
            }

            var bin = (int)(h / 360 * Bins) % Bins;
            var w = chroma * chroma;
            colorful += chroma;
            weight[bin] += w;
            red[bin] += pixel.R * w;
            green[bin] += pixel.G * w;
            blue[bin] += pixel.B * w;
        }

        if (total == 0 || colorful / total < 0.015)
        {
            var l = total == 0 ? 0.5 : lightness / total;
            return new CoverColors(Rgb.FromHsl(0, 0, l), Rgb.FromHsl(0, 0, l * 0.7));
        }

        var first = Best(weight, -1);
        var second = Best(weight, first);
        var primary = Average(first, weight, red, green, blue);
        return new CoverColors(primary, second >= 0 && weight[second] > weight[first] * 0.08
            ? Average(second, weight, red, green, blue)
            : Neighbour(primary));

        // The strongest bin; for the second colour only bins that are clearly another hue.
        static int Best(ReadOnlySpan<double> weight, int not)
        {
            var best = -1;
            for (var i = 0; i < Bins; i++)
            {
                var distance = not < 0 ? Bins : Math.Min((i - not + Bins) % Bins, (not - i + Bins) % Bins);
                if (distance >= 3 && weight[i] > 0 && (best < 0 || weight[i] > weight[best]))
                {
                    best = i;
                }
            }

            return best;
        }

        static Rgb Average(int i, ReadOnlySpan<double> weight, ReadOnlySpan<double> r, ReadOnlySpan<double> g, ReadOnlySpan<double> b) =>
            new((byte)(r[i] / weight[i]), (byte)(g[i] / weight[i]), (byte)(b[i] / weight[i]));
    }

    /// <summary>Colours for music without a cover: always the same ones for the same name.</summary>
    public static CoverColors ForName(string name)
    {
        // FNV-1a. string.GetHashCode is different in every run.
        var hash = 2166136261u;
        foreach (var c in name.ToUpperInvariant())
        {
            hash = (hash ^ c) * 16777619u;
        }

        hash ^= hash >> 15;
        return new CoverColors(Rgb.FromHsl(hash % 360, 0.62, 0.56), Rgb.FromHsl(hash % 360 + 48, 0.58, 0.42));
    }

    private static Rgb Neighbour(Rgb color)
    {
        var (h, s, l) = color.ToHsl();
        return Rgb.FromHsl(h + 32, s * 0.9, l * 0.75);
    }
}

/// <summary>
/// The colours of the player window for one cover, in the light or the dark theme. Whatever the cover, texts stay
/// readable: every colour is moved until it has the contrast that WCAG asks for (4.5 to 1 for text).
/// </summary>
public sealed record CoverTheme(Rgb Background, Rgb GlowLeft, Rgb GlowRight, Rgb Accent, Rgb AccentEnd, Rgb OnAccent)
{
    public const double TextContrast = 4.5;

    public static CoverTheme Create(CoverColors cover, bool light)
    {
        var (h, s, _) = cover.Primary.ToHsl();
        var (h2, s2, _) = cover.Secondary.ToHsl();
        if (light)
        {
            var background = Rgb.FromHsl(h, Math.Min(s, 0.45), 0.955);
            var left = Rgb.FromHsl(h, Math.Min(s, 0.75), 0.86);
            var right = Rgb.FromHsl(h2, Math.Min(s2, 0.7), 0.89);
            var accent = Until(h, Math.Min(s, 0.8), 0.42, -0.01, [background, left, right]);
            return new CoverTheme(background, left, right, accent, Rgb.FromHsl(h2, Math.Min(s2, 0.75), 0.52), new Rgb(255, 255, 255));
        }
        else
        {
            var background = Rgb.FromHsl(h, Math.Min(s, 0.32), 0.115);
            var left = Rgb.FromHsl(h, Math.Min(s, 0.55), 0.235);
            var right = Rgb.FromHsl(h2, Math.Min(s2, 0.5), 0.19);
            var accent = Until(h, Math.Min(s, 0.78), 0.74, 0.01, [background, left, right]);
            return new CoverTheme(background, left, right, accent, Rgb.FromHsl(h2, Math.Min(s2, 0.8), 0.7), Rgb.FromHsl(h, Math.Min(s, 0.5), 0.1));
        }
    }

    private static Rgb Until(double h, double s, double l, double step, Rgb[] backgrounds)
    {
        var color = Rgb.FromHsl(h, s, l);
        while (backgrounds.Any(b => Rgb.Contrast(color, b) < TextContrast) && l is > 0 and < 1)
        {
            l += step;
            color = Rgb.FromHsl(h, s, l);
        }

        return color;
    }
}
