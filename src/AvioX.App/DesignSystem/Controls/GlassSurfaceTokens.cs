namespace AvioX.App.DesignSystem.Controls;

public readonly record struct GlassSurfacePreset(
    double BlurRadius,
    double SurfaceOpacity,
    double Vibrancy,
    double BackdropBrightness,
    double RimLightIntensity,
    double SheenGloss,
    double EdgeRefraction,
    double ShadowDepth);

public static class GlassSurfaceTokens
{
    // Finalized Liquid Glass — Live Blur ON (Dark)
    public const double DarkSurfaceOpacity = 0.30;
    public const double DarkBlurRadius = 20.0;
    public const double DarkVibrancy = 1.00;
    public const double DarkBackdropBrightness = -0.10;
    public const double DarkRimLightIntensity = 0.30;
    public const double DarkSheenGloss = 0.30;
    public const double DarkEdgeRefraction = 0.40;
    public const double DarkShadowDepth = 0.50;

    // Finalized Liquid Glass — Live Blur ON (Light)
    public const double LightSurfaceOpacity = 0.30;
    public const double LightBlurRadius = 20.0;
    public const double LightVibrancy = 1.10;
    public const double LightBackdropBrightness = 0.00;
    public const double LightRimLightIntensity = 0.16;
    public const double LightSheenGloss = 0.20;
    public const double LightEdgeRefraction = 0.22;
    public const double LightShadowDepth = 0.30;

    // Live Glass Blur OFF (solid fallback)
    public const double LightSolidSurfaceOpacity = 0.91;
    public const double DarkSolidSurfaceOpacity = 0.85;

    public static GlassSurfacePreset GetPreset(bool isLight, bool isBlurEnabled)
    {
        if (isBlurEnabled)
        {
            return isLight
                ? new GlassSurfacePreset(
                    LightBlurRadius,
                    LightSurfaceOpacity,
                    LightVibrancy,
                    LightBackdropBrightness,
                    LightRimLightIntensity,
                    LightSheenGloss,
                    LightEdgeRefraction,
                    LightShadowDepth)
                : new GlassSurfacePreset(
                    DarkBlurRadius,
                    DarkSurfaceOpacity,
                    DarkVibrancy,
                    DarkBackdropBrightness,
                    DarkRimLightIntensity,
                    DarkSheenGloss,
                    DarkEdgeRefraction,
                    DarkShadowDepth);
        }

        return isLight
            ? new GlassSurfacePreset(0.0, LightSolidSurfaceOpacity, 1.0, 0.0, 0.0, 0.0, 0.0, LightShadowDepth)
            : new GlassSurfacePreset(0.0, DarkSolidSurfaceOpacity, 1.0, 0.0, 0.0, 0.0, 0.0, DarkShadowDepth);
    }
}
