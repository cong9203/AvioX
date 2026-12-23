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

    [Theory]
    [InlineData(0.0, 1080.0, true)]
    [InlineData(90.0, 1080.0, true)]
    [InlineData(90.1, 1080.0, false)]
    [InlineData(540.0, 1080.0, false)]
    [InlineData(949.9, 1080.0, false)]
    [InlineData(950.0, 1080.0, true)]
    [InlineData(1080.0, 1080.0, true)]
    [InlineData(10.0, 0.0, false)]
    [InlineData(double.NaN, 1080.0, false)]
    public void IsInFullscreenHotZoneMatchesTopAndBottomThresholds(double pointerY, double viewportHeight, bool expected)
    {
        Assert.Equal(expected, AutoHideController.IsInFullscreenHotZone(pointerY, viewportHeight));
    }

    [Fact]
    public void FullscreenHiddenHudIgnoresCenterPointerMovementAndWakesInHotZones()
    {
        DateTimeOffset now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            AutoHideDelaySeconds = 2.5,
            PlaybackState = PlaybackState.Playing,
            IsFullscreen = true
        };

        now = now.AddSeconds(3);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);
        Assert.True(controller.IsCursorHidden);

        // Moving mouse in center region must NOT wake HUD in fullscreen,
        // but MUST immediately show the mouse cursor and reset the cursor idle timer.
        controller.NotifyPointerMoved(pointerY: 540.0, viewportHeight: 1080.0);
        Assert.False(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);

        // Cursor stays visible before idle timeout expires while HUD stays hidden.
        now = now.AddSeconds(2.0);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);

        // Moving mouse in center again resets the cursor idle timer.
        controller.NotifyPointerMoved(pointerY: 560.0, viewportHeight: 1080.0);
        now = now.AddSeconds(2.0);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);

        // Once the cursor idle timeout expires while HUD is hidden, the cursor hides again.
        now = now.AddSeconds(0.6);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);
        Assert.True(controller.IsCursorHidden);

        // Pointer enter outside hot zones keeps HUD hidden while making cursor visible.
        controller.NotifyPointerEntered(pointerY: 400.0, viewportHeight: 1080.0);
        Assert.False(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);

        // Top hot zone (<= 90px) wakes HUD and keeps cursor visible.
        controller.NotifyPointerMoved(pointerY: 90.0, viewportHeight: 1080.0);
        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);

        // Let HUD and cursor hide again, then test bottom hot zone (<= 130px from bottom).
        now = now.AddSeconds(3);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);
        Assert.True(controller.IsCursorHidden);

        controller.NotifyPointerMoved(pointerY: 950.0, viewportHeight: 1080.0);
        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);
    }

    [Fact]
    public void FullscreenHiddenHudWakesOnExplicitUserActivityAndWindowedWakesInCenter()
    {
        DateTimeOffset now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            AutoHideDelaySeconds = 2.5,
            PlaybackState = PlaybackState.Playing,
            IsFullscreen = true
        };

        now = now.AddSeconds(3);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);

        // Explicit user activity (e.g., clicking video to pause/play) wakes HUD in fullscreen.
        controller.NotifyUserActivity();
        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);

        // Switching back to windowed mode restores center-region pointer wake-up.
        controller.IsFullscreen = false;
        now = now.AddSeconds(3);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);

        controller.NotifyPointerMoved(pointerY: 360.0, viewportHeight: 720.0);
        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);
    }

    [Fact]
    public void FullscreenHiddenHudStaysHiddenThroughTransientSeekBufferingAndWakesOnPause()
    {
        DateTimeOffset now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        AutoHideController controller = new(() => now)
        {
            AutoHideDelaySeconds = 2.5,
            PlaybackState = PlaybackState.Playing,
            IsFullscreen = true
        };

        now = now.AddSeconds(3);
        controller.Evaluate();
        Assert.False(controller.AreControlsVisible);
        Assert.True(controller.IsCursorHidden);

        // Keyboard seek triggers libmpv core-idle -> PlaybackState.Buffering -> Playing.
        // Hidden HUD and hidden cursor must remain undisturbed throughout.
        controller.PlaybackState = PlaybackState.Buffering;
        Assert.False(controller.AreControlsVisible);
        Assert.True(controller.IsCursorHidden);

        now = now.AddMilliseconds(80);
        controller.PlaybackState = PlaybackState.Playing;
        Assert.False(controller.AreControlsVisible);
        Assert.True(controller.IsCursorHidden);

        // Pausing (e.g., center-click or Space) must still wake and hold the HUD visible.
        controller.PlaybackState = PlaybackState.Paused;
        Assert.True(controller.AreControlsVisible);
        Assert.False(controller.IsCursorHidden);
    }
}
