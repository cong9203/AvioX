using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace AvioX.App.Services;

/// <summary>
/// Caches shared read-only brand bitmap assets so startup decodes app-glyph.png once
/// instead of redundantly across MainWindow, TitleBarIsland, and SettingsOverlay.
/// </summary>
internal static class AppBrandAssets
{
    private static readonly Uri AppLogoUri = new("avares://AvioX/Assets/app-glyph.png");
    private static readonly Lock SyncLock = new();

    private static Bitmap? s_brandLogoBitmap;
    private static bool s_logoLoaded;

    public static Bitmap? GetBrandLogo()
    {
        if (s_logoLoaded)
        {
            return s_brandLogoBitmap;
        }

        lock (SyncLock)
        {
            if (s_logoLoaded)
            {
                return s_brandLogoBitmap;
            }

            if (AssetLoader.Exists(AppLogoUri))
            {
                using Stream logoStream = AssetLoader.Open(AppLogoUri);
                s_brandLogoBitmap = new Bitmap(logoStream);
            }

            s_logoLoaded = true;
            return s_brandLogoBitmap;
        }
    }

    public static void DisposeAll()
    {
        lock (SyncLock)
        {
            s_brandLogoBitmap?.Dispose();
            s_brandLogoBitmap = null;
            s_logoLoaded = false;
        }
    }
}
