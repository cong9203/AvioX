using AvioX.Core.Models;

namespace AvioX.Core.Controllers;

/// <summary>
/// Computes the live runtime libmpv <c>sub-margin-y</c> offset so subtitles sit cleanly above
/// the bottom playback HUD when visible, restoring the user's baseline margin when auto-hidden.
/// </summary>
public static class SubtitleAutoLiftCalculator
{
    public const double MpvReferenceHeight = 720.0;
    public const double WindowedHudClearanceDip = 96.0;
    public const double FullscreenHudClearanceDip = 104.0;
    public const int MaxAutoLiftMarginY = 220;

    /// <summary>
    /// Maps UI subtitle vertical margin percentage (0..25%) into libmpv's <c>sub-margin-y</c> coordinate space (0..180).
    /// </summary>
    public static int MapBaseMarginPercentToMpvUnits(int verticalMarginPercent)
    {
        int clamped = Math.Clamp(
            verticalMarginPercent,
            AppSettings.MinSubtitleVerticalMarginPercent,
            AppSettings.MaxSubtitleVerticalMarginPercent);

        return (int)Math.Round(clamped * 7.2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Returns the effective runtime <c>sub-margin-y</c> value without mutating persisted settings.
    /// </summary>
    public static int CalculateEffectiveMarginY(
        int baseMarginPercent,
        bool isHudVisible,
        double viewportHeightDip,
        bool isFullscreen)
    {
        int baseMarginY = MapBaseMarginPercentToMpvUnits(baseMarginPercent);
        if (!isHudVisible)
        {
            return baseMarginY;
        }

        double effectiveViewportHeight =
            double.IsNaN(viewportHeightDip) || double.IsInfinity(viewportHeightDip) || viewportHeightDip <= 0.0
                ? (isFullscreen ? 1080.0 : MpvReferenceHeight)
                : viewportHeightDip;

        double clearanceDip = isFullscreen ? FullscreenHudClearanceDip : WindowedHudClearanceDip;
        int liftedUnits = (int)Math.Round(
            (clearanceDip / effectiveViewportHeight) * MpvReferenceHeight,
            MidpointRounding.AwayFromZero);

        return Math.Clamp(liftedUnits, baseMarginY, MaxAutoLiftMarginY);
    }
}
