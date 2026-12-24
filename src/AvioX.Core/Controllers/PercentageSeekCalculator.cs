using AvioX.Core.Formatting;

namespace AvioX.Core.Controllers;

/// <summary>
/// Computes percentage seek targets and OSD labels for numeric keys 0–9 (0%–90%).
/// </summary>
public static class PercentageSeekCalculator
{
    public static TimeSpan? CalculateTarget(int digit, TimeSpan duration)
    {
        if (digit is < 0 or > 9)
        {
            return null;
        }

        double totalSeconds = duration.TotalSeconds;
        if (double.IsNaN(totalSeconds) || double.IsInfinity(totalSeconds) || totalSeconds <= 0.0)
        {
            return null;
        }

        return TimeSpan.FromSeconds(totalSeconds * (digit / 10.0));
    }

    public static string FormatOsd(int digit, TimeSpan target, TimeSpan duration)
    {
        int clampedDigit = Math.Clamp(digit, 0, 9);
        int percent = clampedDigit * 10;
        bool forceHours = duration.TotalSeconds >= 3600.0;
        return $"{percent}% • {TimeFormatter.FormatTimestamp(target, forceHours)}";
    }
}
