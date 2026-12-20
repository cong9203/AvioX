using AvioX.Core.Formatting;
using Xunit;

namespace AvioX.Tests;

public sealed class TimeFormatterTests
{
    [Theory]
    [InlineData(0, false, "00:00")]
    [InlineData(5, false, "00:05")]
    [InlineData(65, false, "01:05")]
    [InlineData(3599, false, "59:59")]
    [InlineData(3600, false, "01:00:00")]
    [InlineData(3661, false, "01:01:01")]
    [InlineData(125, true, "00:02:05")]
    [InlineData(-10, false, "00:00")]
    [InlineData(-10, true, "00:00:00")]
    public void FormatTimestampSecondsFormatsExpectedClock(double seconds, bool forceHours, string expected)
    {
        string result = TimeFormatter.FormatTimestamp(seconds, forceHours);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void FormatTimestampNaNAndInfinityClampsToZero()
    {
        Assert.Equal("00:00", TimeFormatter.FormatTimestamp(double.NaN));
        Assert.Equal("00:00:00", TimeFormatter.FormatTimestamp(double.PositiveInfinity, forceHours: true));
        Assert.Equal("00:00", TimeFormatter.FormatTimestamp(TimeSpan.FromSeconds(-5)));
    }
}
