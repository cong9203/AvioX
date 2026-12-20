using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AvioX.App.DesignSystem.Controls;

public sealed partial class AvioVolumeSlider : Control
{
    private const double HorizontalPadding = 5.0;

    private bool _isHovering;
    private bool _isDragging;
    private double _dragValue;

    static AvioVolumeSlider()
    {
        AffectsRender<AvioVolumeSlider>(ValueProperty, MaximumProperty);
    }

    public AvioVolumeSlider()
    {
        Width = 84;
        Height = 24;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    [GeneratedStyledProperty(DefaultValue = 100.0)]
    public partial double Value { get; set; }

    [GeneratedStyledProperty(DefaultValue = 100.0)]
    public partial double Maximum { get; set; }

    public bool IsDragging => _isDragging;

    public event EventHandler<double>? VolumeChanged;

    public event EventHandler<bool>? DragStateChanged;

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= HorizontalPadding * 2 || height <= 0)
        {
            return;
        }

        double trackLeft = HorizontalPadding;
        double trackWidth = width - (HorizontalPadding * 2);
        bool active = _isHovering || _isDragging;
        double trackHeight = active ? 5.0 : 3.5;
        double trackTop = (height - trackHeight) / 2.0;
        double radius = trackHeight / 2.0;

        IBrush trackBrush = ResolveBrush("SliderTrackBrush", new SolidColorBrush(Color.Parse("#38FFFFFF")));
        IBrush fillBrush = ResolveBrush("SliderFillBrush", Brushes.White);

        Rect trackRect = new(trackLeft, trackTop, trackWidth, trackHeight);
        context.DrawRectangle(trackBrush, null, trackRect, radius, radius);

        double max = Maximum > 0 ? Maximum : 100.0;
        double current = _isDragging ? _dragValue : Value;
        double fraction = Math.Clamp(current / max, 0.0, 1.0);
        double fillWidth = trackWidth * fraction;

        if (fillWidth > 0.5)
        {
            Rect fillRect = new(trackLeft, trackTop, fillWidth, trackHeight);
            context.DrawRectangle(fillBrush, null, fillRect, radius, radius);
        }

        double thumbRadius = active ? 5.5 : 4.5;
        Point thumbCenter = new(trackLeft + fillWidth, height / 2.0);
        context.DrawEllipse(fillBrush, null, thumbCenter, thumbRadius, thumbRadius);
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _isHovering = true;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _isHovering = false;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Pointer.Capture(this);
        SetDragging(true);
        UpdateFromPointer(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_isDragging)
        {
            UpdateFromPointer(e.GetPosition(this).X);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isDragging)
        {
            return;
        }

        UpdateFromPointer(e.GetPosition(this).X);
        e.Pointer.Capture(null);
        SetDragging(false);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_isDragging)
        {
            SetDragging(false);
            InvalidateVisual();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        double delta = e.Delta.Y > 0 ? 5.0 : -5.0;
        double max = Maximum > 0 ? Maximum : 100.0;
        double next = Math.Clamp(Value + delta, 0.0, max);
        VolumeChanged?.Invoke(this, next);
        e.Handled = true;
    }

    private void UpdateFromPointer(double x)
    {
        double trackWidth = Bounds.Width - (HorizontalPadding * 2);
        if (trackWidth <= 0)
        {
            return;
        }

        double max = Maximum > 0 ? Maximum : 100.0;
        double fraction = Math.Clamp((x - HorizontalPadding) / trackWidth, 0.0, 1.0);
        double next = Math.Round(fraction * max);
        _dragValue = next;
        VolumeChanged?.Invoke(this, next);
        InvalidateVisual();
    }

    private void SetDragging(bool dragging)
    {
        if (_isDragging == dragging)
        {
            return;
        }

        _isDragging = dragging;
        DragStateChanged?.Invoke(this, dragging);
    }

    private IBrush ResolveBrush(string key, IBrush fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out object? resource) && resource is IBrush brush)
        {
            return brush;
        }

        return fallback;
    }
}
