using System.Xml.Linq;
using AvioX.App.DesignSystem.Controls;
using AvioX.Core.Models;
using SkiaSharp;
using Xunit;

namespace AvioX.Tests;

public sealed class GlassBackdropPerformanceTests
{
    [Theory]
    [InlineData(10.0, 1.5, GlassBackdropProfile.DefaultDownsampleScale)]
    [InlineData(14.0, 1.25, GlassBackdropProfile.DefaultDownsampleScale)]
    [InlineData(36.0, 1.5, GlassBackdropProfile.FrostedDownsampleScale)]
    [InlineData(36.0, 2.0, GlassBackdropProfile.FrostedDownsampleScale)]
    public void GlassBlurGeometryComputesDownsampledDimensionsScaledSigmaAndExcludesOuterMargin(
        double blurRadiusDip,
        double renderScale,
        float downsampleScale)
    {
        SKRect deviceBounds = new(200f, 300f, 600f, 380f);
        GlassBlurGeometry geometry = GlassBlurGeometry.Compute(
            deviceBounds,
            surfaceWidth: 1920,
            surfaceHeight: 1080,
            blurRadiusDip,
            renderScale,
            downsampleScale);

        Assert.True(geometry.IsValid);
        Assert.Equal(200 - geometry.MarginPx, geometry.CaptureRect.Left);
        Assert.Equal(300 - geometry.MarginPx, geometry.CaptureRect.Top);
        Assert.Equal(600 + geometry.MarginPx, geometry.CaptureRect.Right);
        Assert.Equal(380 + geometry.MarginPx, geometry.CaptureRect.Bottom);

        float expectedFullSigma = (float)(blurRadiusDip * renderScale) * 0.5f;
        float expectedScaledSigma = MathF.Max(GlassBlurGeometry.MinScaledSigma, expectedFullSigma * downsampleScale);
        Assert.Equal(expectedScaledSigma, geometry.ScaledSigma, precision: 4);

        int expectedDownW = Math.Max(2, (int)MathF.Ceiling(geometry.CaptureRect.Width * downsampleScale));
        int expectedDownH = Math.Max(2, (int)MathF.Ceiling(geometry.CaptureRect.Height * downsampleScale));
        Assert.Equal(expectedDownW, geometry.DownsampleWidth);
        Assert.Equal(expectedDownH, geometry.DownsampleHeight);

        SKRect srcRect = geometry.ComputeSourceRect(geometry.CaptureRect.Width, geometry.CaptureRect.Height);
        float scaleX = geometry.DownsampleWidth / (float)geometry.CaptureRect.Width;
        float scaleY = geometry.DownsampleHeight / (float)geometry.CaptureRect.Height;

        // Outer MarginPx padding must be excluded on all four sides for exact 1:1 video alignment.
        Assert.Equal(geometry.MarginPx * scaleX, srcRect.Left, precision: 3);
        Assert.Equal(geometry.MarginPx * scaleY, srcRect.Top, precision: 3);
        Assert.Equal(deviceBounds.Width * scaleX, srcRect.Width, precision: 3);
        Assert.Equal(deviceBounds.Height * scaleY, srcRect.Height, precision: 3);
    }

    [Fact]
    public void GlassBlurGeometryClampsAtWindowEdgesAndPreservesFullClipDetection()
    {
        // TitleBarIsland touching top/left/right edge of a 1920x1080 surface.
        SKRect titleBarBounds = new(0f, 8f, 1920f, 77f);
        GlassBlurGeometry titleBarGeometry = GlassBlurGeometry.Compute(
            titleBarBounds,
            surfaceWidth: 1920,
            surfaceHeight: 1080,
            blurRadiusDip: 36.0,
            renderScale: 1.5,
            downsampleScale: GlassBackdropProfile.FrostedDownsampleScale);

        Assert.True(titleBarGeometry.IsValid);
        Assert.Equal(0, titleBarGeometry.CaptureRect.Left);
        Assert.Equal(0, titleBarGeometry.CaptureRect.Top);
        Assert.Equal(1920, titleBarGeometry.CaptureRect.Right);
        Assert.True(titleBarGeometry.CaptureRect.Bottom <= 1080);

        // Full window repaint and exact surface-clamped clip must pass full-clip detection.
        Assert.True(titleBarGeometry.IsFullIslandClipped(new SKRectI(0, 0, 1920, 1080)));
        Assert.True(titleBarGeometry.IsFullIslandClipped(titleBarGeometry.ClampedDeviceBounds));

        // Partial button-hover dirty rect inside the title bar must NOT pass full-clip detection.
        Assert.False(titleBarGeometry.IsFullIslandClipped(new SKRectI(1800, 12, 1854, 66)));

        // Right-edge clipped snapshot (e.g. Skia trimmed 1px on surface boundary) still maps safely in bounds.
        SKRect clippedSrc = titleBarGeometry.ComputeSourceRect(
            titleBarGeometry.CaptureRect.Width - 1,
            titleBarGeometry.CaptureRect.Height);
        Assert.True(clippedSrc.Left >= 0f);
        Assert.True(clippedSrc.Right <= titleBarGeometry.DownsampleWidth);
        Assert.True(clippedSrc.Width > 0f);
    }

    [Fact]
    public void GlassBlurGeometryNormalizesPillAndAsymmetricCornerRadii()
    {
        (float pTl, float pTr, float pBr, float pBl) =
            GlassBlurGeometry.NormalizeCornerRadii(120f, 44f, 999, 999, 999, 999);
        Assert.Equal(22f, pTl, precision: 3);
        Assert.Equal(22f, pTr, precision: 3);
        Assert.Equal(22f, pBr, precision: 3);
        Assert.Equal(22f, pBl, precision: 3);

        (float aTl, float aTr, float aBr, float aBl) =
            GlassBlurGeometry.NormalizeCornerRadii(100f, 80f, 60, 0, 0, 0);
        Assert.Equal(60f, aTl, precision: 3);
        Assert.Equal(0f, aTr, precision: 3);
        Assert.Equal(0f, aBr, precision: 3);
        Assert.Equal(0f, aBl, precision: 3);

        (float tTl, float tTr, float tBr, float tBl) =
            GlassBlurGeometry.NormalizeCornerRadii(120f, 44f, 999, 999, 0, 0);
        Assert.Equal(44f, tTl, precision: 3);
        Assert.Equal(44f, tTr, precision: 3);
        Assert.Equal(0f, tBr, precision: 3);
        Assert.Equal(0f, tBl, precision: 3);
    }

    [Fact]
    public void GlassBlurCadenceGateThrottlesSixtyFpsFramesAndBypassesOnGeometryOrForcedShow()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));
        GlassBlurCadenceGate gate = new(clock, TimeSpan.FromMilliseconds(30));

        GlassBlurGeometry baseGeom = GlassBlurGeometry.Compute(
            new SKRect(12f, 12f, 1908f, 81f),
            1920,
            1080,
            blurRadiusDip: 10.0,
            renderScale: 1.5,
            downsampleScale: GlassBackdropProfile.DefaultDownsampleScale);
        GlassBlurCacheSignature sigA = baseGeom.ToCacheSignature(GlassTransparencyMode.Default, isLight: false);

        // Initial frame with no cached backdrop always refreshes.
        Assert.True(gate.ShouldRefresh(sigA, hasCachedBackdrop: false, isFullIslandClipped: true, forceRefresh: false));
        gate.RecordRefresh(sigA);

        // Intermediate 60fps video frame (+16.67ms < 30ms) reuses cached blurred texture.
        clock.Advance(TimeSpan.FromMilliseconds(16.67));
        Assert.False(gate.ShouldRefresh(sigA, hasCachedBackdrop: true, isFullIslandClipped: true, forceRefresh: false));

        // Next 60fps video frame (+33.34ms >= 30ms) refreshes cleanly at ~30Hz.
        clock.Advance(TimeSpan.FromMilliseconds(16.67));
        Assert.True(gate.ShouldRefresh(sigA, hasCachedBackdrop: true, isFullIslandClipped: true, forceRefresh: false));
        gate.RecordRefresh(sigA);

        // Geometry change (resize / sliding drawer / expanding volume pill) bypasses throttle immediately.
        clock.Advance(TimeSpan.FromMilliseconds(8));
        GlassBlurGeometry resizedGeom = GlassBlurGeometry.Compute(
            new SKRect(12f, 12f, 1908f, 96f),
            1920,
            1080,
            blurRadiusDip: 10.0,
            renderScale: 1.5,
            downsampleScale: GlassBackdropProfile.DefaultDownsampleScale);
        GlassBlurCacheSignature sigResized = resizedGeom.ToCacheSignature(GlassTransparencyMode.Default, isLight: false);
        Assert.True(gate.ShouldRefresh(sigResized, hasCachedBackdrop: true, isFullIslandClipped: true, forceRefresh: false));
        gate.RecordRefresh(sigResized);

        // Explicit HUD show / mode change bypasses throttle immediately.
        clock.Advance(TimeSpan.FromMilliseconds(5));
        Assert.True(gate.ShouldRefresh(sigResized, hasCachedBackdrop: true, isFullIslandClipped: true, forceRefresh: true));
        gate.RecordRefresh(sigResized);

        // Partial dirty clip (e.g. button hover while paused) keeps reusing cached backdrop even past 30ms.
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.False(gate.ShouldRefresh(sigResized, hasCachedBackdrop: true, isFullIslandClipped: false, forceRefresh: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GlassBackdropProfileGuaranteesZeroBlurForOffAndClearModesAndDownsamplesDefaultAndFrosted(bool isLight)
    {
        GlassBackdropProfile off = GlassBackdropProfile.Resolve(GlassTransparencyMode.Off, isLight);
        Assert.False(off.IsEnabled);
        Assert.False(off.RequiresBlur);
        Assert.Equal(0f, off.DownsampleScale);
        Assert.Equal(0.0, off.BlurRadiusDip);

        GlassBackdropProfile clear = GlassBackdropProfile.Resolve(GlassTransparencyMode.Clear, isLight);
        Assert.True(clear.IsEnabled);
        Assert.False(clear.RequiresBlur);
        Assert.Equal(0f, clear.DownsampleScale);
        Assert.Equal(0.0, clear.BlurRadiusDip);

        GlassBackdropProfile def = GlassBackdropProfile.Resolve(GlassTransparencyMode.Default, isLight);
        Assert.True(def.IsEnabled);
        Assert.True(def.RequiresBlur);
        Assert.InRange(def.DownsampleScale, 0.25f, 0.34f);
        Assert.True(def.BlurRadiusDip > 0.0);

        GlassBackdropProfile frosted = GlassBackdropProfile.Resolve(GlassTransparencyMode.Frosted, isLight);
        Assert.True(frosted.IsEnabled);
        Assert.True(frosted.RequiresBlur);
        Assert.Equal(0.25f, frosted.DownsampleScale);
        Assert.True(frosted.BlurRadiusDip > def.BlurRadiusDip);
    }

    [Fact]
    public void MainWindowAndGlassSurfaceXamlAvoidRequiresFullOpacityHandlingAndTitleBarDropShadow()
    {
        string repoRoot = LocateRepositoryRoot();

        string mainWindowPath = Path.Combine(repoRoot, "src", "AvioX.App", "Views", "MainWindow.axaml");
        XDocument mainWindowDoc = XDocument.Load(mainWindowPath);
        Assert.DoesNotContain(
            mainWindowDoc.Descendants().SelectMany(e => e.Attributes()),
            a => a.Name.LocalName.Contains("RequiresFullOpacityHandling", StringComparison.Ordinal));

        string glassSurfacePath = Path.Combine(repoRoot, "src", "AvioX.App", "DesignSystem", "Controls", "GlassSurface.axaml");
        XDocument glassSurfaceDoc = XDocument.Load(glassSurfacePath);
        Assert.DoesNotContain(
            glassSurfaceDoc.Descendants().SelectMany(e => e.Attributes()),
            a => a.Name.LocalName.Contains("RequiresFullOpacityHandling", StringComparison.Ordinal));

        string titleBarPath = Path.Combine(repoRoot, "src", "AvioX.App", "Views", "Controls", "AvioTitleBarIsland.axaml");
        XDocument titleBarDoc = XDocument.Load(titleBarPath);
        Assert.DoesNotContain(
            titleBarDoc.Descendants(),
            e => string.Equals(e.Name.LocalName, "DropShadowEffect", StringComparison.Ordinal));
    }

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "AvioX.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate AvioX.sln from test base directory.");
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _utcNow.UtcTicks;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow += delta;
    }
}
