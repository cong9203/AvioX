using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AvioX.App.DesignSystem.Controls;

/// <summary>
/// Lightweight, zero-dependency vector icon control rendering official Phosphor Icons (Bold &amp; Fill, 256x256)
/// with exact uniform viewBox scaling and automatic Foreground inheritance.
/// </summary>
public sealed partial class AvioIcon : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<AvioIcon>();

    static AvioIcon()
    {
        AffectsRender<AvioIcon>(KindProperty, ForegroundProperty);
    }

    public AvioIcon()
    {
        Width = 18;
        Height = 18;
        IsHitTestVisible = false;
    }

    [GeneratedStyledProperty(DefaultValue = AvioIconKind.Play)]
    public partial AvioIconKind Kind { get; set; }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        IBrush? foreground = Foreground;
        if (foreground is null || Bounds.Width <= 0.0 || Bounds.Height <= 0.0)
        {
            return;
        }

        StreamGeometry geometry = PhosphorIconPaths.GetGeometry(Kind);

        double scale = Math.Min(Bounds.Width, Bounds.Height) / PhosphorIconPaths.ViewBoxSize;
        double offsetX = (Bounds.Width - (PhosphorIconPaths.ViewBoxSize * scale)) / 2.0;
        double offsetY = (Bounds.Height - (PhosphorIconPaths.ViewBoxSize * scale)) / 2.0;

        Matrix transform = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY);
        using (context.PushTransform(transform))
        {
            context.DrawGeometry(foreground, null, geometry);
        }
    }
}
