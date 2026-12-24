using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using AvioX.Core.Models;
using SkiaSharp;

namespace AvioX.App.DesignSystem.Controls;

/// <summary>
/// High-performance, zero-per-frame-allocation Skia backdrop renderer for <see cref="GlassSurface"/>.
/// Captures only the padded island region, downsamples to 0.25x–0.33x on reusable GPU surfaces,
/// applies clamped Gaussian blur at a throttled ~30Hz cadence during 60fps video, and honors
/// <see cref="ISkiaSharpApiLease.CurrentOpacity"/> natively without requiring <c>SaveLayer</c>.
/// </summary>
internal sealed class GlassBackdropLayer : Control
{
    private GlassBackdropRenderState? _renderState;
    private GlassTransparencyMode _transparencyMode = GlassTransparencyMode.Default;
    private bool _isLightTheme;
    private CornerRadius _cornerRadius;

    public GlassBackdropLayer()
    {
        IsHitTestVisible = false;
    }

    public void Configure(
        GlassTransparencyMode transparencyMode,
        bool isLightTheme,
        CornerRadius cornerRadius,
        bool forceRefresh)
    {
        bool changed = _transparencyMode != transparencyMode ||
                       _isLightTheme != isLightTheme ||
                       _cornerRadius != cornerRadius;

        _transparencyMode = transparencyMode;
        _isLightTheme = isLightTheme;
        _cornerRadius = cornerRadius;

        if (forceRefresh || changed)
        {
            _renderState?.MarkForceRefresh();
            InvalidateVisual();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ReleaseRenderState();
        GlassBackdropRenderState state = new();
        state.MarkForceRefresh();
        _renderState = state;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ReleaseRenderState();
        base.OnDetachedFromVisualTree(e);
    }

    private void ReleaseRenderState()
    {
        GlassBackdropRenderState? state = Interlocked.Exchange(ref _renderState, null);
        state?.ReleaseOwnerRef();
    }

    public override void Render(DrawingContext context)
    {
        if (_transparencyMode == GlassTransparencyMode.Off ||
            Bounds.Width <= 0.5 ||
            Bounds.Height <= 0.5)
        {
            return;
        }

        GlassBackdropRenderState? state = _renderState;
        if (state is null || !state.TryAddDrawOpRef())
        {
            return;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        double renderScale = topLevel?.RenderScaling ?? 1.0;
        if (renderScale <= 0.0 || !double.IsFinite(renderScale))
        {
            renderScale = 1.0;
        }

        int surfaceWidth = topLevel is not null
            ? Math.Max(1, (int)Math.Ceiling(topLevel.ClientSize.Width * renderScale))
            : Math.Max(1, (int)Math.Ceiling(Bounds.Width * renderScale));
        int surfaceHeight = topLevel is not null
            ? Math.Max(1, (int)Math.Ceiling(topLevel.ClientSize.Height * renderScale))
            : Math.Max(1, (int)Math.Ceiling(Bounds.Height * renderScale));

        context.Custom(new GlassBackdropDrawOperation(
            new Rect(Bounds.Size),
            _transparencyMode,
            _isLightTheme,
            _cornerRadius,
            renderScale,
            surfaceWidth,
            surfaceHeight,
            state));
    }

    private sealed class GlassBackdropDrawOperation : ICustomDrawOperation
    {
        private readonly Rect _bounds;
        private readonly GlassTransparencyMode _transparencyMode;
        private readonly bool _isLightTheme;
        private readonly CornerRadius _cornerRadius;
        private readonly double _renderScale;
        private readonly int _surfaceWidth;
        private readonly int _surfaceHeight;
        private readonly GlassBackdropRenderState _state;
        private int _disposed;

        public GlassBackdropDrawOperation(
            Rect bounds,
            GlassTransparencyMode transparencyMode,
            bool isLightTheme,
            CornerRadius cornerRadius,
            double renderScale,
            int surfaceWidth,
            int surfaceHeight,
            GlassBackdropRenderState state)
        {
            _bounds = bounds;
            _transparencyMode = transparencyMode;
            _isLightTheme = isLightTheme;
            _cornerRadius = cornerRadius;
            _renderScale = renderScale;
            _surfaceWidth = surfaceWidth;
            _surfaceHeight = surfaceHeight;
            _state = state;
        }

        public Rect Bounds => _bounds;

        public bool HitTest(Point p) => false;

        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

        public void Render(ImmediateDrawingContext context)
        {
            if (Volatile.Read(ref _disposed) != 0 || _transparencyMode == GlassTransparencyMode.Off)
            {
                return;
            }

            ISkiaSharpApiLeaseFeature? leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                return;
            }

            using ISkiaSharpApiLease lease = leaseFeature.Lease();
            _state.RenderOnLease(
                lease,
                _bounds,
                _transparencyMode,
                _isLightTheme,
                _cornerRadius,
                _renderScale,
                _surfaceWidth,
                _surfaceHeight);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                // Always called on Avalonia's render thread when draw lists are swapped or torn down.
                _state.ReleaseDrawOpRef();
            }
        }
    }

    /// <summary>
    /// Ref-counted render-thread-safe Skia resource cache for a single <see cref="GlassBackdropLayer"/>.
    /// GPU surfaces are created and disposed strictly on the render thread owning <see cref="GRContext"/>.
    /// </summary>
    private sealed class GlassBackdropRenderState : IDisposable
    {
        private static readonly SKSamplingOptions LinearSampling = new(SKFilterMode.Linear, SKMipmapMode.None);
        private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest, SKMipmapMode.None);

        private readonly Lock _sync = new();
        private readonly GlassBlurCadenceGate _cadenceGate = new();
        private readonly SKPoint[] _cornerRadiiBuffer = new SKPoint[4];
        private readonly SKRoundRect _cachedRoundRect = new();
        private readonly SKRoundRect _cachedInnerRimRoundRect = new();

        private readonly SKPaint _downsamplePaint = new()
        {
            IsAntialias = false,
            BlendMode = SKBlendMode.Src
        };

        private readonly SKPaint _blurPaint = new()
        {
            IsAntialias = false,
            BlendMode = SKBlendMode.Src
        };

        private readonly SKPaint _compositePaint = new()
        {
            IsAntialias = true,
            BlendMode = SKBlendMode.SrcOver
        };

        private readonly SKPaint _tintPaint = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };

        private readonly SKPaint _sheenPaint = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };

        private readonly SKPaint _innerRimPaint = new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f
        };

        // Refcount starts at 1 for the owning GlassBackdropLayer on the UI thread.
        // Each live ICustomDrawOperation adds 1 and releases it on the render thread in Dispose().
        private int _refCount = 1;
        private int _forceRefreshPending = 1;
        private bool _disposed;

        private SKSurface? _downsampleSurface;
        private SKSurface? _blurSurface;
        private SKImage? _cachedBlurredImage;
        private SKRect _cachedSourceRect;
        private int _surfaceWidth;
        private int _surfaceHeight;
        private nint _surfaceGrContextHandle;
        private bool _surfaceUsesGpu;

        private SKImageFilter? _cachedBlurFilter;
        private int _cachedSigmaQ = -1;

        private SKShader? _sheenShader;
        private SKShader? _innerRimShader;
        private int _shaderHeightQ = -1;
        private GlassTransparencyMode _shaderMode;
        private bool _shaderIsLight;

        private int _roundRectWidthQ = -1;
        private int _roundRectHeightQ = -1;
        private CornerRadius _roundRectCorners;

        public void MarkForceRefresh()
        {
            Interlocked.Exchange(ref _forceRefreshPending, 1);
        }

        public bool TryAddDrawOpRef()
        {
            while (true)
            {
                int current = Volatile.Read(ref _refCount);
                if (current <= 0)
                {
                    return false;
                }

                if (Interlocked.CompareExchange(ref _refCount, current + 1, current) == current)
                {
                    return true;
                }
            }
        }

        public void ReleaseOwnerRef()
        {
            if (Interlocked.Decrement(ref _refCount) == 0)
            {
                Dispose();
            }
        }

        public void ReleaseDrawOpRef()
        {
            if (Interlocked.Decrement(ref _refCount) == 0)
            {
                Dispose();
            }
        }

        public void Dispose()
        {
            DisposeAllResources();
        }

        public void RenderOnLease(
            ISkiaSharpApiLease lease,
            Rect bounds,
            GlassTransparencyMode mode,
            bool isLight,
            CornerRadius cornerRadius,
            double fallbackRenderScale,
            int surfaceWidth,
            int surfaceHeight)
        {
            byte opacityAlpha = (byte)Math.Clamp(Math.Round(lease.CurrentOpacity * 255.0), 0.0, 255.0);
            if (opacityAlpha == 0)
            {
                return;
            }

            GlassBackdropProfile profile = GlassBackdropProfile.Resolve(mode, isLight);
            if (!profile.IsEnabled)
            {
                return;
            }

            float width = (float)bounds.Width;
            float height = (float)bounds.Height;
            if (width <= 0.5f || height <= 0.5f)
            {
                return;
            }

            SKRect localRect = new(0f, 0f, width, height);
            SKCanvas canvas = lease.SkCanvas;

            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                UpdateCachedRoundRects(localRect, cornerRadius);
                UpdateCachedShaders(height, mode, isLight, profile);

                bool hasBlurredBackdrop = false;
                if (profile.RequiresBlur)
                {
                    hasBlurredBackdrop = TryPrepareBlurredBackdrop(
                        lease,
                        canvas,
                        localRect,
                        mode,
                        isLight,
                        profile,
                        fallbackRenderScale,
                        surfaceWidth,
                        surfaceHeight);
                }
                else
                {
                    // Clear mode requires zero snapshots and zero offscreen surfaces.
                    ReleaseBlurSurfacesLocked();
                }

                canvas.Save();
                try
                {
                    canvas.ClipRoundRect(_cachedRoundRect, SKClipOperation.Intersect, antialias: true);

                    if (hasBlurredBackdrop && _cachedBlurredImage is not null && !_cachedSourceRect.IsEmpty)
                    {
                        _compositePaint.Color = new SKColor(255, 255, 255, opacityAlpha);
                        canvas.DrawImage(
                            _cachedBlurredImage,
                            _cachedSourceRect,
                            localRect,
                            LinearSampling,
                            _compositePaint);
                    }

                    byte tintAlpha = (byte)Math.Clamp((profile.TintColor.Alpha * opacityAlpha + 127) / 255, 0, 255);
                    if (tintAlpha > 0)
                    {
                        _tintPaint.Color = profile.TintColor.WithAlpha(tintAlpha);
                        canvas.DrawRect(localRect, _tintPaint);
                    }

                    if (_sheenShader is not null)
                    {
                        _sheenPaint.Shader = _sheenShader;
                        _sheenPaint.Color = new SKColor(255, 255, 255, opacityAlpha);
                        canvas.DrawRect(localRect, _sheenPaint);
                    }

                    if (_innerRimShader is not null && width > 2f && height > 2f)
                    {
                        _innerRimPaint.Shader = _innerRimShader;
                        _innerRimPaint.Color = new SKColor(255, 255, 255, opacityAlpha);
                        canvas.DrawRoundRect(_cachedInnerRimRoundRect, _innerRimPaint);
                    }
                }
                finally
                {
                    canvas.Restore();
                }
            }
        }

        private bool TryPrepareBlurredBackdrop(
            ISkiaSharpApiLease lease,
            SKCanvas canvas,
            SKRect localRect,
            GlassTransparencyMode mode,
            bool isLight,
            in GlassBackdropProfile profile,
            double fallbackRenderScale,
            int surfaceWidth,
            int surfaceHeight)
        {
            SKSurface? hostSurface = lease.SkSurface;
            if (hostSurface is null)
            {
                return false;
            }

            // Safeguard #1: Always derive device bounds from the live TotalMatrix so sliding
            // drawers/pills and DPI changes align pixel-for-pixel every frame.
            SKMatrix totalMatrix = canvas.TotalMatrix;
            SKRect deviceBounds = totalMatrix.MapRect(localRect);

            double liveScaleX = MathF.Sqrt((totalMatrix.ScaleX * totalMatrix.ScaleX) + (totalMatrix.SkewY * totalMatrix.SkewY));
            double liveScaleY = MathF.Sqrt((totalMatrix.ScaleY * totalMatrix.ScaleY) + (totalMatrix.SkewX * totalMatrix.SkewX));
            double effectiveRenderScale = liveScaleX > 0.1 && liveScaleY > 0.1
                ? (liveScaleX + liveScaleY) * 0.5
                : fallbackRenderScale;

            GlassBlurGeometry geometry = GlassBlurGeometry.Compute(
                deviceBounds,
                surfaceWidth,
                surfaceHeight,
                profile.BlurRadiusDip,
                effectiveRenderScale,
                profile.DownsampleScale);

            if (!geometry.IsValid)
            {
                return _cachedBlurredImage is not null;
            }

            // Safeguard #2: Verify GRContext ownership before trusting any cached GPU image.
            GRContext? grContext = lease.GrContext;
            nint currentGrHandle = grContext?.Handle ?? nint.Zero;
            bool currentUsesGpu = grContext is not null;
            bool contextChanged = _downsampleSurface is not null &&
                                  (_surfaceUsesGpu != currentUsesGpu || _surfaceGrContextHandle != currentGrHandle);
            if (contextChanged)
            {
                ReleaseBlurSurfacesLocked();
            }

            bool isFullIslandClipped = geometry.IsFullIslandClipped(canvas.DeviceClipBounds);
            bool forceRefresh = Interlocked.Exchange(ref _forceRefreshPending, 0) != 0;
            GlassBlurCacheSignature signature = geometry.ToCacheSignature(mode, isLight);

            bool shouldRefresh = _cadenceGate.ShouldRefresh(
                signature,
                hasCachedBackdrop: _cachedBlurredImage is not null,
                isFullIslandClipped,
                forceRefresh);

            if (!shouldRefresh)
            {
                return _cachedBlurredImage is not null;
            }

            if (!EnsureOffscreenSurfacesLocked(grContext, geometry.DownsampleWidth, geometry.DownsampleHeight))
            {
                return false;
            }

            EnsureBlurFilterLocked(geometry.ScaledSigma);
            if (_cachedBlurFilter is null)
            {
                return false;
            }

            using SKImage? snapshot = hostSurface.Snapshot(geometry.CaptureRect);
            if (snapshot is null || snapshot.Width <= 0 || snapshot.Height <= 0)
            {
                return _cachedBlurredImage is not null;
            }

            // Safeguard #3: Release the previous blurred SKImage BEFORE drawing into _blurSurface
            // so Skia reuses the backing GPU texture in-place without copy-on-write reallocation.
            _cachedBlurredImage?.Dispose();
            _cachedBlurredImage = null;

            // Stage 1: Hardware bilinear downsample into reused _downsampleSurface (Src overwrite).
            SKCanvas downCanvas = _downsampleSurface!.Canvas;
            downCanvas.Clear(SKColors.Transparent);
            downCanvas.DrawImage(
                snapshot,
                new SKRect(0f, 0f, snapshot.Width, snapshot.Height),
                new SKRect(0f, 0f, geometry.DownsampleWidth, geometry.DownsampleHeight),
                LinearSampling,
                _downsamplePaint);

            // Stage 2: Clamped separable Gaussian blur at downsampled resolution into reused _blurSurface.
            using SKImage? downImage = _downsampleSurface.Snapshot();
            if (downImage is null)
            {
                return false;
            }

            SKCanvas blurCanvas = _blurSurface!.Canvas;
            blurCanvas.Clear(SKColors.Transparent);
            _blurPaint.ImageFilter = _cachedBlurFilter;
            blurCanvas.DrawImage(downImage, 0f, 0f, NearestSampling, _blurPaint);

            _cachedBlurredImage = _blurSurface.Snapshot();
            _cachedSourceRect = geometry.ComputeSourceRect(snapshot.Width, snapshot.Height);
            _cadenceGate.RecordRefresh(signature);
            return _cachedBlurredImage is not null;
        }

        private bool EnsureOffscreenSurfacesLocked(GRContext? grContext, int width, int height)
        {
            nint requestedGrHandle = grContext?.Handle ?? nint.Zero;
            bool requestedGpu = grContext is not null;

            if (_downsampleSurface is not null &&
                _blurSurface is not null &&
                _surfaceWidth == width &&
                _surfaceHeight == height &&
                _surfaceUsesGpu == requestedGpu &&
                _surfaceGrContextHandle == requestedGrHandle)
            {
                return true;
            }

            ReleaseBlurSurfacesLocked();

            SKImageInfo info = new(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
            if (grContext is not null)
            {
                SKSurface? gpuDown = SKSurface.Create(grContext, budgeted: true, info);
                SKSurface? gpuBlur = gpuDown is not null
                    ? SKSurface.Create(grContext, budgeted: true, info)
                    : null;

                if (gpuDown is not null && gpuBlur is not null)
                {
                    _downsampleSurface = gpuDown;
                    _blurSurface = gpuBlur;
                    _surfaceWidth = width;
                    _surfaceHeight = height;
                    _surfaceUsesGpu = true;
                    _surfaceGrContextHandle = grContext.Handle;
                    return true;
                }

                gpuDown?.Dispose();
                gpuBlur?.Dispose();
            }

            SKSurface? cpuDown = SKSurface.Create(info);
            SKSurface? cpuBlur = cpuDown is not null ? SKSurface.Create(info) : null;
            if (cpuDown is not null && cpuBlur is not null)
            {
                _downsampleSurface = cpuDown;
                _blurSurface = cpuBlur;
                _surfaceWidth = width;
                _surfaceHeight = height;
                _surfaceUsesGpu = false;
                _surfaceGrContextHandle = nint.Zero;
                return true;
            }

            cpuDown?.Dispose();
            cpuBlur?.Dispose();
            return false;
        }

        private void EnsureBlurFilterLocked(float scaledSigma)
        {
            int sigmaQ = (int)MathF.Round(scaledSigma * 20f);
            if (_cachedBlurFilter is not null && _cachedSigmaQ == sigmaQ)
            {
                return;
            }

            _cachedBlurFilter?.Dispose();
            _cachedBlurFilter = SKImageFilter.CreateBlur(scaledSigma, scaledSigma, SKShaderTileMode.Clamp);
            _cachedSigmaQ = sigmaQ;
        }

        private void UpdateCachedRoundRects(SKRect localRect, CornerRadius cornerRadius)
        {
            int widthQ = (int)MathF.Round(localRect.Width * 2f);
            int heightQ = (int)MathF.Round(localRect.Height * 2f);
            if (_roundRectWidthQ == widthQ &&
                _roundRectHeightQ == heightQ &&
                _roundRectCorners == cornerRadius)
            {
                return;
            }

            // Safeguard #4: CSS/Avalonia-compliant proportional corner normalization handles
            // both pill (999) and asymmetric corner radii cleanly with zero clipping distortion.
            (float tl, float tr, float br, float bl) = GlassBlurGeometry.NormalizeCornerRadii(
                localRect.Width,
                localRect.Height,
                cornerRadius.TopLeft,
                cornerRadius.TopRight,
                cornerRadius.BottomRight,
                cornerRadius.BottomLeft);

            _cornerRadiiBuffer[0] = new SKPoint(tl, tl);
            _cornerRadiiBuffer[1] = new SKPoint(tr, tr);
            _cornerRadiiBuffer[2] = new SKPoint(br, br);
            _cornerRadiiBuffer[3] = new SKPoint(bl, bl);
            _cachedRoundRect.SetRectRadii(localRect, _cornerRadiiBuffer);

            if (localRect.Width > 2f && localRect.Height > 2f)
            {
                SKRect insetRect = new(0.5f, 0.5f, localRect.Width - 0.5f, localRect.Height - 0.5f);
                (float itl, float itr, float ibr, float ibl) = GlassBlurGeometry.NormalizeCornerRadii(
                    insetRect.Width,
                    insetRect.Height,
                    MathF.Max(0f, tl - 0.5f),
                    MathF.Max(0f, tr - 0.5f),
                    MathF.Max(0f, br - 0.5f),
                    MathF.Max(0f, bl - 0.5f));
                _cornerRadiiBuffer[0] = new SKPoint(itl, itl);
                _cornerRadiiBuffer[1] = new SKPoint(itr, itr);
                _cornerRadiiBuffer[2] = new SKPoint(ibr, ibr);
                _cornerRadiiBuffer[3] = new SKPoint(ibl, ibl);
                _cachedInnerRimRoundRect.SetRectRadii(insetRect, _cornerRadiiBuffer);
            }

            _roundRectWidthQ = widthQ;
            _roundRectHeightQ = heightQ;
            _roundRectCorners = cornerRadius;
        }

        private void UpdateCachedShaders(
            float height,
            GlassTransparencyMode mode,
            bool isLight,
            in GlassBackdropProfile profile)
        {
            int heightQ = (int)MathF.Round(height * 2f);
            if (_sheenShader is not null &&
                _innerRimShader is not null &&
                _shaderHeightQ == heightQ &&
                _shaderMode == mode &&
                _shaderIsLight == isLight)
            {
                return;
            }

            _sheenShader?.Dispose();
            _innerRimShader?.Dispose();

            _sheenShader = SKShader.CreateLinearGradient(
                new SKPoint(0f, 0f),
                new SKPoint(0f, height),
                [profile.SheenTopColor, profile.SheenMidColor, SKColors.Transparent, profile.SheenBottomColor],
                [0f, 0.36f, 0.56f, 1f],
                SKShaderTileMode.Clamp);

            _innerRimShader = SKShader.CreateLinearGradient(
                new SKPoint(0f, 0f),
                new SKPoint(0f, height),
                [profile.InnerRimTopColor, SKColors.Transparent, profile.InnerRimBottomColor],
                [0f, 0.5f, 1f],
                SKShaderTileMode.Clamp);

            _shaderHeightQ = heightQ;
            _shaderMode = mode;
            _shaderIsLight = isLight;
        }

        private void ReleaseBlurSurfacesLocked()
        {
            _cachedBlurredImage?.Dispose();
            _cachedBlurredImage = null;
            _cachedSourceRect = SKRect.Empty;

            _blurSurface?.Dispose();
            _blurSurface = null;

            _downsampleSurface?.Dispose();
            _downsampleSurface = null;

            _surfaceWidth = 0;
            _surfaceHeight = 0;
            _surfaceGrContextHandle = nint.Zero;
            _surfaceUsesGpu = false;
            _cadenceGate.Reset();
        }

        private void DisposeAllResources()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                ReleaseBlurSurfacesLocked();

                _cachedBlurFilter?.Dispose();
                _cachedBlurFilter = null;

                _sheenShader?.Dispose();
                _sheenShader = null;

                _innerRimShader?.Dispose();
                _innerRimShader = null;

                _downsamplePaint.Dispose();
                _blurPaint.Dispose();
                _compositePaint.Dispose();
                _tintPaint.Dispose();
                _sheenPaint.Dispose();
                _innerRimPaint.Dispose();
                _cachedRoundRect.Dispose();
                _cachedInnerRimRoundRect.Dispose();
            }
        }
    }
}
