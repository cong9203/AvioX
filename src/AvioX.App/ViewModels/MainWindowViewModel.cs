using System.Globalization;
using Avalonia.Threading;
using AvioX.Core.Abstractions;
using AvioX.Core.Controllers;
using AvioX.Core.Formatting;
using AvioX.Core.Models;
using AvioX.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvioX.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsStore _settingsStore;
    private readonly IMediaEngine _mediaEngine;
    private readonly AutoHideController _autoHideController;
    private bool _disposed;

    [ObservableProperty]
    private string _windowTitle = "AvioX";

    [ObservableProperty]
    private string _displayTitle = "AvioX";

    [ObservableProperty]
    private bool _isLiveBlurEnabled;

    [ObservableProperty]
    private bool _isMaximized;

    [ObservableProperty]
    private bool _isFullscreen;

    [ObservableProperty]
    private bool _isPinned;

    [ObservableProperty]
    private string _activeBackendLabel;

    [ObservableProperty]
    private PlaybackState _playbackState = PlaybackState.Idle;

    [ObservableProperty]
    private double _positionSeconds;

    [ObservableProperty]
    private double _durationSeconds;

    [ObservableProperty]
    private string _formattedPosition = "00:00";

    [ObservableProperty]
    private string _formattedDuration = "00:00";

    [ObservableProperty]
    private double _volume = 100.0;

    [ObservableProperty]
    private double _maxVolume = 100.0;

    [ObservableProperty]
    private bool _isMuted;

    [ObservableProperty]
    private double _speed = 1.0;

    [ObservableProperty]
    private string _speedLabel = "1x";

    [ObservableProperty]
    private bool _showChapterMarkers = true;

    [ObservableProperty]
    private IReadOnlyList<ChapterInfo> _chapters = Array.Empty<ChapterInfo>();

    [ObservableProperty]
    private IReadOnlyList<MediaTrack> _audioTracks = Array.Empty<MediaTrack>();

    [ObservableProperty]
    private IReadOnlyList<MediaTrack> _subtitleTracks = Array.Empty<MediaTrack>();

    [ObservableProperty]
    private bool _areControlsVisible = true;

    [ObservableProperty]
    private bool _isCursorHidden;

    [ObservableProperty]
    private bool _isMpvMissing;

    [ObservableProperty]
    private string _mpvMissingMessage = string.Empty;

    [ObservableProperty]
    private string? _statusErrorMessage;

    [ObservableProperty]
    private bool _isDragOver;

    public MainWindowViewModel(ISettingsStore settingsStore, IMediaEngine mediaEngine)
    {
        _settingsStore = settingsStore;
        _mediaEngine = mediaEngine;

        AppSettings settings = _settingsStore.Current.Normalize();
        _isLiveBlurEnabled = settings.EnableLiveBlur;
        _maxVolume = settings.MaxVolumePercent;
        _showChapterMarkers = settings.ShowChapterMarkers;
        _activeBackendLabel = App.ActiveRenderingBackend == RenderingBackend.Angle ? "ANGLE" : "WGL";

        _autoHideController = new AutoHideController
        {
            AutoHideDelaySeconds = settings.ControlsAutoHideSeconds
        };
        _autoHideController.VisibilityChanged += OnAutoHideVisibilityChanged;

        _mediaEngine.StateChanged += OnEngineStateChanged;
        _mediaEngine.PositionChanged += OnEnginePositionChanged;
        _mediaEngine.DurationChanged += OnEngineDurationChanged;
        _mediaEngine.VolumeChanged += OnEngineVolumeChanged;
        _mediaEngine.MuteChanged += OnEngineMuteChanged;
        _mediaEngine.SpeedChanged += OnEngineSpeedChanged;
        _mediaEngine.TracksChanged += OnEngineTracksChanged;
        _mediaEngine.ChaptersChanged += OnEngineChaptersChanged;
        _mediaEngine.VideoSizeChanged += OnEngineVideoSizeChanged;
        _mediaEngine.MediaTitleChanged += OnEngineMediaTitleChanged;
        _mediaEngine.PlaybackError += OnEnginePlaybackError;
    }

    public AutoHideController AutoHide => _autoHideController;

    public AppSettings CurrentSettings => _settingsStore.Current.Normalize();

    public string IdleHeadline { get; } = "AvioX";

    public string IdleSubtitle { get; } = "Drop a video file here or press Ctrl+O to play";

    public bool IsPlaying => PlaybackState == PlaybackState.Playing;

    public bool HasActiveMedia => PlaybackState != PlaybackState.Idle && !IsMpvMissing;

    public bool IsIdleOverlayVisible => PlaybackState == PlaybackState.Idle && !IsMpvMissing;

    public bool IsPlaybackIslandVisible => HasActiveMedia;

    public bool IsTitleBarBlurEnabled => IsLiveBlurEnabled && AreControlsVisible;

    public bool IsPlaybackBlurEnabled => IsLiveBlurEnabled && AreControlsVisible && IsPlaybackIslandVisible;

    public bool HasStatusError => !string.IsNullOrWhiteSpace(StatusErrorMessage) && !IsMpvMissing;

    public event EventHandler<(int Width, int Height)>? VideoSizeAvailable;

    public event EventHandler? TransportIconsInvalidated;

    public async Task LoadLocalFileAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || IsMpvMissing)
        {
            return;
        }

        StatusErrorMessage = null;
        try
        {
            LocalFileSource source = new(filePath);
            DisplayTitle = source.DisplayName;
            WindowTitle = $"{source.DisplayName} — AvioX";
            await _mediaEngine.LoadAsync(source);
            _autoHideController.NotifyUserActivity();
        }
        catch (MpvLibraryNotFoundException ex)
        {
            ReportNativeLibraryMissing(ex);
        }
        catch (Exception ex)
        {
            StatusErrorMessage = ex.Message;
        }
    }

    public async Task AddExternalSubtitleAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !HasActiveMedia)
        {
            return;
        }

        try
        {
            await _mediaEngine.AddExternalSubtitleAsync(filePath);
            _autoHideController.NotifyUserActivity();
        }
        catch (Exception ex)
        {
            StatusErrorMessage = ex.Message;
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        if (!HasActiveMedia)
        {
            return;
        }

        if (PlaybackState == PlaybackState.Playing)
        {
            await _mediaEngine.PauseAsync();
        }
        else
        {
            await _mediaEngine.PlayAsync();
        }
    }

    public async Task PauseIfPlayingAsync()
    {
        if (PlaybackState == PlaybackState.Playing)
        {
            await _mediaEngine.PauseAsync();
        }
    }

    public Task SeekToSecondsAsync(double seconds)
    {
        if (!HasActiveMedia)
        {
            return Task.CompletedTask;
        }

        double clamped = DurationSeconds > 0
            ? Math.Clamp(seconds, 0.0, DurationSeconds)
            : Math.Max(0.0, seconds);

        PositionSeconds = clamped;
        UpdateFormattedTimestamps();
        return _mediaEngine.SeekAsync(TimeSpan.FromSeconds(clamped));
    }

    public Task SeekRelativeAsync(double deltaSeconds)
    {
        return SeekToSecondsAsync(PositionSeconds + deltaSeconds);
    }

    public Task SetVolumeAsync(double volumePercent)
    {
        double clamped = Math.Clamp(volumePercent, 0.0, MaxVolume);
        Volume = clamped;
        TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
        return _mediaEngine.SetVolumeAsync(clamped);
    }

    public Task AdjustVolumeAsync(double deltaPercent)
    {
        return SetVolumeAsync(Volume + deltaPercent);
    }

    public Task ToggleMuteAsync()
    {
        return _mediaEngine.SetMutedAsync(!IsMuted);
    }

    public Task SetSpeedAsync(double speed)
    {
        return _mediaEngine.SetSpeedAsync(speed);
    }

    public Task SelectAudioTrackAsync(int? trackId)
    {
        return _mediaEngine.SelectTrackAsync(TrackType.Audio, trackId);
    }

    public Task SelectSubtitleTrackAsync(int? trackId)
    {
        return _mediaEngine.SelectTrackAsync(TrackType.Subtitle, trackId);
    }

    public void ReportNativeLibraryMissing(MpvLibraryNotFoundException exception)
    {
        IsMpvMissing = true;
        MpvMissingMessage = exception.Message;
        StatusErrorMessage = null;
        PlaybackState = PlaybackState.Idle;
        NotifyDerivedProperties();
    }

    public void ReportRenderError(string message)
    {
        StatusErrorMessage = message;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _autoHideController.VisibilityChanged -= OnAutoHideVisibilityChanged;
        _mediaEngine.StateChanged -= OnEngineStateChanged;
        _mediaEngine.PositionChanged -= OnEnginePositionChanged;
        _mediaEngine.DurationChanged -= OnEngineDurationChanged;
        _mediaEngine.VolumeChanged -= OnEngineVolumeChanged;
        _mediaEngine.MuteChanged -= OnEngineMuteChanged;
        _mediaEngine.SpeedChanged -= OnEngineSpeedChanged;
        _mediaEngine.TracksChanged -= OnEngineTracksChanged;
        _mediaEngine.ChaptersChanged -= OnEngineChaptersChanged;
        _mediaEngine.VideoSizeChanged -= OnEngineVideoSizeChanged;
        _mediaEngine.MediaTitleChanged -= OnEngineMediaTitleChanged;
        _mediaEngine.PlaybackError -= OnEnginePlaybackError;
    }

    partial void OnPlaybackStateChanged(PlaybackState value)
    {
        _autoHideController.PlaybackState = value;
        NotifyDerivedProperties();
        TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
    }

    partial void OnIsLiveBlurEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(IsTitleBarBlurEnabled));
        OnPropertyChanged(nameof(IsPlaybackBlurEnabled));
    }

    partial void OnAreControlsVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsTitleBarBlurEnabled));
        OnPropertyChanged(nameof(IsPlaybackBlurEnabled));
    }

    partial void OnIsMpvMissingChanged(bool value)
    {
        NotifyDerivedProperties();
    }

    partial void OnStatusErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasStatusError));
    }

    partial void OnIsFullscreenChanged(bool value)
    {
        TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
    }

    private void NotifyDerivedProperties()
    {
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(HasActiveMedia));
        OnPropertyChanged(nameof(IsIdleOverlayVisible));
        OnPropertyChanged(nameof(IsPlaybackIslandVisible));
        OnPropertyChanged(nameof(IsTitleBarBlurEnabled));
        OnPropertyChanged(nameof(IsPlaybackBlurEnabled));
        OnPropertyChanged(nameof(HasStatusError));
    }

    private void UpdateFormattedTimestamps()
    {
        bool forceHours = DurationSeconds >= 3600.0;
        FormattedPosition = TimeFormatter.FormatTimestamp(PositionSeconds, forceHours);
        FormattedDuration = TimeFormatter.FormatTimestamp(DurationSeconds, forceHours);
    }

    private void OnAutoHideVisibilityChanged(object? sender, EventArgs e)
    {
        AreControlsVisible = _autoHideController.AreControlsVisible;
        IsCursorHidden = _autoHideController.IsCursorHidden;
    }

    private void OnEngineStateChanged(object? sender, PlaybackState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            PlaybackState = state;
            if (state == PlaybackState.Idle)
            {
                DisplayTitle = "AvioX";
                WindowTitle = "AvioX";
            }
        });
    }

    private void OnEnginePositionChanged(object? sender, TimeSpan position)
    {
        Dispatcher.UIThread.Post(() =>
        {
            PositionSeconds = position.TotalSeconds;
            UpdateFormattedTimestamps();
        });
    }

    private void OnEngineDurationChanged(object? sender, TimeSpan duration)
    {
        Dispatcher.UIThread.Post(() =>
        {
            DurationSeconds = duration.TotalSeconds;
            UpdateFormattedTimestamps();
        });
    }

    private void OnEngineVolumeChanged(object? sender, double volume)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Volume = volume;
            TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnEngineMuteChanged(object? sender, bool muted)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsMuted = muted;
            TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnEngineSpeedChanged(object? sender, double speed)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Speed = speed;
            SpeedLabel = string.Create(CultureInfo.InvariantCulture, $"{speed:0.##}x");
        });
    }

    private void OnEngineTracksChanged(object? sender, IReadOnlyList<MediaTrack> tracks)
    {
        Dispatcher.UIThread.Post(() =>
        {
            List<MediaTrack> audio = [];
            List<MediaTrack> subtitle = [];
            for (int i = 0; i < tracks.Count; i++)
            {
                if (tracks[i].Type == TrackType.Audio)
                {
                    audio.Add(tracks[i]);
                }
                else if (tracks[i].Type == TrackType.Subtitle)
                {
                    subtitle.Add(tracks[i]);
                }
            }

            AudioTracks = audio;
            SubtitleTracks = subtitle;
        });
    }

    private void OnEngineChaptersChanged(object? sender, IReadOnlyList<ChapterInfo> chapters)
    {
        Dispatcher.UIThread.Post(() => Chapters = chapters);
    }

    private void OnEngineVideoSizeChanged(object? sender, (int Width, int Height) size)
    {
        Dispatcher.UIThread.Post(() => VideoSizeAvailable?.Invoke(this, size));
    }

    private void OnEngineMediaTitleChanged(object? sender, string? title)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_mediaEngine.CurrentSource is not null)
            {
                string resolved = !string.IsNullOrWhiteSpace(title)
                    ? title
                    : _mediaEngine.CurrentSource.DisplayName;
                DisplayTitle = resolved;
                WindowTitle = $"{resolved} — AvioX";
            }
        });
    }

    private void OnEnginePlaybackError(object? sender, string message)
    {
        Dispatcher.UIThread.Post(() => StatusErrorMessage = message);
    }
}
