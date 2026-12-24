using AvioX.Core.Controllers;
using Xunit;

namespace AvioX.Tests;

public sealed class PrecisionControlsTests
{
    [Fact]
    public void ShortClickBelowThresholdDoesNotBoostAndAllowsClickToPause()
    {
        ManualTimeProvider clock = new();
        HoldSpeedBoostController controller = new(clock);

        controller.BeginPress(currentSpeed: 1.0, canBoost: true);
        clock.Advance(TimeSpan.FromMilliseconds(220));

        HoldSpeedBoostActivation eval = controller.EvaluateHold();
        Assert.False(eval.ShouldActivate);
        Assert.False(controller.IsBoostActive);

        HoldSpeedBoostReleaseResult release = controller.EndPress();
        Assert.False(release.WasBoostActive);
        Assert.True(release.ShouldAllowClickToPause);
        Assert.Null(release.RestoreSpeed);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public void HoldAtOrAboveThresholdBoostsTo2xAndRestoresExactPriorSpeedWithoutClickToPause(double initialSpeed)
    {
        ManualTimeProvider clock = new();
        HoldSpeedBoostController controller = new(clock);

        controller.BeginPress(currentSpeed: initialSpeed, canBoost: true);
        clock.Advance(HoldSpeedBoostController.HoldThreshold);

        HoldSpeedBoostActivation eval = controller.EvaluateHold();
        Assert.True(eval.ShouldActivate);
        Assert.Equal(2.0, eval.TargetSpeed);
        Assert.Equal(initialSpeed, eval.PreviousSpeed);
        Assert.True(controller.IsBoostActive);
        Assert.Equal(initialSpeed, controller.PreviousSpeed);

        // Repeated evaluation while still held is a no-op.
        Assert.False(controller.EvaluateHold().ShouldActivate);

        HoldSpeedBoostReleaseResult release = controller.EndPress();
        Assert.True(release.WasBoostActive);
        Assert.False(release.ShouldAllowClickToPause);
        Assert.Equal(initialSpeed, release.RestoreSpeed);
        Assert.False(controller.IsBoostActive);
        Assert.Null(controller.PreviousSpeed);
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(2.5)]
    public void HoldWhenAlreadyAtOrAbove2xNeverSlowsDownAndSuppressesClickToPause(double initialSpeed)
    {
        ManualTimeProvider clock = new();
        HoldSpeedBoostController controller = new(clock);

        controller.BeginPress(currentSpeed: initialSpeed, canBoost: true);
        clock.Advance(TimeSpan.FromMilliseconds(450));

        HoldSpeedBoostActivation eval = controller.EvaluateHold();
        Assert.False(eval.ShouldActivate);

        HoldSpeedBoostReleaseResult release = controller.EndPress();
        Assert.False(release.WasBoostActive);
        Assert.False(release.ShouldAllowClickToPause);
        Assert.Null(release.RestoreSpeed);
    }

    [Fact]
    public void DoubleClickCancelsAndSuppressesBoost()
    {
        ManualTimeProvider clock = new();
        HoldSpeedBoostController controller = new(clock);

        controller.BeginPress(currentSpeed: 1.0, canBoost: true);
        clock.Advance(TimeSpan.FromMilliseconds(120));

        HoldSpeedBoostCancelResult cancel = controller.NotifyDoubleClick();
        Assert.False(cancel.WasBoostActive);

        clock.Advance(TimeSpan.FromMilliseconds(400));
        Assert.False(controller.EvaluateHold().ShouldActivate);

        HoldSpeedBoostReleaseResult release = controller.EndPress();
        Assert.False(release.WasBoostActive);
        Assert.False(release.ShouldAllowClickToPause);
    }

    [Fact]
    public void CancelDuringActiveBoostRestoresPreviousSpeed()
    {
        ManualTimeProvider clock = new();
        HoldSpeedBoostController controller = new(clock);

        controller.BeginPress(currentSpeed: 1.25, canBoost: true);
        clock.Advance(TimeSpan.FromMilliseconds(350));
        Assert.True(controller.EvaluateHold().ShouldActivate);

        HoldSpeedBoostCancelResult cancel = controller.Cancel();
        Assert.True(cancel.WasBoostActive);
        Assert.Equal(1.25, cancel.RestoreSpeed);
        Assert.False(controller.IsBoostActive);
        Assert.False(controller.IsTrackingPress);
    }

    [Fact]
    public void HoldWhileCannotBoostIsNoOpAndSuppressesClickToPauseAfterThreshold()
    {
        ManualTimeProvider clock = new();
        HoldSpeedBoostController controller = new(clock);

        controller.BeginPress(currentSpeed: 1.0, canBoost: false);
        clock.Advance(TimeSpan.FromMilliseconds(350));
        Assert.False(controller.EvaluateHold().ShouldActivate);

        HoldSpeedBoostReleaseResult release = controller.EndPress();
        Assert.False(release.WasBoostActive);
        Assert.False(release.ShouldAllowClickToPause);
    }

    [Theory]
    [InlineData(0, 600, 0, "0% • 00:00")]
    [InlineData(1, 600, 60, "10% • 01:00")]
    [InlineData(5, 600, 300, "50% • 05:00")]
    [InlineData(9, 600, 540, "90% • 09:00")]
    [InlineData(5, 5070, 2535, "50% • 00:42:15")]
    public void PercentageSeekCalculatorComputesTargetAndFormatsOsd(
        int digit,
        double durationSeconds,
        double expectedTargetSeconds,
        string expectedOsd)
    {
        TimeSpan duration = TimeSpan.FromSeconds(durationSeconds);
        TimeSpan? target = PercentageSeekCalculator.CalculateTarget(digit, duration);

        Assert.NotNull(target);
        Assert.Equal(expectedTargetSeconds, target.Value.TotalSeconds, precision: 3);
        Assert.Equal(expectedOsd, PercentageSeekCalculator.FormatOsd(digit, target.Value, duration));
    }

    [Theory]
    [InlineData(-1, 600)]
    [InlineData(10, 600)]
    [InlineData(5, 0)]
    [InlineData(5, -10)]
    public void PercentageSeekCalculatorRejectsInvalidDigitsOrDuration(int digit, double durationSeconds)
    {
        TimeSpan? target = PercentageSeekCalculator.CalculateTarget(digit, TimeSpan.FromSeconds(durationSeconds));
        Assert.Null(target);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => 10_000_000;

        public override long GetTimestamp() => _timestamp;

        public void Advance(TimeSpan delta) => _timestamp += delta.Ticks;
    }
}
