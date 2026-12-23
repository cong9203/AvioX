using AvioX.Core.Controllers;
using Xunit;

namespace AvioX.Tests;

public sealed class VideoInteractionSafeZoneTests
{
    [Theory]
    [InlineData(1080.0, 140.4, 194.4)]
    [InlineData(720.0, 93.6, 129.6)]
    [InlineData(480.0, 72.0, 104.0)]
    public void GetSafeBandBoundsScalesCleanlyAcrossWindowedAndFullscreenHeights(
        double viewportHeight,
        double expectedTop,
        double expectedBottom)
    {
        (double top, double bottom) = VideoInteractionSafeZone.GetSafeBandBounds(viewportHeight);

        Assert.Equal(expectedTop, top, precision: 3);
        Assert.Equal(expectedBottom, bottom, precision: 3);
    }

    [Theory]
    [InlineData(1080.0, 0.0, false)]
    [InlineData(1080.0, 70.0, false)]
    [InlineData(1080.0, 140.4, false)]
    [InlineData(1080.0, 141.0, true)]
    [InlineData(1080.0, 540.0, true)]
    [InlineData(1080.0, 885.0, true)]
    [InlineData(1080.0, 885.6, false)]
    [InlineData(1080.0, 1000.0, false)]
    [InlineData(1080.0, 1080.0, false)]
    public void IsClickToPauseAllowedEnforcesMiddleBandInFullscreen1080p(
        double viewportHeight,
        double pointerY,
        bool expected)
    {
        Assert.Equal(expected, VideoInteractionSafeZone.IsClickToPauseAllowed(pointerY, viewportHeight));
    }

    [Theory]
    [InlineData(720.0, 50.0, false)]
    [InlineData(720.0, 93.6, false)]
    [InlineData(720.0, 94.0, true)]
    [InlineData(720.0, 360.0, true)]
    [InlineData(720.0, 590.0, true)]
    [InlineData(720.0, 590.4, false)]
    [InlineData(720.0, 680.0, false)]
    public void IsClickToPauseAllowedEnforcesMiddleBandInWindowed720p(
        double viewportHeight,
        double pointerY,
        bool expected)
    {
        Assert.Equal(expected, VideoInteractionSafeZone.IsClickToPauseAllowed(pointerY, viewportHeight));
    }

    [Theory]
    [InlineData(480.0, 72.0, false)]
    [InlineData(480.0, 73.0, true)]
    [InlineData(480.0, 240.0, true)]
    [InlineData(480.0, 375.0, true)]
    [InlineData(480.0, 376.0, false)]
    public void IsClickToPauseAllowedRespectsMinimumWindowBounds(
        double viewportHeight,
        double pointerY,
        bool expected)
    {
        Assert.Equal(expected, VideoInteractionSafeZone.IsClickToPauseAllowed(pointerY, viewportHeight));
    }

    [Theory]
    [InlineData(200.0)]
    [InlineData(150.0)]
    [InlineData(100.0)]
    public void SmallWindowsScaleExclusionsProportionallyAndNeverCollapseMiddleBand(double viewportHeight)
    {
        (double top, double bottom) = VideoInteractionSafeZone.GetSafeBandBounds(viewportHeight);
        double middleHeight = viewportHeight - top - bottom;

        Assert.True(middleHeight >= viewportHeight * 0.349);
        Assert.False(VideoInteractionSafeZone.IsClickToPauseAllowed(top, viewportHeight));
        Assert.False(VideoInteractionSafeZone.IsClickToPauseAllowed(viewportHeight - bottom, viewportHeight));
        Assert.True(VideoInteractionSafeZone.IsClickToPauseAllowed(top + (middleHeight / 2.0), viewportHeight));
    }

    [Theory]
    [InlineData(double.NaN, 720.0)]
    [InlineData(double.PositiveInfinity, 720.0)]
    [InlineData(300.0, double.NaN)]
    [InlineData(300.0, double.PositiveInfinity)]
    [InlineData(300.0, 0.0)]
    [InlineData(300.0, -100.0)]
    [InlineData(-1.0, 720.0)]
    [InlineData(721.0, 720.0)]
    public void InvalidOrOutOfBoundsCoordinatesReturnFalse(double pointerY, double viewportHeight)
    {
        Assert.False(VideoInteractionSafeZone.IsClickToPauseAllowed(pointerY, viewportHeight));
    }
}
