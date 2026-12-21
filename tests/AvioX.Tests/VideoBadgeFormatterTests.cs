using AvioX.Core.Formatting;
using Xunit;

namespace AvioX.Tests;

public sealed class VideoBadgeFormatterTests
{
    [Theory]
    [InlineData(0, 0, "")]
    [InlineData(-1, 1080, "")]
    [InlineData(1920, 0, "")]
    [InlineData(640, 480, "SD")]
    [InlineData(720, 576, "SD")]
    [InlineData(854, 480, "SD")]
    [InlineData(1280, 720, "HD")]
    [InlineData(1280, 536, "HD")]
    [InlineData(720, 1280, "HD")]
    [InlineData(1920, 1080, "FHD")]
    [InlineData(1920, 800, "FHD")]
    [InlineData(1080, 1920, "FHD")]
    [InlineData(2560, 1440, "2K")]
    [InlineData(2560, 1080, "2K")]
    [InlineData(1440, 2560, "2K")]
    [InlineData(3840, 2160, "4K")]
    [InlineData(3840, 1600, "4K")]
    [InlineData(4096, 1716, "4K")]
    [InlineData(2160, 3840, "4K")]
    public void FormatResolutionBadgeHandlesLandscapeUltrawideAndPortrait(int width, int height, string expected)
    {
        Assert.Equal(expected, VideoBadgeFormatter.FormatResolutionBadge(width, height));
    }

    [Theory]
    [InlineData("pq", "bt.2020", 1.0, true)]
    [InlineData("PQ", "bt.2020", 0.0, true)]
    [InlineData(" hlg ", "bt.2020", 1.0, true)]
    [InlineData("HLG", null, 0.0, true)]
    [InlineData("bt.709", "bt.709", 1.0, false)]
    [InlineData("bt.1886", "bt.709", 1.0, false)]
    [InlineData("srgb", "bt.709", 0.0, false)]
    [InlineData(null, null, 1.01, false)]
    [InlineData(null, null, 1.02, true)]
    [InlineData("bt.1886", "bt.2020", 4.926, true)]
    [InlineData(null, null, double.NaN, false)]
    [InlineData(null, null, double.PositiveInfinity, false)]
    public void IsHdrVideoDetectsPqHlgAndPeakLuminance(string? gamma, string? primaries, double sigPeak, bool expected)
    {
        Assert.Equal(expected, VideoBadgeFormatter.IsHdrVideo(gamma, primaries, sigPeak));
    }

    [Theory]
    [InlineData("1x", "1x")]
    [InlineData("1.25x", "1.25x")]
    [InlineData(" 2x ", "2x")]
    [InlineData("", "1x")]
    [InlineData(null, "1x")]
    public void FormatSpeedBadgeFormatsCleanly(string? speedLabel, string expected)
    {
        Assert.Equal(expected, VideoBadgeFormatter.FormatSpeedBadge(speedLabel));
    }
}
