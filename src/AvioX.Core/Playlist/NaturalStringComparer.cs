using System.Globalization;

namespace AvioX.Core.Playlist;

/// <summary>
/// Culture-aware Windows-style natural string comparer (e.g. "Episode 2.mkv" sorts before "Episode 10.mkv").
/// </summary>
public sealed class NaturalStringComparer : IComparer<string?>
{
    private readonly CompareInfo _compareInfo;
    private readonly CompareOptions _compareOptions;

    public NaturalStringComparer(CultureInfo? culture = null, CompareOptions compareOptions = CompareOptions.IgnoreCase)
    {
        _compareInfo = (culture ?? CultureInfo.CurrentCulture).CompareInfo;
        _compareOptions = compareOptions;
    }

    public static NaturalStringComparer Instance { get; } = new();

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

        int ix = 0;
        int iy = 0;
        int lenX = x.Length;
        int lenY = y.Length;

        while (ix < lenX && iy < lenY)
        {
            bool xDigit = IsAsciiDigit(x[ix]);
            bool yDigit = IsAsciiDigit(y[iy]);

            if (xDigit && yDigit)
            {
                int startX = ix;
                while (ix < lenX && IsAsciiDigit(x[ix]))
                {
                    ix++;
                }

                int startY = iy;
                while (iy < lenY && IsAsciiDigit(y[iy]))
                {
                    iy++;
                }

                int numericComparison = CompareNumericSegments(
                    x.AsSpan(startX, ix - startX),
                    y.AsSpan(startY, iy - startY));

                if (numericComparison != 0)
                {
                    return numericComparison;
                }
            }
            else if (xDigit != yDigit)
            {
                int singleComparison = _compareInfo.Compare(
                    x.AsSpan(ix, 1),
                    y.AsSpan(iy, 1),
                    _compareOptions);
                if (singleComparison != 0)
                {
                    return singleComparison;
                }

                return xDigit ? -1 : 1;
            }
            else
            {
                int startX = ix;
                while (ix < lenX && !IsAsciiDigit(x[ix]))
                {
                    ix++;
                }

                int startY = iy;
                while (iy < lenY && !IsAsciiDigit(y[iy]))
                {
                    iy++;
                }

                int textComparison = _compareInfo.Compare(
                    x.AsSpan(startX, ix - startX),
                    y.AsSpan(startY, iy - startY),
                    _compareOptions);

                if (textComparison != 0)
                {
                    return textComparison;
                }
            }
        }

        if (ix < lenX)
        {
            return 1;
        }

        if (iy < lenY)
        {
            return -1;
        }

        return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
    }

    private static int CompareNumericSegments(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        ReadOnlySpan<char> trimmedA = a.TrimStart('0');
        ReadOnlySpan<char> trimmedB = b.TrimStart('0');

        int lengthComparison = trimmedA.Length.CompareTo(trimmedB.Length);
        if (lengthComparison != 0)
        {
            return lengthComparison;
        }

        int valueComparison = trimmedA.CompareTo(trimmedB, StringComparison.Ordinal);
        if (valueComparison != 0)
        {
            return valueComparison;
        }

        // Deterministic tie-breaker for equal values with different leading-zero counts (e.g. "02" vs "2").
        return a.Length.CompareTo(b.Length);
    }

    private static bool IsAsciiDigit(char c)
    {
        return c >= '0' && c <= '9';
    }
}
