using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Media;

namespace AvioX.App.DesignSystem.Controls;

[PseudoClasses(":blur-enabled")]
public partial class GlassSurface : ContentControl
{
    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool IsBlurEnabled { get; set; }

    [GeneratedStyledProperty(DefaultValue = 26.0)]
    public partial double BlurRadius { get; set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateBackdropEffect();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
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
        bool shouldBlur = IsBlurEnabled && IsVisible && Opacity > 0.0 && BlurRadius > 0.0;
        PseudoClasses.Set(":blur-enabled", shouldBlur);

        if (shouldBlur)
        {
            if (BackdropEffect is BlurEffect existing && Math.Abs(existing.Radius - BlurRadius) < 0.01)
            {
                return;
            }

            BackdropEffect = new BlurEffect { Radius = BlurRadius };
        }
        else if (BackdropEffect is not null)
        {
            BackdropEffect = null;
        }
    }
}
