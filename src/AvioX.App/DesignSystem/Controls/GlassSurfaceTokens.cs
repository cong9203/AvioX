namespace AvioX.App.DesignSystem.Controls;

public readonly record struct GlassSurfacePreset(
    double BlurRadius,
    double SurfaceOpacity,
    double BorderOpacity);

public static class GlassSurfaceTokens
{
    // Live Glass Blur ON
    public const double LightBlurRadius = 30.0;
    public const double LightBlurSurfaceOpacity = 0.25;
    public const double LightBlurBorderOpacity = 0.12;

    public const double DarkBlurRadius = 35.0;
    public const double DarkBlurSurfaceOpacity = 0.40;
    public const double DarkBlurBorderOpacity = 0.17;

    // Live Glass Blur OFF
    public const double LightSolidSurfaceOpacity = 0.35;
    public const double LightSolidBorderOpacity = 0.17;

    public const double DarkSolidSurfaceOpacity = 0.80;
    public const double DarkSolidBorderOpacity = 0.25;

    public static GlassSurfacePreset GetPreset(bool isLight, bool isBlurEnabled)
    {
        if (isBlurEnabled)
        {
            return isLight
                ? new GlassSurfacePreset(LightBlurRadius, LightBlurSurfaceOpacity, LightBlurBorderOpacity)
                : new GlassSurfacePreset(DarkBlurRadius, DarkBlurSurfaceOpacity, DarkBlurBorderOpacity);
        }

        return isLight
            ? new GlassSurfacePreset(0.0, LightSolidSurfaceOpacity, LightSolidBorderOpacity)
            : new GlassSurfacePreset(0.0, DarkSolidSurfaceOpacity, DarkSolidBorderOpacity);
    }
}
