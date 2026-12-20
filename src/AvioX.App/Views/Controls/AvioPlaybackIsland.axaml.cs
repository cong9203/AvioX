using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using AvioX.App.ViewModels;
using AvioX.Core.Models;

namespace AvioX.App.Views.Controls;

public sealed partial class AvioPlaybackIsland : UserControl
{
    private static readonly double[] SpeedPresets = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0];

    public AvioPlaybackIsland()
    {
        InitializeComponent();

        SeekSlider.SeekRequested += (_, seconds) => SeekRequested?.Invoke(this, seconds);
        SeekSlider.DragStateChanged += (_, dragging) => SliderDragStateChanged?.Invoke(this, dragging);

        VolumeSlider.VolumeChanged += (_, volume) => VolumeChangeRequested?.Invoke(this, volume);
        VolumeSlider.DragStateChanged += (_, dragging) => SliderDragStateChanged?.Invoke(this, dragging);
    }

    public bool IsAnyPopupOpen => SpeedPopup.IsOpen || AudioPopup.IsOpen || SubtitlePopup.IsOpen;

    public event EventHandler? PreviousTrackRequested;
    public event EventHandler? PlayPauseRequested;
    public event EventHandler? NextTrackRequested;
    public event EventHandler? MuteToggleRequested;
    public event EventHandler<double>? SeekRequested;
    public event EventHandler<double>? VolumeChangeRequested;
    public event EventHandler<double>? SpeedSelected;
    public event EventHandler<int?>? AudioTrackSelected;
    public event EventHandler<int?>? SubtitleTrackSelected;
    public event EventHandler? LoadExternalSubtitleRequested;
    public event EventHandler? FullscreenToggleRequested;
    public event EventHandler<bool>? SliderDragStateChanged;
    public event EventHandler<bool>? PopupOpenStateChanged;

    public bool CloseAllPopups()
    {
        bool closedAny = false;
        if (SpeedPopup.IsOpen)
        {
            SpeedPopup.IsOpen = false;
            closedAny = true;
        }

        if (AudioPopup.IsOpen)
        {
            AudioPopup.IsOpen = false;
            closedAny = true;
        }

        if (SubtitlePopup.IsOpen)
        {
            SubtitlePopup.IsOpen = false;
            closedAny = true;
        }

        return closedAny;
    }

    public void UpdateTransportIcons(bool isPlaying, bool isMuted, double volume, bool isFullscreen)
    {
        SetPathIcon(PlayPauseIcon, isPlaying ? "IconPause" : "IconPlay");

        string volumeKey = isMuted || volume <= 0.1
            ? "IconVolumeMute"
            : volume < 50.0 ? "IconVolumeLow" : "IconVolumeHigh";
        SetPathIcon(VolumeIcon, volumeKey);

        SetPathIcon(FullscreenIcon, isFullscreen ? "IconFullscreenExit" : "IconFullscreen");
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
        if (SpeedPopup.IsOpen)
        {
            SpeedPopup.IsOpen = false;
            return;
        }

        AudioPopup.IsOpen = false;
        SubtitlePopup.IsOpen = false;
        BuildSpeedMenu();
        SpeedPopup.IsOpen = true;
    }

    private void OnAudioButtonClick(object? sender, RoutedEventArgs e)
    {
        if (AudioPopup.IsOpen)
        {
            AudioPopup.IsOpen = false;
            return;
        }

        SpeedPopup.IsOpen = false;
        SubtitlePopup.IsOpen = false;
        BuildAudioMenu();
        AudioPopup.IsOpen = true;
    }

    private void OnSubtitleButtonClick(object? sender, RoutedEventArgs e)
    {
        if (SubtitlePopup.IsOpen)
        {
            SubtitlePopup.IsOpen = false;
            return;
        }

        SpeedPopup.IsOpen = false;
        AudioPopup.IsOpen = false;
        BuildSubtitleMenu();
        SubtitlePopup.IsOpen = true;
    }

    private void OnPopupOpened(object? sender, EventArgs e)
    {
        PopupOpenStateChanged?.Invoke(this, true);
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        PopupOpenStateChanged?.Invoke(this, IsAnyPopupOpen);
    }

    private void BuildSpeedMenu()
    {
        SpeedMenuPanel.Children.Clear();
        double currentSpeed = DataContext is MainWindowViewModel vm ? vm.Speed : 1.0;

        foreach (double preset in SpeedPresets)
        {
            bool isSelected = Math.Abs(currentSpeed - preset) < 0.01;
            string label = string.Create(CultureInfo.InvariantCulture, $"{preset:0.##}x");
            Button item = CreateMenuItem(label, isSelected, useMonoFont: true, () =>
            {
                SpeedPopup.IsOpen = false;
                SpeedSelected?.Invoke(this, preset);
            });
            SpeedMenuPanel.Children.Add(item);
        }
    }

    private void BuildAudioMenu()
    {
        AudioMenuPanel.Children.Clear();
        IReadOnlyList<MediaTrack> tracks = DataContext is MainWindowViewModel vm
            ? vm.AudioTracks
            : Array.Empty<MediaTrack>();

        if (tracks.Count == 0)
        {
            AudioMenuPanel.Children.Add(CreateEmptyMenuLabel("No audio tracks"));
            return;
        }

        bool anySelected = false;
        foreach (MediaTrack track in tracks)
        {
            if (track.IsSelected)
            {
                anySelected = true;
                break;
            }
        }

        AudioMenuPanel.Children.Add(CreateMenuItem("Off", !anySelected, useMonoFont: false, () =>
        {
            AudioPopup.IsOpen = false;
            AudioTrackSelected?.Invoke(this, null);
        }));

        foreach (MediaTrack track in tracks)
        {
            int trackId = track.Id;
            AudioMenuPanel.Children.Add(CreateMenuItem(FormatTrackLabel(track, "Audio"), track.IsSelected, useMonoFont: false, () =>
            {
                AudioPopup.IsOpen = false;
                AudioTrackSelected?.Invoke(this, trackId);
            }));
        }
    }

    private void BuildSubtitleMenu()
    {
        SubtitleMenuPanel.Children.Clear();
        IReadOnlyList<MediaTrack> tracks = DataContext is MainWindowViewModel vm
            ? vm.SubtitleTracks
            : Array.Empty<MediaTrack>();

        bool anySelected = false;
        foreach (MediaTrack track in tracks)
        {
            if (track.IsSelected)
            {
                anySelected = true;
                break;
            }
        }

        SubtitleMenuPanel.Children.Add(CreateMenuItem("Off", !anySelected, useMonoFont: false, () =>
        {
            SubtitlePopup.IsOpen = false;
            SubtitleTrackSelected?.Invoke(this, null);
        }));

        foreach (MediaTrack track in tracks)
        {
            int trackId = track.Id;
            SubtitleMenuPanel.Children.Add(CreateMenuItem(FormatTrackLabel(track, "Subtitle"), track.IsSelected, useMonoFont: false, () =>
            {
                SubtitlePopup.IsOpen = false;
                SubtitleTrackSelected?.Invoke(this, trackId);
            }));
        }

        SubtitleMenuPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveBrush("BorderSubtleBrush")
        });

        SubtitleMenuPanel.Children.Add(CreateMenuItem("Load External Subtitle...", isSelected: false, useMonoFont: false, () =>
        {
            SubtitlePopup.IsOpen = false;
            LoadExternalSubtitleRequested?.Invoke(this, EventArgs.Empty);
        }));
    }

    private Button CreateMenuItem(string text, bool isSelected, bool useMonoFont, Action onClick)
    {
        Grid grid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12
        };

        TextBlock label = new()
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        if (useMonoFont)
        {
            label.Classes.Add("mono");
        }

        Grid.SetColumn(label, 0);
        grid.Children.Add(label);

        if (isSelected &&
            this.TryFindResource("IconCheck", ActualThemeVariant, out object? iconResource) &&
            iconResource is StreamGeometry checkGeometry)
        {
            Avalonia.Controls.Shapes.Path checkIcon = new()
            {
                Width = 14,
                Height = 14,
                Stretch = Stretch.Uniform,
                Data = checkGeometry,
                Fill = ResolveBrush("TextPrimaryBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(checkIcon, 1);
            grid.Children.Add(checkIcon);
        }

        Button button = new()
        {
            Content = grid
        };
        button.Classes.Add("menu-item");
        if (isSelected)
        {
            button.Classes.Add("active");
        }

        button.Click += (_, _) => onClick();
        return button;
    }

    private TextBlock CreateEmptyMenuLabel(string text)
    {
        return new TextBlock
        {
            Text = text,
            Margin = new Thickness(10, 6),
            Foreground = ResolveBrush("TextMutedBrush")
        };
    }

    private static string FormatTrackLabel(MediaTrack track, string fallbackPrefix)
    {
        List<string> parts = [];

        if (!string.IsNullOrWhiteSpace(track.Title))
        {
            parts.Add(track.Title);
        }

        if (!string.IsNullOrWhiteSpace(track.Language))
        {
            string lang = track.Language.ToUpperInvariant();
            if (parts.Count == 0 || !parts[0].Contains(lang, StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(parts.Count == 0 ? lang : $"[{lang}]");
            }
        }

        if (parts.Count == 0)
        {
            parts.Add($"{fallbackPrefix} #{track.Id}");
        }

        if (!string.IsNullOrWhiteSpace(track.Codec))
        {
            parts.Add($"({track.Codec})");
        }

        if (track.IsExternal)
        {
            parts.Add("External");
        }

        return string.Join(' ', parts);
    }

    private void SetPathIcon(Avalonia.Controls.Shapes.Path target, string resourceKey)
    {
        if (this.TryFindResource(resourceKey, ActualThemeVariant, out object? resource) &&
            resource is StreamGeometry geometry)
        {
            target.Data = geometry;
        }
    }

    private IBrush ResolveBrush(string key)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out object? resource) && resource is IBrush brush)
        {
            return brush;
        }

        return Brushes.White;
    }
}
