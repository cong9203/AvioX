using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AvioX.App.DesignSystem.Controls;
using Material.Icons;

namespace AvioX.App.Views.Controls;

public enum PlaybackOverlayMenuKind
{
    Speed,
    Audio,
    Subtitle
}

public sealed record OverlayMenuRequest(PlaybackOverlayMenuKind Kind, Control Anchor);

public sealed partial class AvioPlaybackIsland : UserControl
{
    private const double ExpandedVolumeHostWidth = 98.0;

    private bool _isVolumePillHovered;

    public AvioPlaybackIsland()
    {
        InitializeComponent();

        SeekSlider.SeekRequested += (_, seconds) => SeekRequested?.Invoke(this, seconds);
        SeekSlider.DragStateChanged += (_, dragging) => SliderDragStateChanged?.Invoke(this, dragging);
        SeekSlider.HoverStateChanged += OnSeekHoverStateChanged;

        VolumeSlider.VolumeChanged += (_, volume) => VolumeChangeRequested?.Invoke(this, volume);
        VolumeSlider.DragStateChanged += OnVolumeDragStateChanged;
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

    public double? GetSeekBarTopIn(Visual relativeTo)
    {
        return SeekSlider.TranslatePoint(new Point(0, 0), relativeTo)?.Y;
    }

    public void UpdateTransportIcons(bool isPlaying, bool isMuted, double volume, bool isFullscreen)
    {
        PlayPauseIcon.Kind = isPlaying ? MaterialIconKind.Pause : MaterialIconKind.Play;

        VolumeIcon.Kind = isMuted || volume <= 0.1
            ? MaterialIconKind.VolumeOff
            : volume < 50.0 ? MaterialIconKind.VolumeMedium : MaterialIconKind.VolumeHigh;

        FullscreenIcon.Kind = isFullscreen ? MaterialIconKind.FullscreenExit : MaterialIconKind.Fullscreen;
    }

    public void SetActiveOverlayMenu(PlaybackOverlayMenuKind? activeKind)
    {
        SpeedButton.Classes.Set("active", activeKind == PlaybackOverlayMenuKind.Speed);
        AudioButton.Classes.Set("active", activeKind == PlaybackOverlayMenuKind.Audio);
        SubtitleButton.Classes.Set("active", activeKind == PlaybackOverlayMenuKind.Subtitle);
    }

    private void OnSeekHoverStateChanged(object? sender, SeekHoverState state)
    {
        if (!state.IsVisible || string.IsNullOrEmpty(state.Label))
        {
            SeekHoverTooltip.IsVisible = false;
            return;
        }

        SeekHoverTooltipText.Text = state.Label;
        SeekHoverTooltip.IsVisible = true;
        SeekHoverTooltip.Measure(Size.Infinity);

        double tooltipWidth = SeekHoverTooltip.DesiredSize.Width;
        double sliderWidth = SeekSlider.Bounds.Width;
        double maxLeft = Math.Max(0.0, sliderWidth - tooltipWidth);
        double left = Math.Clamp(state.AnchorX - (tooltipWidth / 2.0), 0.0, maxLeft);

        Canvas.SetLeft(SeekHoverTooltip, left);
        Canvas.SetBottom(SeekHoverTooltip, 2.0);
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

    private void OnSpeedButtonClick(object? sender, RoutedEventArgs e)
    {
        OverlayMenuRequested?.Invoke(this, new OverlayMenuRequest(PlaybackOverlayMenuKind.Speed, SpeedButton));
    }

    private void OnAudioButtonClick(object? sender, RoutedEventArgs e)
    {
        OverlayMenuRequested?.Invoke(this, new OverlayMenuRequest(PlaybackOverlayMenuKind.Audio, AudioButton));
    }

    private void OnSubtitleButtonClick(object? sender, RoutedEventArgs e)
    {
        OverlayMenuRequested?.Invoke(this, new OverlayMenuRequest(PlaybackOverlayMenuKind.Subtitle, SubtitleButton));
    }
}
