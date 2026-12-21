using AvioX.Core.Controllers;
using AvioX.Core.Models;
using Xunit;

namespace AvioX.Tests;

public sealed class AutoHideControllerTests
{
    [Fact]
    public void EvaluateHidesControlsAndCursorAfterDelayWhilePlaying()
    {
        DateTimeOffset now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            AutoHideDelaySeconds = 2.5,
            PlaybackState = PlaybackState.Playing
        };

        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);

        now = now.AddSeconds(2.4);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        now = now.AddSeconds(0.2);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);
        Assert.True(controller.IsCursorHidden);

        controller.NotifyUserActivity();
        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);
    }

    [Fact]
    public void EvaluateStaysVisibleWhenPausedOrIdle()
    {
        DateTimeOffset now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            AutoHideDelaySeconds = 2.5,
            PlaybackState = PlaybackState.Paused
        };

        now = now.AddSeconds(10);
        controller.Evaluate();

        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);
    }

    [Fact]
    public void EvaluateStaysVisibleWhenHoveringDraggingOrPopupOpen()
    {
        DateTimeOffset now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            AutoHideDelaySeconds = 2.5,
            PlaybackState = PlaybackState.Playing,
            IsPointerOverControls = true
        };

        now = now.AddSeconds(10);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        controller.IsPointerOverControls = false;
        controller.IsDraggingSlider = true;
        now = now.AddSeconds(10);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        controller.IsDraggingSlider = false;
        controller.IsPopupOpen = true;
        now = now.AddSeconds(10);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        controller.IsPopupOpen = false;
        controller.IsDrawerOpen = true;
        now = now.AddSeconds(10);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        controller.IsDrawerOpen = false;
        now = now.AddSeconds(3);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);
        Assert.True(controller.IsCursorHidden);
    }

    [Fact]
    public void EvaluateZeroDelayNeverHidesControls()
    {
        DateTimeOffset now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            AutoHideDelaySeconds = 0,
            PlaybackState = PlaybackState.Playing
        };

        now = now.AddMinutes(5);
        controller.Evaluate();

        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);
    }

    [Theory]
    [InlineData(PlaybackState.Playing)]
    [InlineData(PlaybackState.Paused)]
    public void PointerExitHidesControlsAfterDebounceDuringActiveMediaAndRestoresOnReentry(PlaybackState activeState)
    {
        DateTimeOffset now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            AutoHideDelaySeconds = 2.5,
            PlaybackState = activeState
        };

        controller.NotifyPointerExited();
        Assert.False(controller.IsPointerInWindow);
        Assert.True(controller.AreControlsVisible);

        now = now.AddMilliseconds(100);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        now = now.AddMilliseconds(60);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);

        controller.NotifyPointerEntered();
        Assert.True(controller.IsPointerInWindow);
        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);
    }

    [Fact]
    public void PointerExitKeepsControlsVisibleWhenIdleAndRestoresOnReturnToIdle()
    {
        DateTimeOffset now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            PlaybackState = PlaybackState.Idle
        };

        controller.NotifyPointerExited();
        now = now.AddSeconds(1);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        controller.PlaybackState = PlaybackState.Playing;
        now = now.AddMilliseconds(200);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);

        controller.PlaybackState = PlaybackState.Idle;
        Assert.True(controller.AreControlsVisible);
    }

    [Fact]
    public void PointerExitRespectsPopupDrawerAndSliderDragHolds()
    {
        DateTimeOffset now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            PlaybackState = PlaybackState.Playing,
            IsPopupOpen = true
        };

        controller.NotifyPointerExited();
        now = now.AddSeconds(1);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        controller.IsPopupOpen = false;
        controller.IsDrawerOpen = true;
        now = now.AddSeconds(1);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        controller.IsDrawerOpen = false;
        controller.IsDraggingSlider = true;
        now = now.AddSeconds(1);
        controller.Evaluate();
        Assert.True(controller.AreControlsVisible);

        controller.IsDraggingSlider = false;
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);

        controller.NotifyUserActivity();
        Assert.True(controller.IsPointerInWindow);
        Assert.True(controller.AreControlsVisible);
    }
}
