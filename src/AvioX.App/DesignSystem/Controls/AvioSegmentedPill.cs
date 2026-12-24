using System.Collections.Specialized;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;
using Avalonia.Threading;

namespace AvioX.App.DesignSystem.Controls;

/// <summary>
/// Reusable Zero-Theme monochrome segmented pill selector with a single active indicator
/// that slides smoothly (VSync RequestAnimationFrame + 180ms CubicEaseOut) behind transparent
/// segment buttons, preserving slides across ThemeVariant/layout passes and snapping cleanly
/// on initial layout, tab switch, or resize.
/// </summary>
public sealed partial class AvioSegmentedPill : Border
{
    private const double LayoutEpsilon = 0.5;
    private const double SlideDurationMs = 180.0;

    private readonly Grid _trackGrid;
    private readonly Border _indicator;
    private readonly TranslateTransform _indicatorTransform;
    private readonly Grid _buttonsGrid;
    private readonly List<Button> _trackedButtons = [];

    private Button? _lastActiveButton;
    private bool _hasSnapped;
    private bool _isAnimating;
    private bool _rafPending;
    private int _animationGeneration;
    private long _animStartTimestamp;

    private double _currentX;
    private double _currentWidth;
    private double _startX;
    private double _startWidth;
    private double _targetX = double.NaN;
    private double _targetWidth = double.NaN;

    public AvioSegmentedPill()
    {
        CornerRadius = new CornerRadius(999);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(3);

        Bind(BackgroundProperty, this.GetResourceObservable("SegmentedTrackBackgroundBrush"));
        Bind(BorderBrushProperty, this.GetResourceObservable("SegmentedTrackBorderBrush"));
        Bind(BoxShadowProperty, this.GetResourceObservable("SegmentedTrackShadow"));

        _indicatorTransform = new TranslateTransform();
        _indicator = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(999),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            IsVisible = false,
            RenderTransform = _indicatorTransform
        };
        _indicator.Bind(BackgroundProperty, this.GetResourceObservable("SegmentedActiveBackgroundBrush"));
        _indicator.Bind(BorderBrushProperty, this.GetResourceObservable("SegmentedActiveBorderBrush"));
        _indicator.Bind(BoxShadowProperty, this.GetResourceObservable("SegmentedActiveShadow"));

        _buttonsGrid = new Grid
        {
            ColumnSpacing = 2,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        _buttonsGrid.Children.CollectionChanged += OnSegmentsCollectionChanged;

        _trackGrid = new Grid();
        _trackGrid.Children.Add(_indicator);
        _trackGrid.Children.Add(_buttonsGrid);

        Child = _trackGrid;

        LayoutUpdated += OnTrackLayoutUpdated;
    }

    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool EqualSegmentWidths { get; set; }

    [Content]
    public Avalonia.Controls.Controls Segments => _buttonsGrid.Children;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == EqualSegmentWidthsProperty)
        {
            RebuildColumnDefinitions();
            ScheduleIndicatorUpdate(animate: false);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ResetSnapState();
        base.OnDetachedFromVisualTree(e);
    }

    private void RebuildColumnDefinitions()
    {
        bool equal = EqualSegmentWidths;
        _buttonsGrid.HorizontalAlignment = equal ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        _buttonsGrid.ColumnDefinitions.Clear();

        for (int i = 0; i < _buttonsGrid.Children.Count; i++)
        {
            _buttonsGrid.ColumnDefinitions.Add(new ColumnDefinition(
                equal ? new GridLength(1, GridUnitType.Star) : GridLength.Auto));

            Control child = _buttonsGrid.Children[i];
            Grid.SetColumn(child, i);
            if (equal)
            {
                child.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
        }
    }

    private void OnSegmentsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (object? item in e.OldItems)
            {
                if (item is Button oldButton && _trackedButtons.Remove(oldButton))
                {
                    oldButton.Classes.CollectionChanged -= OnSegmentClassesChanged;
                }
            }
        }

        if (e.NewItems is not null)
        {
            foreach (object? item in e.NewItems)
            {
                if (item is Button newButton && !_trackedButtons.Contains(newButton))
                {
                    _trackedButtons.Add(newButton);
                    newButton.Classes.CollectionChanged += OnSegmentClassesChanged;
                }
            }
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (Button button in _trackedButtons)
            {
                button.Classes.CollectionChanged -= OnSegmentClassesChanged;
            }

            _trackedButtons.Clear();
            foreach (Control child in _buttonsGrid.Children)
            {
                if (child is Button button)
                {
                    _trackedButtons.Add(button);
                    button.Classes.CollectionChanged += OnSegmentClassesChanged;
                }
            }
        }

        RebuildColumnDefinitions();
        ScheduleIndicatorUpdate(animate: false);
    }

    private void OnSegmentClassesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        bool shouldAnimate = _hasSnapped && IsEffectivelyVisible;
        ScheduleIndicatorUpdate(animate: shouldAnimate);
    }

    private void OnTrackLayoutUpdated(object? sender, EventArgs e)
    {
        if (!IsEffectivelyVisible)
        {
            // Reset snap state when hidden (e.g., switching away from a Settings tab) so
            // returning to this tab snaps cleanly without flying in from X=0, Width=0.
            if (_hasSnapped || _isAnimating)
            {
                ResetSnapState();
            }

            return;
        }

        Button? activeButton = FindActiveButton();
        if (_isAnimating)
        {
            // Preserve the active slide across FontWeight and ThemeVariant layout passes;
            // only refresh the animation destination bounds.
            if (activeButton is not null && TryGetButtonGeometry(activeButton, out double nextX, out double nextWidth))
            {
                _targetX = nextX;
                _targetWidth = nextWidth;
                _lastActiveButton = activeButton;
            }

            return;
        }

        bool activeChanged = _hasSnapped && activeButton is not null && !ReferenceEquals(activeButton, _lastActiveButton);
        UpdateIndicator(animate: activeChanged);
    }

    private void ScheduleIndicatorUpdate(bool animate)
    {
        Dispatcher.UIThread.Post(() => UpdateIndicator(animate), DispatcherPriority.Render);
    }

    private void UpdateIndicator(bool animate)
    {
        if (!IsEffectivelyVisible)
        {
            return;
        }

        Button? activeButton = FindActiveButton();
        if (activeButton is null)
        {
            CancelAnimation();
            _lastActiveButton = null;
            _indicator.IsVisible = false;
            return;
        }

        if (!TryGetButtonGeometry(activeButton, out double targetX, out double targetWidth))
        {
            return;
        }

        bool deltaExceedsEpsilon =
            !_hasSnapped ||
            double.IsNaN(_targetX) ||
            double.IsNaN(_targetWidth) ||
            Math.Abs(targetX - _targetX) > LayoutEpsilon ||
            Math.Abs(targetWidth - _targetWidth) > LayoutEpsilon;

        if (!deltaExceedsEpsilon && ReferenceEquals(activeButton, _lastActiveButton))
        {
            return;
        }

        bool useAnimation = animate && _hasSnapped;
        _lastActiveButton = activeButton;

        if (!useAnimation)
        {
            SnapTo(targetX, targetWidth);
            return;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
        {
            SnapTo(targetX, targetWidth);
            return;
        }

        // Support smooth mid-flight retargeting from the indicator's current interpolated position.
        _startX = _currentX;
        _startWidth = _currentWidth;
        _targetX = targetX;
        _targetWidth = targetWidth;
        _animStartTimestamp = Stopwatch.GetTimestamp();
        _isAnimating = true;
        _indicator.IsVisible = true;

        int generation = ++_animationGeneration;
        if (!_rafPending)
        {
            _rafPending = true;
            topLevel.RequestAnimationFrame(_ => OnAnimationFrame(generation));
        }
    }

    private void OnAnimationFrame(int generation)
    {
        _rafPending = false;

        if (!_isAnimating || !IsEffectivelyVisible)
        {
            return;
        }

        // If a newer retarget occurred while this frame callback was pending, continue with the latest generation.
        int activeGeneration = _animationGeneration;
        _ = generation;

        double elapsedMs = Stopwatch.GetElapsedTime(_animStartTimestamp, Stopwatch.GetTimestamp()).TotalMilliseconds;
        double t = Math.Clamp(elapsedMs / SlideDurationMs, 0.0, 1.0);
        double eased = 1.0 - Math.Pow(1.0 - t, 3.0);

        double nextX = _startX + ((_targetX - _startX) * eased);
        double nextWidth = _startWidth + ((_targetWidth - _startWidth) * eased);

        ApplyIndicatorGeometry(nextX, nextWidth);

        if (t >= 1.0)
        {
            _isAnimating = false;
            ApplyIndicatorGeometry(_targetX, _targetWidth);
            return;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
        {
            _isAnimating = false;
            ApplyIndicatorGeometry(_targetX, _targetWidth);
            return;
        }

        if (!_rafPending)
        {
            _rafPending = true;
            topLevel.RequestAnimationFrame(_ => OnAnimationFrame(activeGeneration));
        }
    }

    private void SnapTo(double x, double width)
    {
        CancelAnimation();
        _targetX = x;
        _targetWidth = width;
        _indicator.IsVisible = true;
        ApplyIndicatorGeometry(x, width);
        _hasSnapped = true;
    }

    private void ApplyIndicatorGeometry(double x, double width)
    {
        _currentX = x;
        _currentWidth = width;
        _indicator.Width = Math.Max(0.0, width);
        _indicatorTransform.X = x;
    }

    private bool TryGetButtonGeometry(Button button, out double x, out double width)
    {
        width = button.Bounds.Width;
        if (width <= LayoutEpsilon)
        {
            x = 0.0;
            return false;
        }

        Point? origin = button.TranslatePoint(new Point(0, 0), _trackGrid);
        if (!origin.HasValue)
        {
            x = 0.0;
            return false;
        }

        x = origin.Value.X;
        return true;
    }

    private Button? FindActiveButton()
    {
        for (int i = 0; i < _trackedButtons.Count; i++)
        {
            Button button = _trackedButtons[i];
            if (button.Classes.Contains("active"))
            {
                return button;
            }
        }

        return null;
    }

    private void CancelAnimation()
    {
        _isAnimating = false;
        _rafPending = false;
        _animationGeneration++;
    }

    private void ResetSnapState()
    {
        CancelAnimation();
        _hasSnapped = false;
        _lastActiveButton = null;
        _targetX = double.NaN;
        _targetWidth = double.NaN;
        _indicator.IsVisible = false;
    }
}
