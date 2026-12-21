namespace AvioX.Core.Formatting;

public static class VideoBadgeFormatter
{
    public static string FormatResolutionBadge(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return string.Empty;
        }

        int longEdge = Math.Max(width, height);
        int shortEdge = Math.Min(width, height);

        if (longEdge >= 3800 || shortEdge >= 2000)
        {
            return "4K";
        }

        if (longEdge >= 2500 || shortEdge >= 1400)
        {
            return "2K";
        }

        if (longEdge >= 1800 || shortEdge >= 1000)
        {
            return "FHD";
        }

        if (longEdge >= 1200 || shortEdge >= 700)
        {
            return "HD";
        }

        return "SD";
    }

    public static bool IsHdrVideo(string? gamma, string? primaries, double sigPeak)
    {
        _ = primaries;

        if (!string.IsNullOrWhiteSpace(gamma))
        {
            string normalizedGamma = gamma.Trim();
            if (normalizedGamma.Equals("pq", StringComparison.OrdinalIgnoreCase) ||
                normalizedGamma.Equals("hlg", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (!double.IsNaN(sigPeak) && !double.IsInfinity(sigPeak) && sigPeak > 1.01)
        {
            return true;
        }

        return false;
    }

    public static string FormatSpeedBadge(string? speedLabel)
    {
        return string.IsNullOrWhiteSpace(speedLabel)
            ? "1x"
            : speedLabel.Trim();
    }
}
