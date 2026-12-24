using AvioX.Core.Models;
using SkiaSharp;

namespace AvioX.App.DesignSystem.Controls;

/// <summary>
/// Monochrome Cinema visual and downsampling parameters for each <see cref="GlassTransparencyMode"/>
/// and theme variant. Zero saturated accents are permitted.
/// </summary>
internal readonly record struct GlassBackdropProfile(
    bool IsEnabled,
    bool RequiresBlur,
    float DownsampleScale,
    double BlurRadiusDip,
    SKColor TintColor,
    SKColor SheenTopColor,
    SKColor SheenMidColor,
    SKColor SheenBottomColor,
    SKColor InnerRimTopColor,
    SKColor InnerRimBottomColor)
{
    public const float DefaultDownsampleScale = 1f / 3f;
    public const float FrostedDownsampleScale = 0.25f;

    public static GlassBackdropProfile Resolve(GlassTransparencyMode mode, bool isLight)
    {
        if (mode == GlassTransparencyMode.Off)
        {
            return default;
        }

        if (mode == GlassTransparencyMode.Clear)
        {
            return isLight
                ? new GlassBackdropProfile(
                    IsEnabled: true,
                    RequiresBlur: false,
                    DownsampleScale: 0f,
                    BlurRadiusDip: 0.0,
                    TintColor: new SKColor(0xF8, 0xF8, 0xFC, 0x3C),
                    SheenTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x58),
                    SheenMidColor: new SKColor(0xFF, 0xFF, 0xFF, 0x0A),
                    SheenBottomColor: new SKColor(0xFF, 0xFF, 0xFF, 0x20),
                    InnerRimTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x66),
                    InnerRimBottomColor: new SKColor(0x00, 0x00, 0x00, 0x1C))
                : new GlassBackdropProfile(
                    IsEnabled: true,
                    RequiresBlur: false,
                    DownsampleScale: 0f,
                    BlurRadiusDip: 0.0,
                    TintColor: new SKColor(0x14, 0x14, 0x18, 0x4A),
                    SheenTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x24),
                    SheenMidColor: new SKColor(0xFF, 0xFF, 0xFF, 0x04),
                    SheenBottomColor: new SKColor(0xFF, 0xFF, 0xFF, 0x10),
                    InnerRimTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x38),
                    InnerRimBottomColor: new SKColor(0xFF, 0xFF, 0xFF, 0x18));
        }

        if (mode == GlassTransparencyMode.Frosted)
        {
            return isLight
                ? new GlassBackdropProfile(
                    IsEnabled: true,
                    RequiresBlur: true,
                    DownsampleScale: FrostedDownsampleScale,
                    BlurRadiusDip: 36.0,
                    TintColor: new SKColor(0xF8, 0xF8, 0xFC, 0x64),
                    SheenTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x62),
                    SheenMidColor: new SKColor(0xFF, 0xFF, 0xFF, 0x10),
                    SheenBottomColor: new SKColor(0xFF, 0xFF, 0xFF, 0x24),
                    InnerRimTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x6C),
                    InnerRimBottomColor: new SKColor(0x00, 0x00, 0x00, 0x1C))
                : new GlassBackdropProfile(
                    IsEnabled: true,
                    RequiresBlur: true,
                    DownsampleScale: FrostedDownsampleScale,
                    BlurRadiusDip: 36.0,
                    TintColor: new SKColor(0x18, 0x18, 0x1C, 0x90),
                    SheenTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x1E),
                    SheenMidColor: new SKColor(0xFF, 0xFF, 0xFF, 0x04),
                    SheenBottomColor: new SKColor(0xFF, 0xFF, 0xFF, 0x0C),
                    InnerRimTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x32),
                    InnerRimBottomColor: new SKColor(0xFF, 0xFF, 0xFF, 0x14));
        }

        // GlassTransparencyMode.Default (and any normalized fallback)
        return isLight
            ? new GlassBackdropProfile(
                IsEnabled: true,
                RequiresBlur: true,
                DownsampleScale: DefaultDownsampleScale,
                BlurRadiusDip: 14.0,
                TintColor: new SKColor(0xF8, 0xF8, 0xFC, 0x48),
                SheenTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x5C),
                SheenMidColor: new SKColor(0xFF, 0xFF, 0xFF, 0x0C),
                SheenBottomColor: new SKColor(0xFF, 0xFF, 0xFF, 0x22),
                InnerRimTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x66),
                InnerRimBottomColor: new SKColor(0x00, 0x00, 0x00, 0x1A))
            : new GlassBackdropProfile(
                IsEnabled: true,
                RequiresBlur: true,
                DownsampleScale: DefaultDownsampleScale,
                BlurRadiusDip: 10.0,
                TintColor: new SKColor(0x18, 0x18, 0x1C, 0x78),
                SheenTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x22),
                SheenMidColor: new SKColor(0xFF, 0xFF, 0xFF, 0x04),
                SheenBottomColor: new SKColor(0xFF, 0xFF, 0xFF, 0x0E),
                InnerRimTopColor: new SKColor(0xFF, 0xFF, 0xFF, 0x34),
                InnerRimBottomColor: new SKColor(0xFF, 0xFF, 0xFF, 0x16));
    }
}

/// <summary>
/// Pure geometry and sigma-scaling math for downsampled, region-clipped backdrop capture and blur.
/// </summary>
internal readonly record struct GlassBlurGeometry(
    bool IsValid,
    SKRect DeviceBounds,
    SKRectI ClampedDeviceBounds,
    SKRectI CaptureRect,
    int MarginPx,
    int DownsampleWidth,
    int DownsampleHeight,
    float ScaledSigma)
{
    public const int MinMarginPx = 2;
    public const int MaxMarginPx = 64;
    public const float MinScaledSigma = 0.25f;

    public static GlassBlurGeometry Compute(
        SKRect deviceBounds,
        int surfaceWidth,
        int surfaceHeight,
        double blurRadiusDip,
        double renderScale,
        float downsampleScale)
    {
        if (surfaceWidth <= 0 ||
            surfaceHeight <= 0 ||
            deviceBounds.Width <= 0.5f ||
            deviceBounds.Height <= 0.5f ||
            downsampleScale <= 0f ||
            !float.IsFinite(downsampleScale) ||
            !double.IsFinite(blurRadiusDip) ||
            !double.IsFinite(renderScale))
        {
            return default;
        }

        int clampedLeft = Math.Clamp((int)MathF.Floor(deviceBounds.Left), 0, surfaceWidth);
        int clampedTop = Math.Clamp((int)MathF.Floor(deviceBounds.Top), 0, surfaceHeight);
        int clampedRight = Math.Clamp((int)MathF.Ceiling(deviceBounds.Right), 0, surfaceWidth);
        int clampedBottom = Math.Clamp((int)MathF.Ceiling(deviceBounds.Bottom), 0, surfaceHeight);

        if (clampedRight <= clampedLeft || clampedBottom <= clampedTop)
        {
            return default;
        }

        SKRectI clampedDeviceBounds = new(clampedLeft, clampedTop, clampedRight, clampedBottom);

        float effectiveScale = (float)Math.Max(renderScale, 0.5);
        float blurRadiusPx = (float)Math.Max(0.0, blurRadiusDip) * effectiveScale;
        float fullSigmaPx = blurRadiusPx * 0.5f;
        float scaledSigma = MathF.Max(MinScaledSigma, fullSigmaPx * downsampleScale);
        int marginPx = Math.Clamp((int)MathF.Ceiling(fullSigmaPx * 2.5f), MinMarginPx, MaxMarginPx);

        int capLeft = Math.Clamp(clampedLeft - marginPx, 0, surfaceWidth);
        int capTop = Math.Clamp(clampedTop - marginPx, 0, surfaceHeight);
        int capRight = Math.Clamp(clampedRight + marginPx, 0, surfaceWidth);
        int capBottom = Math.Clamp(clampedBottom + marginPx, 0, surfaceHeight);

        int capWidth = capRight - capLeft;
        int capHeight = capBottom - capTop;
        if (capWidth <= 0 || capHeight <= 0)
        {
            return default;
        }

        int downWidth = Math.Max(2, (int)MathF.Ceiling(capWidth * downsampleScale));
        int downHeight = Math.Max(2, (int)MathF.Ceiling(capHeight * downsampleScale));

        return new GlassBlurGeometry(
            IsValid: true,
            DeviceBounds: deviceBounds,
            ClampedDeviceBounds: clampedDeviceBounds,
            CaptureRect: new SKRectI(capLeft, capTop, capRight, capBottom),
            MarginPx: marginPx,
            DownsampleWidth: downWidth,
            DownsampleHeight: downHeight,
            ScaledSigma: scaledSigma);
    }

    /// <summary>
    /// Checks whether the active Skia device clip covers the surface-clamped island bounds
    /// (with 1px AA rounding tolerance) so partial dirty repaints (e.g. button hover while paused)
    /// do not overwrite the cached backdrop with previously composited foreground chrome.
    /// </summary>
    public bool IsFullIslandClipped(SKRectI deviceClipBounds)
    {
        if (!IsValid || deviceClipBounds.IsEmpty)
        {
            return false;
        }

        int targetLeft = Math.Min(ClampedDeviceBounds.Left + 1, ClampedDeviceBounds.Right);
        int targetTop = Math.Min(ClampedDeviceBounds.Top + 1, ClampedDeviceBounds.Bottom);
        int targetRight = Math.Max(ClampedDeviceBounds.Right - 1, ClampedDeviceBounds.Left);
        int targetBottom = Math.Max(ClampedDeviceBounds.Bottom - 1, ClampedDeviceBounds.Top);

        return deviceClipBounds.Left <= targetLeft &&
               deviceClipBounds.Top <= targetTop &&
               deviceClipBounds.Right >= targetRight &&
               deviceClipBounds.Bottom >= targetBottom;
    }

    /// <summary>
    /// Computes the exact source rectangle inside the downsampled blurred texture that maps
    /// pixel-for-pixel to <see cref="DeviceBounds"/>, excluding outer <see cref="MarginPx"/> blur padding.
    /// </summary>
    public SKRect ComputeSourceRect(int actualSnapshotWidth, int actualSnapshotHeight)
    {
        if (!IsValid || actualSnapshotWidth <= 0 || actualSnapshotHeight <= 0)
        {
            return SKRect.Empty;
        }

        float scaleX = DownsampleWidth / (float)actualSnapshotWidth;
        float scaleY = DownsampleHeight / (float)actualSnapshotHeight;

        float srcLeft = Math.Clamp((DeviceBounds.Left - CaptureRect.Left) * scaleX, 0f, DownsampleWidth);
        float srcTop = Math.Clamp((DeviceBounds.Top - CaptureRect.Top) * scaleY, 0f, DownsampleHeight);
        float srcRight = Math.Clamp((DeviceBounds.Right - CaptureRect.Left) * scaleX, srcLeft, DownsampleWidth);
        float srcBottom = Math.Clamp((DeviceBounds.Bottom - CaptureRect.Top) * scaleY, srcTop, DownsampleHeight);

        return new SKRect(srcLeft, srcTop, srcRight, srcBottom);
    }

    public static (float TopLeft, float TopRight, float BottomRight, float BottomLeft) NormalizeCornerRadii(
        float width,
        float height,
        double topLeft,
        double topRight,
        double bottomRight,
        double bottomLeft)
    {
        if (width <= 0f || height <= 0f)
        {
            return (0f, 0f, 0f, 0f);
        }

        float tl = MathF.Max(0f, double.IsFinite(topLeft) ? (float)topLeft : 0f);
        float tr = MathF.Max(0f, double.IsFinite(topRight) ? (float)topRight : 0f);
        float br = MathF.Max(0f, double.IsFinite(bottomRight) ? (float)bottomRight : 0f);
        float bl = MathF.Max(0f, double.IsFinite(bottomLeft) ? (float)bottomLeft : 0f);

        float scale = 1f;
        if (tl + tr > width && tl + tr > 0f)
        {
            scale = MathF.Min(scale, width / (tl + tr));
        }

        if (bl + br > width && bl + br > 0f)
        {
            scale = MathF.Min(scale, width / (bl + br));
        }

        if (tl + bl > height && tl + bl > 0f)
        {
            scale = MathF.Min(scale, height / (tl + bl));
        }

        if (tr + br > height && tr + br > 0f)
        {
            scale = MathF.Min(scale, height / (tr + br));
        }

        return (tl * scale, tr * scale, br * scale, bl * scale);
    }

    public GlassBlurCacheSignature ToCacheSignature(GlassTransparencyMode mode, bool isLight)
    {
        return new GlassBlurCacheSignature(
            CaptureRect,
            DeviceLeftQ: (int)MathF.Round(DeviceBounds.Left * 2f),
            DeviceTopQ: (int)MathF.Round(DeviceBounds.Top * 2f),
            DeviceWidthQ: (int)MathF.Round(DeviceBounds.Width * 2f),
            DeviceHeightQ: (int)MathF.Round(DeviceBounds.Height * 2f),
            DownsampleWidth,
            DownsampleHeight,
            SigmaQ: (int)MathF.Round(ScaledSigma * 20f),
            mode,
            isLight);
    }
}

internal readonly record struct GlassBlurCacheSignature(
    SKRectI CaptureRect,
    int DeviceLeftQ,
    int DeviceTopQ,
    int DeviceWidthQ,
    int DeviceHeightQ,
    int DownsampleWidth,
    int DownsampleHeight,
    int SigmaQ,
    GlassTransparencyMode Mode,
    bool IsLight);

/// <summary>
/// Pure <see cref="TimeProvider"/>-driven cadence gate that decouples backdrop re-blurring (~30Hz)
/// from 60fps/120fps video presentation while bypassing immediately on geometry, mode, or HUD show changes.
/// </summary>
internal sealed class GlassBlurCadenceGate
{
    public static readonly TimeSpan DefaultMinRefreshInterval = TimeSpan.FromMilliseconds(30);

    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _minRefreshInterval;

    private bool _hasLastRefresh;
    private long _lastRefreshTimestamp;
    private GlassBlurCacheSignature _lastSignature;

    public GlassBlurCadenceGate(
        TimeProvider? timeProvider = null,
        TimeSpan? minRefreshInterval = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _minRefreshInterval = minRefreshInterval ?? DefaultMinRefreshInterval;
    }

    public bool ShouldRefresh(
        in GlassBlurCacheSignature signature,
        bool hasCachedBackdrop,
        bool isFullIslandClipped,
        bool forceRefresh)
    {
        if (!hasCachedBackdrop)
        {
            return true;
        }

        if (!isFullIslandClipped)
        {
            return false;
        }

        if (forceRefresh || !_hasLastRefresh || _lastSignature != signature)
        {
            return true;
        }

        TimeSpan elapsed = _timeProvider.GetElapsedTime(_lastRefreshTimestamp);
        return elapsed >= _minRefreshInterval;
    }

    public void RecordRefresh(in GlassBlurCacheSignature signature)
    {
        _lastRefreshTimestamp = _timeProvider.GetTimestamp();
        _lastSignature = signature;
        _hasLastRefresh = true;
    }

    public void Reset()
    {
        _hasLastRefresh = false;
        _lastRefreshTimestamp = 0;
        _lastSignature = default;
    }
}
