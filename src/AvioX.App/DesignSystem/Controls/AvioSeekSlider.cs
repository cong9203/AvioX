using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvioX.Core.Formatting;
using AvioX.Core.Models;

namespace AvioX.App.DesignSystem.Controls;

public readonly record struct SeekHoverState(
    bool IsVisible,
    string Label,
    double AnchorX,
    double HoverSeconds = 0.0,
    string TimestampText = "",
    string? ChapterTitle = null);

public sealed partial class AvioSeekSlider : Control
{
    private const double HorizontalPadding = 6.0;
    private const double DragSeekThrottleMs = 33.0;
    private const double DragThresholdPx = 4.0;

    private bool _isHovering;
    private bool _isPointerPressed;
    private bool _isDragging;
    private double _pressX;
    private double _dragSeconds;
    private double _lastRequestedSeekSeconds = double.NaN;
    private double _hoverSeconds;
    private double _hoverX;
    private long _lastDragSeekTimestamp;

    static AvioSeekSlider()
    {
        AffectsRender<AvioSeekSlider>(
            PositionSecondsProperty,
            DurationSecondsProperty,
            ChaptersProperty,
            ShowChapterMarkersProperty,
            LoopPointASecondsProperty,
            LoopPointBSecondsProperty);
    }

    public AvioSeekSlider()
    {
        Height = 20;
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

    [GeneratedStyledProperty]
    public partial double? LoopPointASeconds { get; set; }

    [GeneratedStyledProperty]
    public partial double? LoopPointBSeconds { get; set; }

    public bool IsDragging => _isDragging;

    public event EventHandler<double>? SeekRequested;

    public event EventHandler<bool>? DragStateChanged;

    public event EventHandler<SeekHoverState>? HoverStateChanged;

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

        IBrush trackBrush = ResolveBrush("SeekTrackBrush", new SolidColorBrush(Color.Parse("#4DFFFFFF")));
        IBrush fillBrush = ResolveBrush("SeekFillBrush", Brushes.White);
        IBrush tickBrush = ResolveBrush("SeekChapterTickBrush", new SolidColorBrush(Color.Parse("#CC0B0B0C")));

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

        // A-B loop range highlight and endpoint markers
        double? loopA = LoopPointASeconds;
        double? loopB = LoopPointBSeconds;
        if (duration > 0.0 && (loopA.HasValue || loopB.HasValue))
        {
            IBrush loopRangeBrush = ResolveBrush("SeekLoopRangeBrush", new SolidColorBrush(Color.Parse("#5CFFFFFF")));
            IBrush loopMarkerBrush = ResolveBrush("SeekLoopMarkerBrush", Brushes.White);

            if (loopA.HasValue && loopB.HasValue && loopB.Value > loopA.Value)
            {
                double startFrac = Math.Clamp(loopA.Value / duration, 0.0, 1.0);
                double endFrac = Math.Clamp(loopB.Value / duration, 0.0, 1.0);
                double rangeX = trackLeft + (trackWidth * startFrac);
                double rangeWidth = Math.Max(2.0, trackWidth * (endFrac - startFrac));
                Rect rangeRect = new(rangeX, trackTop - 2.0, rangeWidth, trackHeight + 4.0);
                context.DrawRectangle(loopRangeBrush, null, rangeRect, 2.0, 2.0);
            }

            if (loopA.HasValue)
            {
                double aFrac = Math.Clamp(loopA.Value / duration, 0.0, 1.0);
                double aX = trackLeft + (trackWidth * aFrac) - 1.0;
                Rect aMarker = new(aX, trackTop - 3.5, 2.0, trackHeight + 7.0);
                context.DrawRectangle(loopMarkerBrush, null, aMarker, 1.0, 1.0);
            }

            if (loopB.HasValue)
            {
                double bFrac = Math.Clamp(loopB.Value / duration, 0.0, 1.0);
                double bX = trackLeft + (trackWidth * bFrac) - 1.0;
                Rect bMarker = new(bX, trackTop - 3.5, 2.0, trackHeight + 7.0);
                context.DrawRectangle(loopMarkerBrush, null, bMarker, 1.0, 1.0);
            }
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
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _isHovering = true;
        UpdateHoverFromPoint(e.GetPosition(this));
        EmitHoverState();
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _isHovering = false;
        EmitHoverState();
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || DurationSeconds <= 0.0)
        {
            return;
        }

        Point point = e.GetPosition(this);
        e.Pointer.Capture(this);
        _isPointerPressed = true;
        _pressX = point.X;

        double targetSeconds = PointToSeconds(point.X);
        _dragSeconds = targetSeconds;
        _lastRequestedSeekSeconds = targetSeconds;
        _hoverSeconds = targetSeconds;
        _hoverX = point.X;
        _lastDragSeekTimestamp = Stopwatch.GetTimestamp();

        // Simple click seeks immediately without entering drag-scrub state.
        SeekRequested?.Invoke(this, targetSeconds);
        EmitHoverState();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        Point point = e.GetPosition(this);
        UpdateHoverFromPoint(point);

        if (_isPointerPressed && DurationSeconds > 0.0)
        {
            if (!_isDragging && Math.Abs(point.X - _pressX) >= DragThresholdPx)
            {
                SetDragging(true);
            }

            if (_isDragging)
            {
                double targetSeconds = PointToSeconds(point.X);
                _dragSeconds = targetSeconds;
                _hoverSeconds = targetSeconds;

                long now = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(_lastDragSeekTimestamp, now).TotalMilliseconds >= DragSeekThrottleMs &&
                    (double.IsNaN(_lastRequestedSeekSeconds) || Math.Abs(targetSeconds - _lastRequestedSeekSeconds) > 0.01))
                {
                    _lastDragSeekTimestamp = now;
                    _lastRequestedSeekSeconds = targetSeconds;
                    SeekRequested?.Invoke(this, targetSeconds);
                }
            }
        }

        EmitHoverState();
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (!_isPointerPressed)
        {
            return;
        }

        bool wasDragging = _isDragging;
        _isPointerPressed = false;
        e.Pointer.Capture(null);

        if (wasDragging)
        {
            double finalSeconds = PointToSeconds(e.GetPosition(this).X);
            _dragSeconds = finalSeconds;
            SetDragging(false);

            if (double.IsNaN(_lastRequestedSeekSeconds) || Math.Abs(finalSeconds - _lastRequestedSeekSeconds) > 0.01)
            {
                _lastRequestedSeekSeconds = finalSeconds;
                SeekRequested?.Invoke(this, finalSeconds);
            }
        }

        EmitHoverState();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_isPointerPressed || _isDragging)
        {
            _isPointerPressed = false;
            SetDragging(false);
            EmitHoverState();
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

    private void EmitHoverState()
    {
        double duration = DurationSeconds;
        if ((!_isHovering && !_isDragging) || duration <= 0.0 || Bounds.Width <= HorizontalPadding * 2)
        {
            HoverStateChanged?.Invoke(this, new SeekHoverState(false, string.Empty, 0.0));
            return;
        }

        double targetSec = _isDragging ? _dragSeconds : _hoverSeconds;
        bool forceHours = duration >= 3600.0;
        string timeText = TimeFormatter.FormatTimestamp(targetSec, forceHours);
        string? chapterTitle = FindChapterTitle(targetSec);
        string label = string.IsNullOrWhiteSpace(chapterTitle)
            ? timeText
            : $"{timeText} · {chapterTitle}";

        double trackLeft = HorizontalPadding;
        double trackWidth = Bounds.Width - (HorizontalPadding * 2);
        double anchorX = _isDragging
            ? trackLeft + (trackWidth * Math.Clamp(_dragSeconds / duration, 0.0, 1.0))
            : Math.Clamp(_hoverX, trackLeft, trackLeft + trackWidth);

        HoverStateChanged?.Invoke(this, new SeekHoverState(true, label, anchorX, targetSec, timeText, chapterTitle));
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
}
