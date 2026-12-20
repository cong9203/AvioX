using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvioX.Core.Formatting;
using AvioX.Core.Models;

namespace AvioX.App.DesignSystem.Controls;

public sealed partial class AvioSeekSlider : Control
{
    private const double HorizontalPadding = 6.0;
    private const double DragSeekThrottleMs = 33.0;

    private bool _isHovering;
    private bool _isDragging;
    private double _dragSeconds;
    private double _hoverSeconds;
    private double _hoverX;
    private long _lastDragSeekTimestamp;

    static AvioSeekSlider()
    {
        AffectsRender<AvioSeekSlider>(
            PositionSecondsProperty,
            DurationSecondsProperty,
            ChaptersProperty,
            ShowChapterMarkersProperty);
    }

    public AvioSeekSlider()
    {
        Height = 24;
        ClipToBounds = false;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    [GeneratedStyledProperty(DefaultValue = 0.0)]
    public partial double PositionSeconds { get; set; }

    [GeneratedStyledProperty(DefaultValue = 0.0)]
    public partial double DurationSeconds { get; set; }

    [GeneratedStyledProperty]
    public partial IReadOnlyList<ChapterInfo>? Chapters { get; set; }

    [GeneratedStyledProperty(DefaultValue = true)]
    public partial bool ShowChapterMarkers { get; set; }

    public bool IsDragging => _isDragging;

    public event EventHandler<double>? SeekRequested;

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
        double trackHeight = active ? 6.0 : 4.0;
        double trackTop = (height - trackHeight) / 2.0;
        double radius = trackHeight / 2.0;

        IBrush trackBrush = ResolveBrush("SliderTrackBrush", new SolidColorBrush(Color.Parse("#38FFFFFF")));
        IBrush fillBrush = ResolveBrush("SliderFillBrush", Brushes.White);
        IBrush tickBrush = ResolveBrush("ChapterTickBrush", new SolidColorBrush(Color.Parse("#C00B0B0C")));

        // Track background
        Rect trackRect = new(trackLeft, trackTop, trackWidth, trackHeight);
        context.DrawRectangle(trackBrush, null, trackRect, radius, radius);

        double duration = DurationSeconds;
        double displaySeconds = _isDragging ? _dragSeconds : PositionSeconds;
        double progress = duration > 0.0 ? Math.Clamp(displaySeconds / duration, 0.0, 1.0) : 0.0;
        double fillWidth = trackWidth * progress;

        // Progress fill
        if (fillWidth > 0.5)
        {
            Rect fillRect = new(trackLeft, trackTop, fillWidth, trackHeight);
            context.DrawRectangle(fillBrush, null, fillRect, radius, radius);
        }

        // Chapter marker ticks
        if (ShowChapterMarkers && duration > 0.0 && Chapters is { Count: > 0 } chapters)
        {
            for (int i = 0; i < chapters.Count; i++)
            {
                double startSec = chapters[i].StartTime.TotalSeconds;
                if (startSec <= 0.5 || startSec >= duration - 0.5)
                {
                    continue;
                }

                double fraction = Math.Clamp(startSec / duration, 0.0, 1.0);
                double tickX = trackLeft + (trackWidth * fraction) - 1.0;
                Rect tickRect = new(tickX, trackTop, 2.0, trackHeight);
                context.DrawRectangle(tickBrush, null, tickRect);
            }
        }

        // Circular thumb on hover or drag
        if (active && duration > 0.0)
        {
            double thumbRadius = _isDragging ? 7.0 : 6.0;
            Point thumbCenter = new(trackLeft + fillWidth, height / 2.0);
            context.DrawEllipse(fillBrush, null, thumbCenter, thumbRadius, thumbRadius);
        }

        // Floating hover / scrub time tooltip
        if ((_isHovering || _isDragging) && duration > 0.0)
        {
            RenderHoverTooltip(context, width, trackLeft, trackWidth, duration);
        }
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _isHovering = true;
        UpdateHoverFromPoint(e.GetPosition(this));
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

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || DurationSeconds <= 0.0)
        {
            return;
        }

        e.Pointer.Capture(this);
        SetDragging(true);

        double targetSeconds = PointToSeconds(e.GetPosition(this).X);
        _dragSeconds = targetSeconds;
        _hoverSeconds = targetSeconds;
        _hoverX = e.GetPosition(this).X;
        _lastDragSeekTimestamp = Stopwatch.GetTimestamp();

        SeekRequested?.Invoke(this, targetSeconds);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        Point point = e.GetPosition(this);
        UpdateHoverFromPoint(point);

        if (_isDragging && DurationSeconds > 0.0)
        {
            double targetSeconds = PointToSeconds(point.X);
            _dragSeconds = targetSeconds;
            _hoverSeconds = targetSeconds;

            long now = Stopwatch.GetTimestamp();
            if (Stopwatch.GetElapsedTime(_lastDragSeekTimestamp, now).TotalMilliseconds >= DragSeekThrottleMs)
            {
                _lastDragSeekTimestamp = now;
                SeekRequested?.Invoke(this, targetSeconds);
            }
        }

        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (!_isDragging)
        {
            return;
        }

        double finalSeconds = PointToSeconds(e.GetPosition(this).X);
        _dragSeconds = finalSeconds;
        e.Pointer.Capture(null);
        SetDragging(false);

        SeekRequested?.Invoke(this, finalSeconds);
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

    private void SetDragging(bool dragging)
    {
        if (_isDragging == dragging)
        {
            return;
        }

        _isDragging = dragging;
        DragStateChanged?.Invoke(this, dragging);
    }

    private void UpdateHoverFromPoint(Point point)
    {
        _hoverX = point.X;
        _hoverSeconds = PointToSeconds(point.X);
    }

    private double PointToSeconds(double x)
    {
        double duration = DurationSeconds;
        if (duration <= 0.0 || Bounds.Width <= HorizontalPadding * 2)
        {
            return 0.0;
        }

        double trackWidth = Bounds.Width - (HorizontalPadding * 2);
        double fraction = Math.Clamp((x - HorizontalPadding) / trackWidth, 0.0, 1.0);
        return fraction * duration;
    }

    private void RenderHoverTooltip(DrawingContext context, double controlWidth, double trackLeft, double trackWidth, double duration)
    {
        double targetSec = _isDragging ? _dragSeconds : _hoverSeconds;
        bool forceHours = duration >= 3600.0;
        string timeText = TimeFormatter.FormatTimestamp(targetSec, forceHours);
        string? chapterTitle = FindChapterTitle(targetSec);
        string label = string.IsNullOrWhiteSpace(chapterTitle)
            ? timeText
            : $"{timeText} · {chapterTitle}";

        FontFamily fontFamily = ResolveFontFamily("FontMono", new FontFamily("JetBrains Mono, Cascadia Mono, Consolas"));
        IBrush textBrush = ResolveBrush("TextPrimaryBrush", Brushes.White);
        IBrush bgBrush = ResolveBrush("PopupSurfaceBrush", new SolidColorBrush(Color.Parse("#F5161618")));
        IBrush borderBrush = ResolveBrush("BorderHairlineBrush", new SolidColorBrush(Color.Parse("#1FFFFFFF")));

        FormattedText formatted = new(
            label,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(fontFamily, FontStyle.Normal, FontWeight.Medium),
            11.0,
            textBrush);

        double padX = 8.0;
        double padY = 4.0;
        double boxWidth = formatted.Width + (padX * 2);
        double boxHeight = formatted.Height + (padY * 2);

        double anchorX = _isDragging
            ? trackLeft + (trackWidth * Math.Clamp(_dragSeconds / duration, 0.0, 1.0))
            : Math.Clamp(_hoverX, trackLeft, trackLeft + trackWidth);

        double boxX = Math.Clamp(anchorX - (boxWidth / 2.0), 0.0, Math.Max(0.0, controlWidth - boxWidth));
        double boxY = -boxHeight - 8.0;

        Rect boxRect = new(boxX, boxY, boxWidth, boxHeight);
        context.DrawRectangle(bgBrush, new Pen(borderBrush, 1.0), boxRect, 6.0, 6.0);
        context.DrawText(formatted, new Point(boxX + padX, boxY + padY));
    }

    private string? FindChapterTitle(double seconds)
    {
        if (!ShowChapterMarkers || Chapters is not { Count: > 0 } chapters)
        {
            return null;
        }

        ChapterInfo? matched = null;
        for (int i = 0; i < chapters.Count; i++)
        {
            if (chapters[i].StartTime.TotalSeconds <= seconds + 0.05)
            {
                matched = chapters[i];
            }
            else
            {
                break;
            }
        }

        return matched?.Title;
    }

    private IBrush ResolveBrush(string key, IBrush fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out object? resource) && resource is IBrush brush)
        {
            return brush;
        }

        return fallback;
    }

    private FontFamily ResolveFontFamily(string key, FontFamily fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out object? resource) && resource is FontFamily family)
        {
            return family;
        }

        return fallback;
    }
}
