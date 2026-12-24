using System.Diagnostics;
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
using LiquidGlassAvaloniaUI;

namespace AvioX.App.DesignSystem.Controls;

[PseudoClasses(":blur-enabled")]
public partial class GlassSurface : ContentControl
{
    internal const double DefaultCornerSmoothing = 0.0;
    internal const double DarkRefractionDistance = 0.050;
    internal const double LightRefractionDistance = 0.050;
    internal const double DarkIndexOfRefraction = 1.32;
    internal const double LightIndexOfRefraction = 1.40;
    internal const double DefaultDispersion = 5.0;

    private static readonly Color FinalDarkTint = Color.Parse("#8018181C");
    private static readonly Color FinalLightTint = Color.Parse("#40F8F8FC");
    private static readonly bool s_glassDiagnosticsEnabled =
        string.Equals(Environment.GetEnvironmentVariable("AVIOX_GLASS_DIAG"), "1", StringComparison.Ordinal);

    private static GlassTransparencyMode s_globalTransparencyMode = GlassTransparencyMode.Default;
    private static bool s_deferLiquidGlassForStartup;
    private static int s_angleCacheHooked;
    private static long s_lastDiagReportTickMs;

    private Panel? _liquidBackdropHost;
    private LiquidGlassSurface? _liquidGlassBackdrop;
    private GlassTransparencyMode? _appliedTransparencyMode;
    private ThemeVariant? _appliedThemeVariant;
    private CornerRadius? _appliedCornerRadius;

    public static event EventHandler? GlobalTransparencyModeChanged;

    public static GlassTransparencyMode GlobalTransparencyMode => s_globalTransparencyMode;

    internal static bool IsStartupGlassDeferred => s_deferLiquidGlassForStartup;

    /// <summary>
    /// Temporarily defers mounting <see cref="LiquidGlassSurface"/> during cold startup so the
    /// initial window frame paints and uncloaks immediately before ANGLE compiles the SkSL blur shader.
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

    /// <summary>
    /// When true, this surface keeps its Monochrome Cinema border, shadow, and solid-mode fallback
    /// while delegating live optical glass rendering to a parent shared <see cref="LiquidGlassContainer"/>.
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool UseExternalBackdrop { get; set; }

    public GlassSurface()
    {
        ActualThemeVariantChanged += (_, _) => UpdateBackdropEffect();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Volatile.Read(ref s_angleCacheHooked) == 0)
        {
            context.Custom(AngleCacheHookDrawOp.Instance);
        }

        if (s_glassDiagnosticsEnabled)
        {
            ReportDiagnosticsIfDue();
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
            change.Property == IsVisibleProperty ||
            change.Property == UseExternalBackdropProperty)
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

        if (!shouldRenderGlass || UseExternalBackdrop)
        {
            DetachLiquidBackdrop();
            return;
        }

        bool createdNew = false;
        if (_liquidGlassBackdrop is null)
        {
            _liquidGlassBackdrop = CreateLiquidGlassBackdrop();
            createdNew = true;
        }

        bool paramsChanged = createdNew ||
                             _appliedTransparencyMode != mode ||
                             _appliedThemeVariant != ActualThemeVariant ||
                             _appliedCornerRadius != CornerRadius;

        if (paramsChanged)
        {
            ApplyMonochromeCinemaParameters(_liquidGlassBackdrop, mode);
            _appliedTransparencyMode = mode;
            _appliedThemeVariant = ActualThemeVariant;
            _appliedCornerRadius = CornerRadius;
        }

        if (!_liquidBackdropHost.Children.Contains(_liquidGlassBackdrop))
        {
            _liquidBackdropHost.Children.Add(_liquidGlassBackdrop);
            paramsChanged = true;
        }

        if (paramsChanged)
        {
            _liquidGlassBackdrop.InvalidateVisual();
            _liquidBackdropHost.InvalidateVisual();
            InvalidateVisual();
        }
    }

    private void DetachLiquidBackdrop()
    {
        if (_liquidBackdropHost is not null && _liquidGlassBackdrop is not null)
        {
            _liquidBackdropHost.Children.Remove(_liquidGlassBackdrop);
        }

        // LiquidGlassSurface.OnDetachedFromVisualTree permanently disposes its internal
        // LiquidGlassBlurEngine (_disposed = true). Discard the detached instance so
        // re-attaching creates a fresh LiquidGlassSurface with an active blur engine.
        _liquidGlassBackdrop = null;
        _appliedTransparencyMode = null;
        _appliedThemeVariant = null;
        _appliedCornerRadius = null;
    }

    private static LiquidGlassSurface CreateLiquidGlassBackdrop()
    {
        return new LiquidGlassSurface
        {
            IsHitTestVisible = false,
            IsInteractive = false,
            CornerSmoothing = DefaultCornerSmoothing,
            BlurEdge = true,
            GlareAngle = -45.0,
            ShadowIntensity = 0.0
        };
    }

    private void ApplyMonochromeCinemaParameters(LiquidGlassSurface surface, GlassTransparencyMode mode)
    {
        surface.CornerRadius = CornerRadius;
        surface.CornerSmoothing = DefaultCornerSmoothing;
        ApplyMonochromeCinemaParameters(surface, ActualThemeVariant, mode);
    }

    internal static void ApplyMonochromeCinemaParameters(
        LiquidGlassControlBase control,
        ThemeVariant themeVariant,
        GlassTransparencyMode mode)
    {
        bool isLight = themeVariant == ThemeVariant.Light;
        double effectiveBlurRadius = mode switch
        {
            GlassTransparencyMode.Clear => 0.0,
            GlassTransparencyMode.Frosted => 40.0,
            _ => isLight ? 12.0 : 8.0
        };

        control.BlurEdge = true;
        control.GlareAngle = -45.0;
        control.ShadowIntensity = 0.0;

        if (isLight)
        {
            if (control.Preset != LiquidGlassPreset.Subtle)
            {
                control.Preset = LiquidGlassPreset.Subtle;
            }

            control.BlurRadius = effectiveBlurRadius;
            control.IndexOfRefraction = LightIndexOfRefraction;
            control.Dispersion = DefaultDispersion;
            control.Tint = FinalLightTint;
            control.RefractionThickness = 7.0;
            control.RefractionDistance = LightRefractionDistance;
            control.FresnelIntensity = 0.10;
            control.GlareIntensity = 0.36;
            control.DarkEdgeIntensity = 0.36;
        }
        else
        {
            if (control.Preset != LiquidGlassPreset.Dark)
            {
                control.Preset = LiquidGlassPreset.Dark;
            }

            control.BlurRadius = effectiveBlurRadius;
            control.IndexOfRefraction = DarkIndexOfRefraction;
            control.Dispersion = DefaultDispersion;
            control.Tint = FinalDarkTint;
            control.RefractionThickness = 10.0;
            control.RefractionDistance = DarkRefractionDistance;
            control.FresnelIntensity = 0.30;
            control.GlareIntensity = 0.36;
            control.DarkEdgeIntensity = 0.26;
        }
    }

    private static void ReportDiagnosticsIfDue()
    {
        long now = Environment.TickCount64;
        long previous = Volatile.Read(ref s_lastDiagReportTickMs);
        if (now - previous < 1000 ||
            Interlocked.CompareExchange(ref s_lastDiagReportTickMs, now, previous) != previous)
        {
            return;
        }

        LiquidGlassDiagnosticsSnapshot snapshot = LiquidGlassDiagnostics.Snapshot;
        LiquidGlassDiagnostics.Reset();
        string message =
            $"[AvioX.GlassDiag] draws={snapshot.GlassDraws} gpuSnap={snapshot.GpuSnapshots} cpuSnap={snapshot.CpuSnapshots} " +
            $"blurBypass={snapshot.BlurBypassed} gauss={snapshot.BlurGaussianPasses} kawase={snapshot.BlurKawasePasses} " +
            $"lastMs(total={snapshot.LastTotalRenderMs:F2} snap={snapshot.LastSnapshotMs:F2} blur={snapshot.LastBlurMs:F2} comp={snapshot.LastCompositeMs:F2})";
        Debug.WriteLine(message);
        Console.Error.WriteLine(message);
    }
}
