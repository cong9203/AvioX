using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using AvioX.Core.Abstractions;
using AvioX.Core.Controllers;
using AvioX.Core.Formatting;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Core.Storage;
using AvioX.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvioX.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan PeriodicResumeSaveInterval = TimeSpan.FromSeconds(10);

    private readonly ISettingsStore _settingsStore;
    private readonly IMediaEngine _mediaEngine;
    private readonly IPlaylistService _playlistService;
    private readonly IResumeStore _resumeStore;
    private readonly AutoHideController _autoHideController;

    private long _loadGeneration;
    private long _lastHandledEndGeneration = -1;
    private DateTimeOffset _lastResumeSaveUtc = DateTimeOffset.MinValue;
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
    private bool _isPlaylistDrawerOpen;

    [ObservableProperty]
    private bool _isShuffleEnabled;

    [ObservableProperty]
    private RepeatMode _repeatMode = RepeatMode.Off;

    [ObservableProperty]
    private bool _hasNextTrack;

    [ObservableProperty]
    private bool _hasPreviousTrack;

    [ObservableProperty]
    private string _playlistCountLabel = "0";

    [ObservableProperty]
    private bool _isMpvMissing;

    [ObservableProperty]
    private string _mpvMissingMessage = string.Empty;

    [ObservableProperty]
    private string? _statusErrorMessage;

    [ObservableProperty]
    private bool _isDragOver;

    public MainWindowViewModel(
        ISettingsStore settingsStore,
        IMediaEngine mediaEngine,
        IPlaylistService playlistService,
        IResumeStore resumeStore)
    {
        _settingsStore = settingsStore;
        _mediaEngine = mediaEngine;
        _playlistService = playlistService;
        _resumeStore = resumeStore;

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

        _playlistService.PlaylistChanged += OnPlaylistChanged;
        _settingsStore.SettingsChanged += OnSettingsChanged;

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

    public ObservableCollection<PlaylistRowViewModel> PlaylistItems { get; } = [];

    public string IdleHeadline { get; } = "AvioX";

    public string IdleSubtitle { get; } = "Drop a video file here or press Ctrl+O to play";

    public bool IsPlaying => PlaybackState == PlaybackState.Playing;

    public bool HasActiveMedia => PlaybackState != PlaybackState.Idle && !IsMpvMissing;

    public bool IsIdleOverlayVisible => PlaybackState == PlaybackState.Idle && !IsMpvMissing;

    public bool IsPlaybackIslandVisible => HasActiveMedia;

    public bool IsTitleBarBlurEnabled => IsLiveBlurEnabled && AreControlsVisible;

    public bool IsPlaybackBlurEnabled => IsLiveBlurEnabled && AreControlsVisible && IsPlaybackIslandVisible;

    public bool IsPlaylistDrawerBlurEnabled => IsLiveBlurEnabled && IsPlaylistDrawerOpen;

    public bool HasPlaylistItems => PlaylistItems.Count > 0;

    public bool IsPlaylistEmpty => PlaylistItems.Count == 0;

    public bool IsRepeatActive => RepeatMode != RepeatMode.Off;

    public string RepeatModeTooltip => RepeatMode switch
    {
        RepeatMode.RepeatAll => "Repeat: All",
        RepeatMode.RepeatOne => "Repeat: One",
        _ => "Repeat: Off"
    };

    public bool HasStatusError => !string.IsNullOrWhiteSpace(StatusErrorMessage) && !IsMpvMissing;

    public event EventHandler<(int Width, int Height)>? VideoSizeAvailable;

    public event EventHandler? TransportIconsInvalidated;

    public event EventHandler<RepeatMode>? RepeatModeVisualChanged;

    public async Task OpenPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || IsMpvMissing)
        {
            return;
        }

        List<string> videoPaths = [];
        List<string> subtitlePaths = [];

        for (int i = 0; i < paths.Count; i++)
        {
            string candidate = paths[i];
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (MediaFileFormats.IsSubtitleFile(candidate))
            {
                subtitlePaths.Add(candidate);
            }
            else
            {
                videoPaths.Add(candidate);
            }
        }

        if (videoPaths.Count == 1)
        {
            await OpenSingleVideoAsync(videoPaths[0]);
        }
        else if (videoPaths.Count > 1)
        {
            await OpenVideoListAsync(videoPaths);
        }

        for (int i = 0; i < subtitlePaths.Count; i++)
        {
            await AddExternalSubtitleAsync(subtitlePaths[i]);
        }
    }

    public async Task OpenSingleVideoAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || IsMpvMissing)
        {
            return;
        }

        await SaveCurrentPositionAsync();
        PlaylistItem? item = _playlistService.LoadFromFile(filePath, CurrentSettings.AutoLoadFolderToPlaylist);
        if (item is not null)
        {
            await LoadPlaylistItemAsync(item);
        }
    }

    public async Task OpenVideoListAsync(IReadOnlyList<string> filePaths)
    {
        if (filePaths.Count == 0 || IsMpvMissing)
        {
            return;
        }

        await SaveCurrentPositionAsync();
        List<IMediaSource> sources = new(filePaths.Count);
        for (int i = 0; i < filePaths.Count; i++)
        {
            sources.Add(new LocalFileSource(filePaths[i]));
        }

        PlaylistItem? item = _playlistService.SetItems(sources, activeIndex: 0);
        if (item is not null)
        {
            await LoadPlaylistItemAsync(item);
        }
    }

    public async Task AddFilesToPlaylistAsync(IReadOnlyList<string> filePaths)
    {
        if (filePaths.Count == 0 || IsMpvMissing)
        {
            return;
        }

        bool wasEmpty = _playlistService.Items.Count == 0;
        List<IMediaSource> sources = new(filePaths.Count);
        for (int i = 0; i < filePaths.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(filePaths[i]))
            {
                sources.Add(new LocalFileSource(filePaths[i]));
            }
        }

        int added = _playlistService.AddItems(sources);
        if (wasEmpty && added > 0 && _playlistService.CurrentItem is { } first)
        {
            await LoadPlaylistItemAsync(first);
        }
    }

    public async Task SelectPlaylistIndexAsync(int index)
    {
        await SaveCurrentPositionAsync();
        PlaylistItem? item = _playlistService.SelectIndex(index);
        if (item is not null)
        {
            await LoadPlaylistItemAsync(item);
        }
    }

    public async Task MoveNextTrackAsync(bool isAutoAdvance = false)
    {
        if (!isAutoAdvance)
        {
            await SaveCurrentPositionAsync();
        }

        PlaylistItem? next = _playlistService.MoveNext(isAutoAdvance);
        if (next is not null)
        {
            await LoadPlaylistItemAsync(next, respectResume: !isAutoAdvance);
        }
    }

    public async Task MovePreviousTrackAsync()
    {
        await SaveCurrentPositionAsync();
        PlaylistItem? prev = _playlistService.MovePrevious();
        if (prev is not null)
        {
            await LoadPlaylistItemAsync(prev);
        }
    }

    public void RemovePlaylistItemAt(int index)
    {
        bool removingActive = index == _playlistService.CurrentIndex;
        _playlistService.RemoveAt(index);

        if (_playlistService.Items.Count == 0)
        {
            _ = StopAndResetAsync();
        }
        else if (removingActive && _playlistService.CurrentItem is { } replacement)
        {
            _ = LoadPlaylistItemAsync(replacement);
        }
    }

    public void ClearPlaylist()
    {
        _ = SaveCurrentPositionAsync();
        _playlistService.Clear();
        _ = StopAndResetAsync();
    }

    public void TogglePlaylistDrawer()
    {
        IsPlaylistDrawerOpen = !IsPlaylistDrawerOpen;
    }

    public void ToggleShuffle()
    {
        _playlistService.ToggleShuffle();
    }

    public void CycleRepeatMode()
    {
        _playlistService.CycleRepeatMode();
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

    public async Task SaveCurrentPositionAsync(bool treatAsCompleted = false)
    {
        if (!CurrentSettings.AutoResumeEnabled)
        {
            return;
        }

        IMediaSource? source = _mediaEngine.CurrentSource;
        if (source is null)
        {
            return;
        }

        TimeSpan duration = _mediaEngine.Duration;
        TimeSpan position = treatAsCompleted && duration > TimeSpan.Zero
            ? duration
            : _mediaEngine.Position;

        _lastResumeSaveUtc = DateTimeOffset.UtcNow;

        try
        {
            ResumeEntry entry = new(
                SourceKey: source.SourceKey,
                Position: position,
                Duration: duration,
                UpdatedAtUtc: _lastResumeSaveUtc);
            await _resumeStore.SaveAsync(entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-fatal persistence error; never interrupt playback.
        }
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
        _playlistService.PlaylistChanged -= OnPlaylistChanged;
        _settingsStore.SettingsChanged -= OnSettingsChanged;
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
        OnPropertyChanged(nameof(IsPlaylistDrawerBlurEnabled));
    }

    partial void OnAreControlsVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsTitleBarBlurEnabled));
        OnPropertyChanged(nameof(IsPlaybackBlurEnabled));
    }

    partial void OnIsPlaylistDrawerOpenChanged(bool value)
    {
        _autoHideController.IsDrawerOpen = value;
        OnPropertyChanged(nameof(IsPlaylistDrawerBlurEnabled));
    }

    partial void OnRepeatModeChanged(RepeatMode value)
    {
        OnPropertyChanged(nameof(IsRepeatActive));
        OnPropertyChanged(nameof(RepeatModeTooltip));
        RepeatModeVisualChanged?.Invoke(this, value);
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

    private async Task LoadPlaylistItemAsync(PlaylistItem item, bool respectResume = true)
    {
        if (IsMpvMissing)
        {
            return;
        }

        StatusErrorMessage = null;
        _ = Interlocked.Increment(ref _loadGeneration);
        _lastResumeSaveUtc = DateTimeOffset.UtcNow;

        TimeSpan? startPosition = null;
        if (respectResume && CurrentSettings.AutoResumeEnabled)
        {
            try
            {
                ResumeEntry? saved = await _resumeStore.GetAsync(item.Source.SourceKey);
                if (saved is not null &&
                    JsonPlaybackResumeStore.ShouldPersistPosition(saved.Position, saved.Duration))
                {
                    startPosition = saved.Position;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ignore resume read failure and start from 00:00.
            }
        }

        try
        {
            DisplayTitle = item.DisplayName;
            WindowTitle = $"{item.DisplayName} — AvioX";
            await _mediaEngine.LoadAsync(item.Source, startPosition);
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

    private async Task StopAndResetAsync()
    {
        _ = Interlocked.Increment(ref _loadGeneration);
        await _mediaEngine.StopAsync();
    }

    private void OnPlaylistChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(SyncPlaylistState);
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        AppSettings normalized = settings.Normalize();
        _ = _mediaEngine.ApplySettingsAsync(normalized);

        Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current is App app)
            {
                app.ApplyTheme(normalized.AppTheme);
            }

            IsLiveBlurEnabled = normalized.EnableLiveBlur;
            MaxVolume = normalized.MaxVolumePercent;
            if (Volume > MaxVolume)
            {
                Volume = MaxVolume;
            }

            ShowChapterMarkers = normalized.ShowChapterMarkers;
            _autoHideController.AutoHideDelaySeconds = normalized.ControlsAutoHideSeconds;
            TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
        });
    }

    private void SyncPlaylistState()
    {
        PlaylistItems.Clear();
        IReadOnlyList<PlaylistItem> items = _playlistService.Items;
        int currentIndex = _playlistService.CurrentIndex;

        for (int i = 0; i < items.Count; i++)
        {
            PlaylistItems.Add(new PlaylistRowViewModel(i, items[i].DisplayName, i == currentIndex));
        }

        PlaylistCountLabel = items.Count.ToString(CultureInfo.InvariantCulture);
        IsShuffleEnabled = _playlistService.IsShuffleEnabled;
        RepeatMode = _playlistService.RepeatMode;
        HasNextTrack = _playlistService.HasNext;
        HasPreviousTrack = _playlistService.HasPrevious;
        OnPropertyChanged(nameof(HasPlaylistItems));
        OnPropertyChanged(nameof(IsPlaylistEmpty));
    }

    private void NotifyDerivedProperties()
    {
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(HasActiveMedia));
        OnPropertyChanged(nameof(IsIdleOverlayVisible));
        OnPropertyChanged(nameof(IsPlaybackIslandVisible));
        OnPropertyChanged(nameof(IsTitleBarBlurEnabled));
        OnPropertyChanged(nameof(IsPlaybackBlurEnabled));
        OnPropertyChanged(nameof(IsPlaylistDrawerBlurEnabled));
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
        long observedGeneration = Volatile.Read(ref _loadGeneration);

        Dispatcher.UIThread.Post(() =>
        {
            PlaybackState = state;
            if (state == PlaybackState.Idle)
            {
                DisplayTitle = "AvioX";
                WindowTitle = "AvioX";
            }
            else if (state == PlaybackState.Paused)
            {
                _ = SaveCurrentPositionAsync();
            }
            else if (state == PlaybackState.Ended)
            {
                HandlePlaybackEnded(observedGeneration);
            }
        });
    }

    private void HandlePlaybackEnded(long endedGeneration)
    {
        // Guard against manual track-switch races so switching tracks never double-advances.
        if (endedGeneration != Volatile.Read(ref _loadGeneration) ||
            _lastHandledEndGeneration == endedGeneration)
        {
            return;
        }

        _lastHandledEndGeneration = endedGeneration;
        _ = HandlePlaybackEndedAsync();
    }

    private async Task HandlePlaybackEndedAsync()
    {
        await SaveCurrentPositionAsync(treatAsCompleted: true);

        if (_playlistService.RepeatMode == RepeatMode.RepeatOne ||
            CurrentSettings.EndOfPlaybackAction == EndOfPlaybackAction.Repeat)
        {
            await _mediaEngine.SeekAsync(TimeSpan.Zero);
            await _mediaEngine.PlayAsync();
            return;
        }

        if (CurrentSettings.EndOfPlaybackAction == EndOfPlaybackAction.PlayNext)
        {
            await MoveNextTrackAsync(isAutoAdvance: true);
        }
    }

    private void OnEnginePositionChanged(object? sender, TimeSpan position)
    {
        if (PlaybackState == PlaybackState.Playing &&
            DateTimeOffset.UtcNow - _lastResumeSaveUtc >= PeriodicResumeSaveInterval)
        {
            _lastResumeSaveUtc = DateTimeOffset.UtcNow;
            _ = SaveCurrentPositionAsync();
        }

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
