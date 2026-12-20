using System.Globalization;

namespace AvioX.Core.Formatting;

public static class TimeFormatter
{
    public static string FormatTimestamp(TimeSpan value, bool forceHours = false)
    {
        if (value < TimeSpan.Zero)
        {
            value = TimeSpan.Zero;
        }

        int totalSeconds = (int)Math.Floor(value.TotalSeconds);
        int hours = totalSeconds / 3600;
        int minutes = (totalSeconds % 3600) / 60;
        int seconds = totalSeconds % 60;

        if (forceHours || hours > 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{hours:D2}:{minutes:D2}:{seconds:D2}");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{minutes:D2}:{seconds:D2}");
    }

    public static string FormatTimestamp(double seconds, bool forceHours = false)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0)
        {
            return forceHours ? "00:00:00" : "00:00";
        }

        return FormatTimestamp(TimeSpan.FromSeconds(seconds), forceHours);
    }
}
