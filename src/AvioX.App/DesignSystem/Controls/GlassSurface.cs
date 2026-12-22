using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace AvioX.App.DesignSystem.Controls;

[PseudoClasses(":blur-enabled")]
public partial class GlassSurface : ContentControl
{
    private Border? _backdropLayer;
    private LiquidGlassEffectLayer? _liquidEffectLayer;

    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsBlurEnabled { get; set; }

    [GeneratedStyledProperty(DefaultValue = GlassSurfaceTokens.DarkBlurRadius)]
    public partial double BlurRadius { get; set; }

    public GlassSurface()
    {
        ActualThemeVariantChanged += (_, _) => _liquidEffectLayer?.InvalidateVisual();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_backdropLayer is not null)
        {
            _backdropLayer.BackdropEffect = null;
        }

        base.OnApplyTemplate(e);
        _backdropLayer = e.NameScope.Find<Border>("PART_BackdropLayer");
        _liquidEffectLayer = e.NameScope.Find<LiquidGlassEffectLayer>("PART_LiquidEffectLayer");
        UpdateBackdropEffect();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateBackdropEffect();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_backdropLayer is not null)
        {
            _backdropLayer.BackdropEffect = null;
        }

        if (_liquidEffectLayer is not null)
        {
            _liquidEffectLayer.IsEffectActive = false;
        }

        BackdropEffect = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsBlurEnabledProperty ||
            change.Property == BlurRadiusProperty ||
            change.Property == IsVisibleProperty ||
            change.Property == OpacityProperty)
        {
            UpdateBackdropEffect();
        }
    }

    private void UpdateBackdropEffect()
    {
        double effectiveRadius = BlurRadius;
        bool shouldBlur = IsBlurEnabled && IsVisible && Opacity > 0.0 && effectiveRadius > 0.0;
        PseudoClasses.Set(":blur-enabled", shouldBlur);

        if (_liquidEffectLayer is not null)
        {
            _liquidEffectLayer.IsEffectActive = shouldBlur;
        }

        if (_backdropLayer is null)
        {
            return;
        }

        if (shouldBlur)
        {
            if (_backdropLayer.BackdropEffect is BlurEffect existing &&
                Math.Abs(existing.Radius - effectiveRadius) < 0.01)
            {
                return;
            }

            _backdropLayer.BackdropEffect = new BlurEffect { Radius = effectiveRadius };
        }
        else if (_backdropLayer.BackdropEffect is not null)
        {
            _backdropLayer.BackdropEffect = null;
        }
    }
}
