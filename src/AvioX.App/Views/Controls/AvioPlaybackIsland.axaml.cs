using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using AvioX.App.DesignSystem.Controls;
using AvioX.Core.Models;
using LiquidGlassAvaloniaUI;
using LiquidGlassAvaloniaUI.Geometry;

namespace AvioX.App.Views.Controls;

public enum PlaybackOverlayMenuKind
{
    Tune,
    Subtitle
}

public sealed record OverlayMenuRequest(PlaybackOverlayMenuKind Kind, Control Anchor);

public sealed partial class AvioPlaybackIsland : UserControl
{
    private const double ExpandedVolumeHostWidth = 98.0;
    private const float ShapeGeometryEpsilon = 0.05f;

    private readonly GlassSurface[] _backdropPills;
    private readonly List<LiquidGlassShapeDescriptor> _scratchShapes = new(5);
    private readonly List<LiquidGlassShapeDescriptor> _appliedShapes = new(5);

    private LiquidGlassContainer? _sharedGlassContainer;
    private GlassTransparencyMode? _appliedTransparencyMode;
    private ThemeVariant? _appliedThemeVariant;
    private bool _isAttached;
    private bool _isVolumePillHovered;

    public AvioPlaybackIsland()
    {
        InitializeComponent();

        _backdropPills =
        [
            PlayPausePill,
            PrevNextPill,
            VolumePill,
            TimestampPill,
            RightClusterPill
        ];

        SeekSlider.SeekRequested += (_, seconds) => SeekRequested?.Invoke(this, seconds);
        SeekSlider.DragStateChanged += (_, dragging) => SliderDragStateChanged?.Invoke(this, dragging);
        SeekSlider.HoverStateChanged += OnSeekHoverStateChanged;

        VolumeSlider.VolumeChanged += (_, volume) => VolumeChangeRequested?.Invoke(this, volume);
        VolumeSlider.DragStateChanged += OnVolumeDragStateChanged;

        PlayPausePill.PropertyChanged += OnPlayPausePillPropertyChanged;
        ActualThemeVariantChanged += (_, _) => UpdateSharedBackdrop();
        LayoutUpdated += OnPlaybackIslandLayoutUpdated;
    }

    public event EventHandler? PreviousTrackRequested;
    public event EventHandler? PlayPauseRequested;
    public event EventHandler? NextTrackRequested;
    public event EventHandler? MuteToggleRequested;
    public event EventHandler<double>? SeekRequested;
    public event EventHandler<double>? VolumeChangeRequested;
    public event EventHandler<OverlayMenuRequest>? OverlayMenuRequested;
    public event EventHandler? FullscreenToggleRequested;
    public event EventHandler<bool>? SliderDragStateChanged;
    public event EventHandler<SeekHoverState>? SeekHoverStateChanged;

    public double? GetSeekBarTopIn(Visual relativeTo)
    {
        return SeekSlider.TranslatePoint(new Point(0, 0), relativeTo)?.Y;
    }

    public Point? GetSeekBarOriginIn(Visual relativeTo)
    {
        return SeekSlider.TranslatePoint(new Point(0, 0), relativeTo);
    }

    public void UpdateTransportIcons(bool isPlaying, bool isMuted, double volume, bool isFullscreen)
    {
        PlayPauseIcon.Kind = isPlaying ? AvioIconKind.Pause : AvioIconKind.Play;

        VolumeIcon.Kind = isMuted || volume <= 0.1
            ? AvioIconKind.SpeakerSlash
            : volume < 50.0 ? AvioIconKind.SpeakerLow : AvioIconKind.SpeakerHigh;

        FullscreenIcon.Kind = isFullscreen ? AvioIconKind.CornersIn : AvioIconKind.CornersOut;
    }

    public void SetActiveOverlayMenu(PlaybackOverlayMenuKind? activeKind)
    {
        TuneButton.Classes.Set("active", activeKind == PlaybackOverlayMenuKind.Tune);
        SubtitleButton.Classes.Set("active", activeKind == PlaybackOverlayMenuKind.Subtitle);
    }

    private void OnSeekHoverStateChanged(object? sender, SeekHoverState state)
    {
        SeekHoverStateChanged?.Invoke(this, state);
    }

    private void OnVolumePillPointerEntered(object? sender, PointerEventArgs e)
    {
        _isVolumePillHovered = true;
        UpdateVolumeSliderExpansion();
    }

    private void OnVolumePillPointerExited(object? sender, PointerEventArgs e)
    {
        _isVolumePillHovered = false;
        UpdateVolumeSliderExpansion();
    }

    private void OnVolumePillPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        double delta = e.Delta.Y > 0 ? 5.0 : -5.0;
        double max = VolumeSlider.Maximum > 0 ? VolumeSlider.Maximum : 100.0;
        double next = Math.Clamp(VolumeSlider.Value + delta, 0.0, max);
        VolumeChangeRequested?.Invoke(this, next);
        e.Handled = true;
    }

    private void OnVolumeDragStateChanged(object? sender, bool dragging)
    {
        SliderDragStateChanged?.Invoke(this, dragging);
        UpdateVolumeSliderExpansion();
    }

    private void UpdateVolumeSliderExpansion()
    {
        bool expanded = _isVolumePillHovered || VolumeSlider.IsDragging;
        VolumeSliderHost.Width = expanded ? ExpandedVolumeHostWidth : 0.0;
        VolumeSliderHost.Opacity = expanded ? 1.0 : 0.0;
    }

    private void OnPreviousClick(object? sender, RoutedEventArgs e)
    {
        PreviousTrackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnPlayPauseClick(object? sender, RoutedEventArgs e)
    {
        PlayPauseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnNextClick(object? sender, RoutedEventArgs e)
    {
        NextTrackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnMuteClick(object? sender, RoutedEventArgs e)
    {
        MuteToggleRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnFullscreenClick(object? sender, RoutedEventArgs e)
    {
        FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnTuneButtonClick(object? sender, RoutedEventArgs e)
    {
        OverlayMenuRequested?.Invoke(this, new OverlayMenuRequest(PlaybackOverlayMenuKind.Tune, TuneButton));
    }

    private void OnSubtitleButtonClick(object? sender, RoutedEventArgs e)
    {
        OverlayMenuRequested?.Invoke(this, new OverlayMenuRequest(PlaybackOverlayMenuKind.Subtitle, SubtitleButton));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        GlassSurface.GlobalTransparencyModeChanged += OnGlobalTransparencyModeChanged;
        UpdateSharedBackdrop();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        GlassSurface.GlobalTransparencyModeChanged -= OnGlobalTransparencyModeChanged;
        DetachSharedBackdrop();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsVisibleProperty)
        {
            UpdateSharedBackdrop();
        }
    }

    internal static bool TryCreateShapeDescriptor(
        Rect pillBoundsInContainer,
        CornerRadius cornerRadius,
        double cornerSmoothing,
        out LiquidGlassShapeDescriptor descriptor)
    {
        if (pillBoundsInContainer.Width <= 0.0 || pillBoundsInContainer.Height <= 0.0)
        {
            descriptor = default;
            return false;
        }

        double width = pillBoundsInContainer.Width;
        double height = pillBoundsInContainer.Height;
        double maxRadius = Math.Max(
            Math.Max(cornerRadius.TopLeft, cornerRadius.TopRight),
            Math.Max(cornerRadius.BottomLeft, cornerRadius.BottomRight));
        double clampedRadius = ContinuousCornerMath.ClampRadius(width, height, maxRadius);
        double centerX = pillBoundsInContainer.X + (width * 0.5);
        double centerY = pillBoundsInContainer.Y + (height * 0.5);

        descriptor = LiquidGlassShapeDescriptor.Create(
            centerX,
            centerY,
            width,
            height,
            clampedRadius,
            Math.Clamp(cornerSmoothing, 0.0, 1.0));
        return true;
    }

    internal static bool AreShapesEquivalent(
        IReadOnlyList<LiquidGlassShapeDescriptor> left,
        IReadOnlyList<LiquidGlassShapeDescriptor> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            LiquidGlassShapeDescriptor a = left[i];
            LiquidGlassShapeDescriptor b = right[i];
            if (MathF.Abs(a.CenterX - b.CenterX) > ShapeGeometryEpsilon ||
                MathF.Abs(a.CenterY - b.CenterY) > ShapeGeometryEpsilon ||
                MathF.Abs(a.HalfWidth - b.HalfWidth) > ShapeGeometryEpsilon ||
                MathF.Abs(a.HalfHeight - b.HalfHeight) > ShapeGeometryEpsilon ||
                MathF.Abs(a.Radius - b.Radius) > ShapeGeometryEpsilon ||
                a.IsCircle != b.IsCircle)
            {
                return false;
            }
        }

        return true;
    }

    private void OnGlobalTransparencyModeChanged(object? sender, EventArgs e)
    {
        UpdateSharedBackdrop();
    }

    private void OnPlayPausePillPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == GlassSurface.IsBlurEnabledProperty)
        {
            UpdateSharedBackdrop();
        }
    }

    private void OnPlaybackIslandLayoutUpdated(object? sender, EventArgs e)
    {
        if (_sharedGlassContainer is not null)
        {
            SyncSharedBackdropShapes(forceInvalidate: false);
        }
    }

    private void UpdateSharedBackdrop()
    {
        GlassTransparencyMode mode = GlassSurface.GlobalTransparencyMode;
        bool shouldRenderGlass = _isAttached &&
                                 !GlassSurface.IsStartupGlassDeferred &&
                                 PlayPausePill.IsBlurEnabled &&
                                 IsVisible &&
                                 mode != GlassTransparencyMode.Off;

        if (!shouldRenderGlass)
        {
            DetachSharedBackdrop();
            return;
        }

        bool createdNew = false;
        if (_sharedGlassContainer is null)
        {
            _sharedGlassContainer = CreateSharedGlassContainer();
            createdNew = true;
        }

        bool paramsChanged = createdNew ||
                             _appliedTransparencyMode != mode ||
                             _appliedThemeVariant != ActualThemeVariant;

        if (paramsChanged)
        {
            GlassSurface.ApplyMonochromeCinemaParameters(_sharedGlassContainer, ActualThemeVariant, mode);
            _sharedGlassContainer.MergeRadius = 0.0;
            _appliedTransparencyMode = mode;
            _appliedThemeVariant = ActualThemeVariant;
        }

        if (!SharedLiquidBackdropHost.Children.Contains(_sharedGlassContainer))
        {
            SharedLiquidBackdropHost.Children.Add(_sharedGlassContainer);
            paramsChanged = true;
        }

        SyncSharedBackdropShapes(forceInvalidate: paramsChanged);
    }

    private void SyncSharedBackdropShapes(bool forceInvalidate)
    {
        LiquidGlassContainer? container = _sharedGlassContainer;
        if (container is null)
        {
            return;
        }

        _scratchShapes.Clear();
        for (int i = 0; i < _backdropPills.Length; i++)
        {
            GlassSurface pill = _backdropPills[i];
            if (!pill.IsVisible || pill.Bounds.Width <= 0.0 || pill.Bounds.Height <= 0.0)
            {
                continue;
            }

            Point? topLeft = pill.TranslatePoint(default, container);
            if (topLeft is null)
            {
                continue;
            }

            Rect pillBounds = new(topLeft.Value.X, topLeft.Value.Y, pill.Bounds.Width, pill.Bounds.Height);
            if (TryCreateShapeDescriptor(pillBounds, pill.CornerRadius, GlassSurface.DefaultCornerSmoothing, out LiquidGlassShapeDescriptor shape))
            {
                _scratchShapes.Add(shape);
            }
        }

        bool shapesChanged = !AreShapesEquivalent(_appliedShapes, _scratchShapes);
        if (shapesChanged)
        {
            _appliedShapes.Clear();
            _appliedShapes.AddRange(_scratchShapes);
            container.CustomShapes = _appliedShapes.Count > 0 ? [.. _appliedShapes] : null;
        }

        if (shapesChanged || forceInvalidate)
        {
            container.InvalidateGlass();
        }
    }

    private void DetachSharedBackdrop()
    {
        if (_sharedGlassContainer is not null)
        {
            SharedLiquidBackdropHost.Children.Remove(_sharedGlassContainer);
        }

        // LiquidGlassContainer.OnDetachedFromVisualTree permanently disposes its internal
        // LiquidGlassBlurEngine (_disposed = true). Discard the detached instance so
        // re-attaching creates a fresh container with an active blur engine.
        _sharedGlassContainer = null;
        _appliedTransparencyMode = null;
        _appliedThemeVariant = null;
        _appliedShapes.Clear();
    }

    private static LiquidGlassContainer CreateSharedGlassContainer()
    {
        return new LiquidGlassContainer
        {
            IsHitTestVisible = false,
            MergeRadius = 0.0,
            BlurEdge = true,
            GlareAngle = -45.0,
            ShadowIntensity = 0.0
        };
    }
}
