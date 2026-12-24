using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using AvioX.App.Controls;
using AvioX.Core.Models;

namespace AvioX.App.DesignSystem.Controls;

[PseudoClasses(":blur-enabled")]
public partial class GlassSurface : ContentControl
{
    private static GlassTransparencyMode s_globalTransparencyMode = GlassTransparencyMode.Default;
    private static bool s_deferLiquidGlassForStartup;
    private static int s_angleCacheHooked;

    private Panel? _liquidBackdropHost;
    private GlassBackdropLayer? _backdropLayer;
    private GlassTransparencyMode? _appliedTransparencyMode;
    private ThemeVariant? _appliedThemeVariant;
    private CornerRadius? _appliedCornerRadius;

    public static event EventHandler? GlobalTransparencyModeChanged;

    public static GlassTransparencyMode GlobalTransparencyMode => s_globalTransparencyMode;

    /// <summary>
    /// Temporarily defers mounting the live glass backdrop during cold startup so the
    /// initial window frame paints and uncloaks immediately before ANGLE compiles GPU shaders.
    /// </summary>
    public static void SetStartupGlassDeferral(bool deferred)
    {
        if (s_deferLiquidGlassForStartup == deferred)
        {
            return;
        }

        s_deferLiquidGlassForStartup = deferred;
        GlobalTransparencyModeChanged?.Invoke(null, EventArgs.Empty);
    }

    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsBlurEnabled { get; set; }

    [GeneratedStyledProperty(DefaultValue = GlassSurfaceTokens.DarkBlurRadius)]
    public partial double BlurRadius { get; set; }

    public GlassSurface()
    {
        ActualThemeVariantChanged += (_, _) => UpdateBackdropEffect();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (s_globalTransparencyMode != GlassTransparencyMode.Off &&
            !s_deferLiquidGlassForStartup &&
            IsBlurEnabled &&
            Volatile.Read(ref s_angleCacheHooked) == 0)
        {
            context.Custom(AngleCacheHookDrawOp.Instance);
        }
    }

    private sealed class AngleCacheHookDrawOp : ICustomDrawOperation
    {
        public static readonly AngleCacheHookDrawOp Instance = new();

        public Rect Bounds => new(0, 0, 1, 1);

        public void Dispose()
        {
        }

        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

        public bool HitTest(Point p) => false;

        public void Render(ImmediateDrawingContext context)
        {
            if (Interlocked.Exchange(ref s_angleCacheHooked, 1) == 0)
            {
                ISkiaSharpApiLeaseFeature? leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if (leaseFeature is not null)
                {
                    using ISkiaSharpApiLease lease = leaseFeature.Lease();
                    _ = AngleShaderBlobCache.TryRegisterOnCurrentDisplay();
                }
                else
                {
                    _ = AngleShaderBlobCache.TryRegisterOnCurrentDisplay();
                }
            }
        }
    }

    public static void SetGlobalTransparencyMode(GlassTransparencyMode mode)
    {
        GlassTransparencyMode normalized = Enum.IsDefined(mode) ? mode : GlassTransparencyMode.Default;
        if (s_globalTransparencyMode == normalized)
        {
            return;
        }

        s_globalTransparencyMode = normalized;
        GlobalTransparencyModeChanged?.Invoke(null, EventArgs.Empty);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        DetachLiquidBackdrop();
        base.OnApplyTemplate(e);
        _liquidBackdropHost = e.NameScope.Find<Panel>("PART_LiquidBackdropHost");
        UpdateBackdropEffect();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        GlobalTransparencyModeChanged += OnGlobalTransparencyModeChanged;
        UpdateBackdropEffect();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        GlobalTransparencyModeChanged -= OnGlobalTransparencyModeChanged;
        DetachLiquidBackdrop();
        BackdropEffect = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsBlurEnabledProperty ||
            change.Property == BlurRadiusProperty ||
            change.Property == CornerRadiusProperty ||
            change.Property == IsVisibleProperty)
        {
            UpdateBackdropEffect();
        }
    }

    private void OnGlobalTransparencyModeChanged(object? sender, EventArgs e)
    {
        UpdateBackdropEffect();
    }

    private void UpdateBackdropEffect()
    {
        GlassTransparencyMode mode = s_globalTransparencyMode;
        bool shouldRenderGlass = !s_deferLiquidGlassForStartup &&
                                 IsBlurEnabled &&
                                 IsVisible &&
                                 mode != GlassTransparencyMode.Off;
        PseudoClasses.Set(":blur-enabled", shouldRenderGlass);

        if (_liquidBackdropHost is null)
        {
            return;
        }

        if (!shouldRenderGlass)
        {
            DetachLiquidBackdrop();
            return;
        }

        bool createdNew = false;
        if (_backdropLayer is null)
        {
            _backdropLayer = new GlassBackdropLayer();
            createdNew = true;
        }

        bool paramsChanged = createdNew ||
                             _appliedTransparencyMode != mode ||
                             _appliedThemeVariant != ActualThemeVariant ||
                             _appliedCornerRadius != CornerRadius;

        if (!_liquidBackdropHost.Children.Contains(_backdropLayer))
        {
            _liquidBackdropHost.Children.Add(_backdropLayer);
            paramsChanged = true;
        }

        if (paramsChanged)
        {
            bool isLight = ActualThemeVariant == ThemeVariant.Light;
            _backdropLayer.Configure(mode, isLight, CornerRadius, forceRefresh: true);
            _appliedTransparencyMode = mode;
            _appliedThemeVariant = ActualThemeVariant;
            _appliedCornerRadius = CornerRadius;
            _liquidBackdropHost.InvalidateVisual();
            InvalidateVisual();
        }
    }

    private void DetachLiquidBackdrop()
    {
        if (_liquidBackdropHost is not null && _backdropLayer is not null)
        {
            _liquidBackdropHost.Children.Remove(_backdropLayer);
        }

        // Removing the layer triggers OnDetachedFromVisualTree and releases its ref-counted
        // GPU surfaces deterministically on Avalonia's render thread.
        _backdropLayer = null;
        _appliedTransparencyMode = null;
        _appliedThemeVariant = null;
        _appliedCornerRadius = null;
    }
}
