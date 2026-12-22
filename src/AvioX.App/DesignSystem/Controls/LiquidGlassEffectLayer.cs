using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using SkiaSharp;

namespace AvioX.App.DesignSystem.Controls;

/// <summary>
/// Zero-per-frame-allocation Skia backdrop vibrancy, brightness lift, optical edge-refraction (SkSL),
/// and inner-lens rim layer rendered when Live Blur is active on a GlassSurface.
/// </summary>
public sealed partial class LiquidGlassEffectLayer : Control
{
    private const string EdgeRefractionSksl = """
        uniform float2 uSize;
        uniform float uRadius;

        float sdRoundBox(float2 p, float2 b, float r) {
            float2 q = abs(p) - b + float2(r);
            return length(max(q, float2(0.0))) + min(max(q.x, q.y), 0.0) - r;
        }

        half4 main(float2 fragCoord) {
            float2 halfSize = max(0.5 * uSize, float2(1.0));
            float r = min(uRadius, min(halfSize.x, halfSize.y));
            float2 p = fragCoord - halfSize;

            float d = sdRoundBox(p, halfSize, r);

            float band = min(14.0, min(halfSize.x, halfSize.y) * 0.65);
            float edgeT = clamp(1.0 + d / max(band, 1.0), 0.0, 1.0);
            float lensFactor = edgeT * edgeT * edgeT;

            float eps = 0.75;
            float dx = sdRoundBox(p + float2(eps, 0.0), halfSize, r) - sdRoundBox(p - float2(eps, 0.0), halfSize, r);
            float dy = sdRoundBox(p + float2(0.0, eps), halfSize, r) - sdRoundBox(p - float2(0.0, eps), halfSize, r);
            float2 grad = float2(dx, dy);
            float gradLen = length(grad);
            float2 outwardNormal = gradLen > 0.0001 ? (grad / gradLen) : float2(0.0);

            // Encode strictly INWARD displacement in R/G around 0.5 neutral for SKImageFilter.CreateDisplacementMapEffect.
            // Pixels near the border sample strictly inward toward the pill interior, preventing transparent/black bleed.
            float rx = clamp(0.5 - outwardNormal.x * lensFactor * 0.5, 0.0, 1.0);
            float gy = clamp(0.5 - outwardNormal.y * lensFactor * 0.5, 0.0, 1.0);
            return half4(rx, gy, 0.5, 1.0);
        }
        """;

    private static readonly SKRuntimeEffect? CompiledEdgeRefractionEffect = TryCompileEdgeRefractionEffect();

    private readonly CachedFilterState _filterCache = new();

    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool IsEffectActive { get; set; }

    [GeneratedStyledProperty]
    public partial CornerRadius CornerRadius { get; set; }

    public LiquidGlassEffectLayer()
    {
        IsHitTestVisible = false;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _filterCache.DisposeAll();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsEffectActiveProperty ||
            change.Property == CornerRadiusProperty ||
            change.Property == BoundsProperty)
        {
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        if (!IsEffectActive || Bounds.Width <= 1.0 || Bounds.Height <= 1.0)
        {
            return;
        }

        bool isLight = ActualThemeVariant == ThemeVariant.Light;
        context.Custom(new LiquidGlassDrawOperation(
            new Rect(Bounds.Size),
            CornerRadius,
            isLight,
            _filterCache));
    }

    private static SKRuntimeEffect? TryCompileEdgeRefractionEffect()
    {
        try
        {
            return SKRuntimeEffect.CreateShader(EdgeRefractionSksl, out _);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsIdentityColorMatrix(float saturation, float brightness)
    {
        return MathF.Abs(saturation - 1.0f) < 0.0005f && MathF.Abs(brightness) < 0.0005f;
    }

    private static SKImageFilter? CreateVibrancyBrightnessFilter(float saturation, float brightness)
    {
        if (IsIdentityColorMatrix(saturation, brightness))
        {
            return null;
        }

        const float lumR = 0.2126f;
        const float lumG = 0.7152f;
        const float lumB = 0.0722f;

        float invSat = 1.0f - saturation;
        float r = invSat * lumR;
        float g = invSat * lumG;
        float b = invSat * lumB;

        const float contrast = 1.03f;
        float offset = ((1.0f - contrast) * 0.5f) + brightness;

        float[] matrix =
        [
            (r + saturation) * contrast, g * contrast, b * contrast, 0f, offset,
            r * contrast, (g + saturation) * contrast, b * contrast, 0f, offset,
            r * contrast, g * contrast, (b + saturation) * contrast, 0f, offset,
            0f, 0f, 0f, 1f, 0f
        ];

        using SKColorFilter colorFilter = SKColorFilter.CreateColorMatrix(matrix);
        return SKImageFilter.CreateColorFilter(colorFilter);
    }

    private static SKPaint CreateRimPaint(SKColor color, float strokeWidth)
    {
        return new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            Color = color,
            StrokeWidth = strokeWidth,
            IsAntialias = true
        };
    }

    private readonly record struct FilterCacheKey(
        int WidthQ,
        int HeightQ,
        int RadiusQ,
        bool IsLight);

    private sealed class CachedFilterState
    {
        private readonly Lock _lock = new();
        private FilterCacheKey _key;
        private bool _hasKey;
        private SKImageFilter? _backdropFilter;
        private SKImageFilter? _vibrancyFallbackFilter;
        private SKPaint? _topRimPaint;
        private SKPaint? _bottomRimPaint;
        private bool _shaderFailed;

        public bool TryRenderWithCachedResources(
            SKCanvas canvas,
            SKRect localRect,
            float localRadius,
            bool isLight)
        {
            FilterCacheKey nextKey = new(
                (int)MathF.Round(localRect.Width * 2f),
                (int)MathF.Round(localRect.Height * 2f),
                (int)MathF.Round(localRadius * 2f),
                isLight);

            GlassSurfacePreset preset = GlassSurfaceTokens.GetPreset(isLight, isBlurEnabled: true);

            lock (_lock)
            {
                if (!_hasKey || _key != nextKey)
                {
                    RebuildLocked(nextKey, localRect, localRadius, isLight, preset);
                }

                SKImageFilter? activeFilter = _backdropFilter ?? _vibrancyFallbackFilter;
                float width = localRect.Width;
                float height = localRect.Height;
                using SKRoundRect roundRect = new(localRect, localRadius, localRadius);

                canvas.Save();
                try
                {
                    canvas.ClipRoundRect(roundRect, SKClipOperation.Intersect, antialias: true);

                    if (activeFilter is not null)
                    {
                        try
                        {
                            SKCanvasSaveLayerRec saveLayerRec = new()
                            {
                                Backdrop = activeFilter
                            };

                            canvas.SaveLayer(saveLayerRec);
                            try
                            {
                                // Backdrop vibrancy, lift, and edge refraction composite on Restore().
                            }
                            finally
                            {
                                canvas.Restore();
                            }
                        }
                        catch
                        {
                            // If the runtime shader backdrop filter fails on a specific GPU/driver (e.g. ANGLE),
                            // permanently fall back to the vibrancy/brightness matrix filter (if non-identity).
                            if (!_shaderFailed && !ReferenceEquals(activeFilter, _vibrancyFallbackFilter))
                            {
                                _shaderFailed = true;
                                _backdropFilter?.Dispose();
                                _backdropFilter = null;

                                if (_vibrancyFallbackFilter is not null)
                                {
                                    SKCanvasSaveLayerRec fallbackRec = new()
                                    {
                                        Backdrop = _vibrancyFallbackFilter
                                    };

                                    canvas.SaveLayer(fallbackRec);
                                    try
                                    {
                                    }
                                    finally
                                    {
                                        canvas.Restore();
                                    }
                                }
                            }
                        }
                    }

                    // Curved-lens inner specular rims (top highlight + subtle bottom caustic bounce).
                    if (preset.RimLightIntensity > 0.005 && _topRimPaint is not null && _bottomRimPaint is not null)
                    {
                        SKRect rimRect = new(0.75f, 0.75f, width - 0.75f, height - 0.75f);
                        float insetRadius = MathF.Max(0f, localRadius - 0.75f);

                        canvas.Save();
                        try
                        {
                            canvas.ClipRect(new SKRect(0f, 0f, width, height * 0.48f));
                            canvas.DrawRoundRect(rimRect, insetRadius, insetRadius, _topRimPaint);
                        }
                        finally
                        {
                            canvas.Restore();
                        }

                        canvas.Save();
                        try
                        {
                            canvas.ClipRect(new SKRect(0f, height * 0.62f, width, height));
                            canvas.DrawRoundRect(rimRect, insetRadius, insetRadius, _bottomRimPaint);
                        }
                        finally
                        {
                            canvas.Restore();
                        }
                    }
                }
                finally
                {
                    canvas.Restore();
                }

                return true;
            }
        }

        private void RebuildLocked(
            FilterCacheKey nextKey,
            SKRect localRect,
            float localRadius,
            bool isLight,
            GlassSurfacePreset preset)
        {
            DisposeLocked();

            SKImageFilter? vibrancy = CreateVibrancyBrightnessFilter(
                (float)preset.Vibrancy,
                (float)preset.BackdropBrightness);
            _vibrancyFallbackFilter = vibrancy;

            if (!_shaderFailed && CompiledEdgeRefractionEffect is not null && preset.EdgeRefraction > 0.005)
            {
                try
                {
                    SKRuntimeEffectUniforms uniforms = new(CompiledEdgeRefractionEffect)
                    {
                        ["uSize"] = new[] { localRect.Width, localRect.Height },
                        ["uRadius"] = localRadius
                    };

                    using SKShader? displacementShader = CompiledEdgeRefractionEffect.ToShader(uniforms);
                    if (displacementShader is not null)
                    {
                        using SKImageFilter displacementMap = SKImageFilter.CreateShader(displacementShader, dither: false, localRect);

                        // Scale = 2 * maxInwardDisp * refraction so R/G in [0..1] (centered at 0.5) displaces strictly inward.
                        float maxInwardDisp = MathF.Min(localRadius * 0.42f, 8.5f);
                        float scale = maxInwardDisp * 2.0f * (float)Math.Clamp(preset.EdgeRefraction, 0.0, 1.0);

                        _backdropFilter = SKImageFilter.CreateDisplacementMapEffect(
                            SKColorChannel.R,
                            SKColorChannel.G,
                            scale,
                            displacementMap,
                            vibrancy,
                            localRect);
                    }
                }
                catch
                {
                    _shaderFailed = true;
                    _backdropFilter = null;
                }
            }

            float rim = (float)Math.Clamp(preset.RimLightIntensity, 0.0, 1.0);
            byte topAlpha = (byte)Math.Clamp(MathF.Round((isLight ? 235f : 140f) * rim), 0f, 255f);
            byte bottomAlpha = (byte)Math.Clamp(MathF.Round((isLight ? 120f : 64f) * rim), 0f, 255f);

            _topRimPaint = CreateRimPaint(new SKColor(255, 255, 255, topAlpha), isLight ? 1.35f : 1.25f);
            _bottomRimPaint = CreateRimPaint(new SKColor(255, 255, 255, bottomAlpha), 1.0f);

            _key = nextKey;
            _hasKey = true;
        }

        public void DisposeAll()
        {
            lock (_lock)
            {
                DisposeLocked();
                _hasKey = false;
            }
        }

        private void DisposeLocked()
        {
            _backdropFilter?.Dispose();
            _backdropFilter = null;
            _vibrancyFallbackFilter?.Dispose();
            _vibrancyFallbackFilter = null;
            _topRimPaint?.Dispose();
            _topRimPaint = null;
            _bottomRimPaint?.Dispose();
            _bottomRimPaint = null;
        }
    }

    private sealed class LiquidGlassDrawOperation(
        Rect bounds,
        CornerRadius cornerRadius,
        bool isLight,
        CachedFilterState filterCache) : ICustomDrawOperation
    {
        private readonly CornerRadius _cornerRadius = cornerRadius;
        private readonly bool _isLight = isLight;
        private readonly CachedFilterState _filterCache = filterCache;

        public Rect Bounds => bounds;

        public void Dispose()
        {
        }

        public bool HitTest(Point p) => false;

        public bool Equals(ICustomDrawOperation? other)
        {
            return other is LiquidGlassDrawOperation op &&
                   op.Bounds.Equals(Bounds) &&
                   op._cornerRadius.Equals(_cornerRadius) &&
                   op._isLight == _isLight;
        }

        public void Render(ImmediateDrawingContext context)
        {
            ISkiaSharpApiLeaseFeature? leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                return;
            }

            try
            {
                using ISkiaSharpApiLease lease = leaseFeature.Lease();
                SKCanvas canvas = lease.SkCanvas;
                if (canvas is null)
                {
                    return;
                }

                float width = (float)Bounds.Width;
                float height = (float)Bounds.Height;
                float maxRadius = MathF.Min(width, height) * 0.5f;
                float radius = MathF.Min((float)Math.Max(
                    Math.Max(_cornerRadius.TopLeft, _cornerRadius.TopRight),
                    Math.Max(_cornerRadius.BottomLeft, _cornerRadius.BottomRight)), maxRadius);

                SKRect localRect = new(0f, 0f, width, height);
                _ = _filterCache.TryRenderWithCachedResources(
                    canvas,
                    localRect,
                    radius,
                    _isLight);
            }
            catch
            {
                // Graceful fallback if GPU/driver lacks SaveLayer backdrop filter support.
            }
        }
    }
}
