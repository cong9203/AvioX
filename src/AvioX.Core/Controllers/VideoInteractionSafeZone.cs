namespace AvioX.Core.Controllers;

/// <summary>
/// Defines the middle horizontal safe band on the video surface where single-click toggles play/pause.
/// Excludes top chrome (titlebar/badges + buffer) and bottom controls (seekbar/playback pills + buffer)
/// while guaranteeing the middle band never collapses on small windows.
/// </summary>
public static class VideoInteractionSafeZone
{
    public const double TopExclusionMinHeight = 72.0;
    public const double TopExclusionRatio = 0.13;
    public const double BottomExclusionMinHeight = 104.0;
    public const double BottomExclusionRatio = 0.18;
    public const double MaxCombinedExclusionRatio = 0.65;

    public static (double TopExclusion, double BottomExclusion) GetSafeBandBounds(double viewportHeight)
    {
        if (double.IsNaN(viewportHeight) || double.IsInfinity(viewportHeight) || viewportHeight <= 0.0)
        {
            return (0.0, 0.0);
        }

        double top = Math.Max(TopExclusionMinHeight, viewportHeight * TopExclusionRatio);
        double bottom = Math.Max(BottomExclusionMinHeight, viewportHeight * BottomExclusionRatio);

        double maxExcluded = viewportHeight * MaxCombinedExclusionRatio;
        double combined = top + bottom;
        if (combined > maxExcluded && combined > 0.0)
        {
            double scale = maxExcluded / combined;
            top *= scale;
            bottom *= scale;
        }

        return (top, bottom);
    }

    public static bool IsClickToPauseAllowed(double pointerY, double viewportHeight)
    {
        if (double.IsNaN(pointerY) || double.IsInfinity(pointerY) ||
            double.IsNaN(viewportHeight) || double.IsInfinity(viewportHeight) ||
            viewportHeight <= 0.0 || pointerY < 0.0 || pointerY > viewportHeight)
        {
            return false;
        }

        (double topExclusion, double bottomExclusion) = GetSafeBandBounds(viewportHeight);
        return pointerY > topExclusion && pointerY < viewportHeight - bottomExclusion;
    }
}
