using System.Globalization;

namespace EveryPlayer.Core;

/// <summary>Explorer-like ordering: digit runs compare as numbers, the rest case-insensitively.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    private static readonly CompareInfo Text = CultureInfo.InvariantCulture.CompareInfo;

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            int si = i, sj = j;
            int c;
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                while (i < x.Length && char.IsAsciiDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && char.IsAsciiDigit(y[j]))
                {
                    j++;
                }

                var a = x.AsSpan(si, i - si).TrimStart('0');
                var b = y.AsSpan(sj, j - sj).TrimStart('0');
                c = a.Length != b.Length ? a.Length.CompareTo(b.Length) : a.SequenceCompareTo(b);
            }
            else
            {
                while (i < x.Length && !char.IsAsciiDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && !char.IsAsciiDigit(y[j]))
                {
                    j++;
                }

                // One side may be an empty run (digit against text): the empty run sorts first.
                c = Text.Compare(x.AsSpan(si, i - si), y.AsSpan(sj, j - sj), CompareOptions.IgnoreCase);
            }

            if (c != 0)
            {
                return c;
            }
        }

        var rest = (x.Length - i).CompareTo(y.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(x, y);
    }
}
