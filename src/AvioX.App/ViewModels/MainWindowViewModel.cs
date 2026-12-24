using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using AvioX.App.DesignSystem.Controls;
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
    public static readonly TimeSpan HiddenHudPositionThrottleInterval = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan AudioStateSaveDebounceInterval = TimeSpan.FromMilliseconds(400);

    private static readonly TimeSpan PeriodicResumeSaveInterval = TimeSpan.FromSeconds(10);

    private readonly ISettingsStore _settingsStore;
    private readonly IMediaEngine _mediaEngine;
    private readonly IPlaylistService _playlistService;
    private readonly IResumeStore _resumeStore;
    private readonly IUpdateService? _updateService;
    private readonly IThumbnailProvider? _thumbnailProvider;
    private readonly TimeProvider _timeProvider;
    private readonly AutoHideController _autoHideController;
    private readonly ResumePromptController _resumePromptController;
    private readonly AbLoopStateMachine _abLoop = new();
    private readonly ITimer _audioStateSaveTimer;
    private readonly Lock _audioStatePersistGate = new();
    private AppSettings _lastAppliedEngineSettings;
    private bool _hasPendingAudioStateSave;
    private int _pendingSavedVolume;
    private bool _pendingSavedIsMuted;

    private long _loadGeneration;
    private long _lastHandledEndGeneration = -1;
    private DateTimeOffset _lastResumeSaveUtc = DateTimeOffset.MinValue;
    private double _pendingPositionSeconds;
    private int _positionDispatchPending;
    private int _hasUnappliedPosition;
    private bool _isHudVisible = true;
    private long _lastPositionUiUpdateTicks = DateTimeOffset.MinValue.UtcTicks;
    private long _lastFormattedPositionSecond = -1;
    private long _lastFormattedDurationSecond = -1;
    private bool _lastFormattedForceHours;
    private int? _videoSubtitleScaleOverride;
    private int? _videoSubtitlePositionOverride;
    private double _viewportHeightDip = SubtitleAutoLiftCalculator.MpvReferenceHeight;
    private int _lastAppliedSubtitleMarginY = -1;
    private List<string>? _pendingExternalSubtitlesAfterLoad;
    private long _pendingExternalSubtitlesGeneration = -1;
    private int _statsRefreshInFlight;
    private volatile bool _disposed;

    [ObservableProperty]
    private string _windowTitle = "AvioX";

    [ObservableProperty]
    private string _displayTitle = "AvioX";

    [ObservableProperty]
    private GlassTransparencyMode _glassTransparency = GlassTransparencyMode.Default;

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
    private bool _volumeBoostEnabled;

    [ObservableProperty]
    private bool _isMuted;

    [ObservableProperty]
    private bool _enableStableVolume;

    [ObservableProperty]
    private int _activeSubtitleScalePercent = 100;

    [ObservableProperty]
    private int _activeSubtitlePosition = AppSettings.DefaultSubtitlePosition;

    [ObservableProperty]
    private bool _hasPerVideoSubtitleOverride;

    [ObservableProperty]
    private bool _isStatusPillBlurActive;

    [ObservableProperty]
    private bool _isHoldSpeedPillBlurActive;

    [ObservableProperty]
    private VideoTransformState _videoTransform = VideoTransformState.Default;

    [ObservableProperty]
    private bool _isSubtitleVisible = true;

    [ObservableProperty]
    private int? _primarySubtitleTrackId;

    [ObservableProperty]
    private int? _secondarySubtitleTrackId;

    [ObservableProperty]
    private SyncDelayState _syncDelay = SyncDelayState.Zero;

    [ObservableProperty]
    private bool _isResumePromptVisible;

    [ObservableProperty]
    private bool _isResumePromptBlurActive;

    [ObservableProperty]
    private string _resumePromptMessage = string.Empty;

    [ObservableProperty]
    private double _speed = 1.0;

    [ObservableProperty]
    private string _speedLabel = "1x";

    [ObservableProperty]
    private bool _showChapterMarkers = true;

    [ObservableProperty]
    private bool _seekbarThumbnailPreview = true;

    [ObservableProperty]
    private int _videoDisplayWidth;

    [ObservableProperty]
    private int _videoDisplayHeight;

    [ObservableProperty]
    private bool _showSpeedBadge = true;

    [ObservableProperty]
    private bool _showResolutionBadge = true;

    [ObservableProperty]
    private bool _showHdrBadge = true;

    [ObservableProperty]
    private int _videoWidth;

    [ObservableProperty]
    private int _videoHeight;

    [ObservableProperty]
    private bool _isHdrContent;

    [ObservableProperty]
    private IReadOnlyList<ChapterInfo> _chapters = Array.Empty<ChapterInfo>();

    [ObservableProperty]
    private double? _loopPointASeconds;

    [ObservableProperty]
    private double? _loopPointBSeconds;

    [ObservableProperty]
    private IReadOnlyList<MediaTrack> _audioTracks = Array.Empty<MediaTrack>();

    [ObservableProperty]
    private IReadOnlyList<MediaTrack> _subtitleTracks = Array.Empty<MediaTrack>();

    [ObservableProperty]
    private bool _areControlsVisible = true;

    [ObservableProperty]
    private bool _isControlsBlurActive = true;

    [ObservableProperty]
    private bool _isCursorHidden;

    [ObservableProperty]
    private bool _isPlaylistDrawerOpen;

    [ObservableProperty]
    private bool _isPlaylistDrawerBlurActive;

    [ObservableProperty]
    private bool _isOverlayMenuOpen;

    [ObservableProperty]
    private bool _isSettingsOpen;

    [ObservableProperty]
    private bool _isHardwareDecodingActive;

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

    [ObservableProperty]
    private bool _isUpdateAvailable;

    [ObservableProperty]
    private bool _isStatsOverlayVisible;

    [ObservableProperty]
    private string _statsCodecResolution = "—";

    [ObservableProperty]
    private string _statsHwdec = "—";

    [ObservableProperty]
    private string _statsHdrToneMapping = "—";

    [ObservableProperty]
    private string _statsFps = "—";

    [ObservableProperty]
    private string _statsDroppedFrames = "0";

    public MainWindowViewModel(
        ISettingsStore settingsStore,
        IMediaEngine mediaEngine,
        IPlaylistService playlistService,
        IResumeStore resumeStore,
        IUpdateService? updateService = null,
        TimeProvider? timeProvider = null,
        IThumbnailProvider? thumbnailProvider = null)
    {
        _settingsStore = settingsStore;
        _mediaEngine = mediaEngine;
        _playlistService = playlistService;
        _resumeStore = resumeStore;
        _updateService = updateService;
        _thumbnailProvider = thumbnailProvider;
        _timeProvider = timeProvider ?? TimeProvider.System;

        AppSettings settings = _settingsStore.Current.Normalize();
        _glassTransparency = settings.GlassTransparency;
        GlassSurface.SetGlobalTransparencyMode(settings.GlassTransparency);
        _volumeBoostEnabled = settings.VolumeBoostEnabled;
        _maxVolume = settings.EffectiveMaxVolumePercent;
        _volume = settings.Volume;
        _isMuted = settings.IsMuted;
        _pendingSavedVolume = settings.Volume;
        _pendingSavedIsMuted = settings.IsMuted;
        _lastAppliedEngineSettings = NormalizeForEngineComparison(settings);
        _enableStableVolume = settings.EnableStableVolume;
        _activeSubtitleScalePercent = settings.SubtitleFontScalePercent;
        _activeSubtitlePosition = AppSettings.DefaultSubtitlePosition;
        _showChapterMarkers = settings.ShowChapterMarkers;
        _seekbarThumbnailPreview = settings.SeekbarThumbnailPreview;
        _showSpeedBadge = settings.ShowSpeedBadge;
        _showResolutionBadge = settings.ShowResolutionBadge;
        _showHdrBadge = settings.ShowHdrBadge;
        _activeBackendLabel = RenderingBackendResolver.ToDisplayLabel(App.ActiveRenderingBackend);

        _audioStateSaveTimer = _timeProvider.CreateTimer(
            OnAudioStateSaveTimerElapsed,
            state: null,
            dueTime: Timeout.InfiniteTimeSpan,
            period: Timeout.InfiniteTimeSpan);

        _autoHideController = new AutoHideController
        {
            AutoHideDelaySeconds = settings.ControlsAutoHideSeconds
        };
        _autoHideController.VisibilityChanged += OnAutoHideVisibilityChanged;

        _resumePromptController = new ResumePromptController(_timeProvider);
        _resumePromptController.StateChanged += OnResumePromptStateChanged;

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
        _mediaEngine.VideoInfoChanged += OnEngineVideoInfoChanged;
        _mediaEngine.MediaTitleChanged += OnEngineMediaTitleChanged;
        _mediaEngine.HardwareDecodingChanged += OnEngineHardwareDecodingChanged;
        _mediaEngine.SubtitleVisibilityChanged += OnEngineSubtitleVisibilityChanged;
        _mediaEngine.PlaybackError += OnEnginePlaybackError;

        _isSubtitleVisible = _mediaEngine.IsSubtitleVisible;
        _isHardwareDecodingActive = CurrentSettings.HardwareDecodingMode != HardwareDecodingMode.Software;

        if (_updateService is not null)
        {
            _isUpdateAvailable = _updateService.IsUpdateAvailable;
            _updateService.StatusChanged += OnUpdateServiceStatusChanged;
        }
    }

    public AutoHideController AutoHide => _autoHideController;

    public ResumePromptController ResumePrompt => _resumePromptController;

    public IThumbnailProvider? ThumbnailProvider => _thumbnailProvider;

    public bool HasVideoTrack => HasActiveMedia && VideoDisplayWidth > 0 && VideoDisplayHeight > 0;

    public ThumbnailDisplaySize GetThumbnailDisplaySize()
    {
        return ThumbnailLayoutCalculator.CalculateDisplaySize(VideoDisplayWidth, VideoDisplayHeight);
    }

    public string? CurrentLocalFilePath =>
        _mediaEngine.CurrentSource is LocalFileSource localFile ? localFile.FilePath : null;

    public AppSettings CurrentSettings => _settingsStore.Current.Normalize();

    public ObservableCollection<PlaylistRowViewModel> PlaylistItems { get; } = [];

    public string IdleHeadline { get; } = "AvioX";

    public string IdleSubtitle { get; } = "Drop a video file here or press Ctrl+O to play";

    public bool IsPlaying => PlaybackState is PlaybackState.Playing or PlaybackState.Buffering;

    public bool HasActiveMedia => PlaybackState != PlaybackState.Idle && !IsMpvMissing;

    public bool IsIdleOverlayVisible => PlaybackState == PlaybackState.Idle && !IsMpvMissing;

    public bool IsPlaybackIslandVisible => HasActiveMedia;

    public bool IsGlassEffectEnabled => GlassTransparency != GlassTransparencyMode.Off;

    public bool IsTitleBarBlurEnabled => IsGlassEffectEnabled && IsControlsBlurActive;

    public bool IsPlaybackBlurEnabled => IsGlassEffectEnabled && IsControlsBlurActive && IsPlaybackIslandVisible;

    public bool IsPlaylistDrawerBlurEnabled => IsGlassEffectEnabled && IsPlaylistDrawerBlurActive;

    public bool IsOverlayMenuBlurEnabled => IsGlassEffectEnabled && IsOverlayMenuOpen;

    public bool IsStatsOverlayBlurEnabled => IsGlassEffectEnabled && IsStatsOverlayVisible;

    public bool IsStatusPillBlurEnabled => IsGlassEffectEnabled && IsStatusPillBlurActive;

    public bool IsHoldSpeedPillBlurEnabled => IsGlassEffectEnabled && IsHoldSpeedPillBlurActive;

    public bool IsResumePromptBlurEnabled => IsGlassEffectEnabled && IsResumePromptBlurActive;

    public bool HasVideoTransformOverride => !VideoTransform.IsDefault;

    public bool HasSyncDelay => SyncDelay.HasAnyDelay;

    public string SubtitleDelayLabel => SyncDelayState.FormatSubtitleDelay(SyncDelay.SubtitleDelayMs);

    public string AudioDelayLabel => SyncDelayState.FormatAudioDelay(SyncDelay.AudioDelayMs);

    public bool ShowPrevNextControls => PlaylistItems.Count > 1;

    public string HardwareDecodingLabel => IsHardwareDecodingActive ? "HW" : "SW";

    public string SpeedTooltip => $"Speed ({SpeedLabel})";

    public string SpeedBadgeLabel => VideoBadgeFormatter.FormatSpeedBadge(SpeedLabel);

    public string ResolutionBadgeLabel => VideoBadgeFormatter.FormatResolutionBadge(VideoWidth, VideoHeight);

    public bool IsDecoderBadgeVisible => HasActiveMedia;

    public bool IsSpeedBadgeVisible => ShowSpeedBadge && HasActiveMedia;

    public bool IsResolutionBadgeVisible =>
        ShowResolutionBadge && HasActiveMedia && !string.IsNullOrEmpty(ResolutionBadgeLabel);

    public bool IsHdrBadgeVisible => ShowHdrBadge && HasActiveMedia && IsHdrContent;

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

    public event EventHandler<SystemMediaTransportState>? TransportStateChanged;

    public event EventHandler<RepeatMode>? RepeatModeVisualChanged;

    public event EventHandler<string>? ExternalSubtitleLoaded;

    public event EventHandler? SubtitleStateChanged;

    public async Task OpenPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || IsMpvMissing)
        {
            return;
        }

        DroppedMediaClassification classification = DroppedMediaClassifier.Classify(paths);
        if (!classification.HasMedia && !classification.HasSubtitles)
        {
            return;
        }

        if (classification.IsSubtitlesOnly)
        {
            await AddExternalSubtitlesAsync(classification.SubtitlePaths);
            return;
        }

        if (classification.MediaPaths.Count == 1)
        {
            await OpenSingleVideoAsync(classification.MediaPaths[0]);
        }
        else if (classification.MediaPaths.Count > 1)
        {
            await OpenVideoListAsync(classification.MediaPaths);
        }

        if (classification.HasSubtitles)
        {
            long loadGen = Volatile.Read(ref _loadGeneration);
            if (HasActiveMedia && PlaybackState is not PlaybackState.Loading)
            {
                await AddExternalSubtitlesAsync(classification.SubtitlePaths);
            }
            else
            {
                _pendingExternalSubtitlesAfterLoad = [.. classification.SubtitlePaths];
                _pendingExternalSubtitlesGeneration = loadGen;
            }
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

    public Task AddExternalSubtitleAsync(string filePath)
    {
        return AddExternalSubtitlesAsync([filePath]);
    }

    public async Task AddExternalSubtitlesAsync(IReadOnlyList<string> filePaths)
    {
        if (filePaths.Count == 0 || !HasActiveMedia)
        {
            return;
        }

        List<string> attached = [];
        bool restoredVisibility = false;

        try
        {
            for (int i = 0; i < filePaths.Count; i++)
            {
                string candidate = filePaths[i];
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    continue;
                }

                if (!IsSubtitleVisible && !restoredVisibility)
                {
                    await SetSubtitleVisibilityAsync(true);
                    restoredVisibility = true;
                }

                await _mediaEngine.AddExternalSubtitleAsync(candidate);
                attached.Add(candidate.Trim());
            }

            if (attached.Count > 0)
            {
                _autoHideController.NotifyUserActivity();
                ExternalSubtitleLoaded?.Invoke(this, DroppedMediaClassifier.FormatLoadedSubtitlesOsd(attached));
                SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
            }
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

        if (IsPlaying)
        {
            await _mediaEngine.PauseAsync();
        }
        else if (PlaybackState == PlaybackState.Ended)
        {
            await _mediaEngine.SeekAsync(TimeSpan.Zero);
            await _mediaEngine.PlayAsync();
        }
        else
        {
            await _mediaEngine.PlayAsync();
        }
    }

    public async Task PlayAsync()
    {
        if (!HasActiveMedia || IsPlaying)
        {
            return;
        }

        if (PlaybackState == PlaybackState.Ended)
        {
            await _mediaEngine.SeekAsync(TimeSpan.Zero);
        }

        await _mediaEngine.PlayAsync();
    }

    public Task PauseAsync()
    {
        return PauseIfPlayingAsync();
    }

    public async Task PauseIfPlayingAsync()
    {
        if (IsPlaying)
        {
            await _mediaEngine.PauseAsync();
        }
    }

    public async Task HandleSystemMediaCommandAsync(SystemMediaCommand command)
    {
        switch (command)
        {
            case SystemMediaCommand.Play:
                await PlayAsync();
                break;

            case SystemMediaCommand.Pause:
                await PauseAsync();
                break;

            case SystemMediaCommand.TogglePlayPause:
                await TogglePlayPauseAsync();
                break;

            case SystemMediaCommand.Stop:
                await PauseAsync();
                break;

            case SystemMediaCommand.Next:
                if (HasNextTrack)
                {
                    await MoveNextTrackAsync();
                }

                break;

            case SystemMediaCommand.Previous:
                if (HasPreviousTrack)
                {
                    await MovePreviousTrackAsync();
                }

                break;
        }
    }

    public SystemMediaTransportState BuildTransportState()
    {
        string? title = !string.IsNullOrWhiteSpace(_mediaEngine.MediaTitle)
            ? _mediaEngine.MediaTitle
            : HasActiveMedia
                ? DisplayTitle
                : null;

        return SystemMediaTransportState.FromPlayback(
            PlaybackState,
            title,
            _mediaEngine.CurrentSource,
            HasNextTrack,
            HasPreviousTrack,
            IsMpvMissing);
    }

    public async Task AcceptResumePromptAsync()
    {
        TimeSpan? target = _resumePromptController.AcceptResume();
        if (target.HasValue && HasActiveMedia)
        {
            await SeekToSecondsAsync(target.Value.TotalSeconds);
        }
    }

    public void DismissResumePrompt()
    {
        _resumePromptController.Dismiss();
    }

    public Task SeekToSecondsAsync(double seconds)
    {
        if (!HasActiveMedia)
        {
            return Task.CompletedTask;
        }

        _resumePromptController.NotifyManualSeek();

        double clamped = DurationSeconds > 0
            ? Math.Clamp(seconds, 0.0, DurationSeconds)
            : Math.Max(0.0, seconds);

        Volatile.Write(ref _pendingPositionSeconds, clamped);
        Volatile.Write(ref _hasUnappliedPosition, 0);
        Interlocked.Exchange(ref _lastPositionUiUpdateTicks, _timeProvider.GetUtcNow().UtcTicks);
        PositionSeconds = clamped;
        UpdateFormattedTimestamps();
        return _mediaEngine.SeekAsync(TimeSpan.FromSeconds(clamped));
    }

    public Task SeekRelativeAsync(double deltaSeconds)
    {
        return SeekToSecondsAsync(GetLatestPositionSeconds() + deltaSeconds);
    }

    public async Task<string?> SeekToPercentageDigitAsync(int digit)
    {
        if (!HasActiveMedia)
        {
            return null;
        }

        TimeSpan duration = TimeSpan.FromSeconds(DurationSeconds);
        TimeSpan? target = PercentageSeekCalculator.CalculateTarget(digit, duration);
        if (!target.HasValue)
        {
            return null;
        }

        await SeekToSecondsAsync(target.Value.TotalSeconds);
        return PercentageSeekCalculator.FormatOsd(digit, target.Value, duration);
    }

    public async Task StepFrameAsync(bool forward)
    {
        if (!HasActiveMedia)
        {
            return;
        }

        _resumePromptController.NotifyManualSeek();
        await _mediaEngine.StepFrameAsync(forward);
        PlaybackState = PlaybackState.Paused;
        SynchronizePositionFromPending();
    }

    public async Task<ChapterInfo?> SeekPreviousChapterAsync()
    {
        if (!HasActiveMedia || Chapters.Count == 0)
        {
            return null;
        }

        ChapterInfo? target = ChapterNavigator.GetPreviousChapter(Chapters, TimeSpan.FromSeconds(GetLatestPositionSeconds()));
        if (target is null)
        {
            return null;
        }

        await SeekToSecondsAsync(target.StartTime.TotalSeconds);
        return target;
    }

    public async Task<ChapterInfo?> SeekNextChapterAsync()
    {
        if (!HasActiveMedia || Chapters.Count == 0)
        {
            return null;
        }

        ChapterInfo? target = ChapterNavigator.GetNextChapter(Chapters, TimeSpan.FromSeconds(GetLatestPositionSeconds()));
        if (target is null)
        {
            return null;
        }

        await SeekToSecondsAsync(target.StartTime.TotalSeconds);
        return target;
    }

    public async Task<string?> CycleAbLoopAsync()
    {
        if (!HasActiveMedia || DurationSeconds <= 0.0)
        {
            return null;
        }

        AbLoopTransition transition = _abLoop.Cycle(GetLatestPositionSeconds());
        LoopPointASeconds = transition.PointASeconds;
        LoopPointBSeconds = transition.PointBSeconds;

        TimeSpan? pointA = transition.PointASeconds.HasValue
            ? TimeSpan.FromSeconds(transition.PointASeconds.Value)
            : null;
        TimeSpan? pointB = transition.PointBSeconds.HasValue
            ? TimeSpan.FromSeconds(transition.PointBSeconds.Value)
            : null;

        await _mediaEngine.SetAbLoopAsync(pointA, pointB);
        return transition.StatusMessage;
    }

    public void ClearAbLoopState()
    {
        _abLoop.Reset();
        LoopPointASeconds = null;
        LoopPointBSeconds = null;
    }

    public Task SetVolumeAsync(double volumePercent)
    {
        double clamped = Math.Clamp(volumePercent, 0.0, MaxVolume);
        Volume = clamped;
        TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
        ScheduleAudioStatePersistence(clamped, IsMuted);
        return _mediaEngine.SetVolumeAsync(clamped);
    }

    public Task AdjustVolumeAsync(double deltaPercent)
    {
        return SetVolumeAsync(Volume + deltaPercent);
    }

    public Task ToggleMuteAsync()
    {
        bool nextMuted = !IsMuted;
        IsMuted = nextMuted;
        TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
        ScheduleAudioStatePersistence(Volume, nextMuted);
        return _mediaEngine.SetMutedAsync(nextMuted);
    }

    public async Task FlushPendingAudioStateAsync(CancellationToken cancellationToken = default)
    {
        int targetVolume;
        bool targetMuted;

        lock (_audioStatePersistGate)
        {
            if (!_hasPendingAudioStateSave)
            {
                return;
            }

            _hasPendingAudioStateSave = false;
            targetVolume = _pendingSavedVolume;
            targetMuted = _pendingSavedIsMuted;
            _audioStateSaveTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        AppSettings current = _settingsStore.Current.Normalize();
        AppSettings updated = (current with
        {
            Volume = targetVolume,
            IsMuted = targetMuted
        }).Normalize();

        if (updated == current)
        {
            return;
        }

        try
        {
            await _settingsStore.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // Non-fatal persistence failure; never interrupt playback or shutdown.
        }
    }

    public Task SetSpeedAsync(double speed)
    {
        return _mediaEngine.SetSpeedAsync(speed);
    }

    public Task CycleVideoRotationAsync()
    {
        return ApplyVideoTransformAsync(VideoTransform.RotateClockwise90());
    }

    public Task SetHorizontalFlipAsync(bool enabled)
    {
        VideoTransformState next = VideoTransform.Normalize() with { IsHorizontallyFlipped = enabled };
        return ApplyVideoTransformAsync(next);
    }

    public Task SetVideoAspectRatioAsync(VideoAspectRatioPreset preset)
    {
        return ApplyVideoTransformAsync(VideoTransform.WithAspectRatio(preset));
    }

    public Task SetVideoZoomModeAsync(VideoZoomMode mode)
    {
        return ApplyVideoTransformAsync(VideoTransform.WithZoomMode(mode));
    }

    public Task ResetVideoTransformAsync()
    {
        return ApplyVideoTransformAsync(VideoTransformState.Default);
    }

    private Task ApplyVideoTransformAsync(VideoTransformState next)
    {
        if (!HasActiveMedia)
        {
            return Task.CompletedTask;
        }

        VideoTransformState normalized = next.Normalize();
        VideoTransform = normalized;
        return _mediaEngine.SetVideoTransformAsync(normalized);
    }

    public Task StepSubtitleDelayAsync(int steps)
    {
        if (!HasActiveMedia)
        {
            return Task.CompletedTask;
        }

        SyncDelayState next = SyncDelay.StepSubtitle(steps);
        SyncDelay = next;
        SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
        return _mediaEngine.SetSubtitleDelayAsync(next.SubtitleDelaySeconds);
    }

    public Task ResetSubtitleDelayAsync()
    {
        if (!HasActiveMedia)
        {
            return Task.CompletedTask;
        }

        SyncDelayState next = SyncDelay.ResetSubtitle();
        SyncDelay = next;
        SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
        return _mediaEngine.SetSubtitleDelayAsync(0.0);
    }

    public Task StepAudioDelayAsync(int steps)
    {
        if (!HasActiveMedia)
        {
            return Task.CompletedTask;
        }

        SyncDelayState next = SyncDelay.StepAudio(steps);
        SyncDelay = next;
        SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
        return _mediaEngine.SetAudioDelayAsync(next.AudioDelaySeconds);
    }

    public Task ResetAudioDelayAsync()
    {
        if (!HasActiveMedia)
        {
            return Task.CompletedTask;
        }

        SyncDelayState next = SyncDelay.ResetAudio();
        SyncDelay = next;
        SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
        return _mediaEngine.SetAudioDelayAsync(0.0);
    }

    public async Task ResetAllSyncDelaysAsync()
    {
        if (!HasActiveMedia)
        {
            return;
        }

        SyncDelay = SyncDelayState.Zero;
        SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
        await _mediaEngine.SetSubtitleDelayAsync(0.0);
        await _mediaEngine.SetAudioDelayAsync(0.0);
    }

    public Task ToggleSubtitleVisibilityAsync()
    {
        return SetSubtitleVisibilityAsync(!IsSubtitleVisible);
    }

    public Task SetSubtitleVisibilityAsync(bool isVisible)
    {
        IsSubtitleVisible = isVisible;
        SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
        return _mediaEngine.SetSubtitleVisibilityAsync(isVisible);
    }

    public void UpdateViewportHeight(double viewportHeightDip)
    {
        if (double.IsNaN(viewportHeightDip) || double.IsInfinity(viewportHeightDip) || viewportHeightDip <= 0.0)
        {
            return;
        }

        _viewportHeightDip = viewportHeightDip;
        ApplyEffectiveSubtitleMargin(force: false);
    }

    public int GetEffectiveSubtitleMarginY()
    {
        bool isHudVisible = HasActiveMedia && AreControlsVisible && IsPlaybackIslandVisible;
        return SubtitleAutoLiftCalculator.CalculateEffectiveMarginY(
            CurrentSettings.SubtitleVerticalMarginPercent,
            isHudVisible,
            _viewportHeightDip,
            IsFullscreen);
    }

    private void ApplyEffectiveSubtitleMargin(bool force = false)
    {
        int effectiveMarginY = GetEffectiveSubtitleMarginY();
        if (!force && effectiveMarginY == _lastAppliedSubtitleMarginY)
        {
            return;
        }

        _lastAppliedSubtitleMarginY = effectiveMarginY;
        _ = _mediaEngine.SetSubtitleMarginYAsync(effectiveMarginY);
    }

    public async Task SetStableVolumeAsync(bool enabled)
    {
        EnableStableVolume = enabled;
        AppSettings updated = _settingsStore.Current.Normalize() with
        {
            EnableStableVolume = enabled
        };
        await _settingsStore.SaveAsync(updated).ConfigureAwait(false);
    }

    public async Task SetVolumeBoostAsync(bool enabled)
    {
        VolumeBoostEnabled = enabled;
        int targetMax = enabled ? AppSettings.BoostedMaxVolumePercent : AppSettings.StandardMaxVolumePercent;
        MaxVolume = targetMax;

        if (!enabled && Volume > AppSettings.StandardMaxVolumePercent)
        {
            Volume = AppSettings.StandardMaxVolumePercent;
            TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
            await _mediaEngine.SetVolumeAsync(AppSettings.StandardMaxVolumePercent).ConfigureAwait(false);
        }

        int roundedVolume = (int)Math.Clamp(Math.Round(Volume, MidpointRounding.AwayFromZero), 0, targetMax);
        lock (_audioStatePersistGate)
        {
            _hasPendingAudioStateSave = false;
            _pendingSavedVolume = roundedVolume;
            _pendingSavedIsMuted = IsMuted;
            _audioStateSaveTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        AppSettings updated = (_settingsStore.Current.Normalize() with
        {
            VolumeBoostEnabled = enabled,
            Volume = roundedVolume,
            IsMuted = IsMuted
        }).Normalize();
        await _settingsStore.SaveAsync(updated).ConfigureAwait(false);
    }

    public async Task StepActiveSubtitleScaleAsync(int deltaPercent)
    {
        if (!HasActiveMedia)
        {
            return;
        }

        int current = ActiveSubtitleScalePercent;
        int next = Math.Clamp(
            current + deltaPercent,
            AppSettings.MinPerVideoSubtitleScalePercent,
            AppSettings.MaxPerVideoSubtitleScalePercent);
        if (next == current)
        {
            return;
        }

        int globalDefault = CurrentSettings.SubtitleFontScalePercent;
        _videoSubtitleScaleOverride = next == globalDefault ? null : next;
        SyncActiveSubtitleAppearanceProperties();

        await _mediaEngine.SetSubtitleScaleAsync(next / 100.0).ConfigureAwait(false);
        await PersistPerVideoSubtitleOverridesAsync().ConfigureAwait(false);
    }

    public async Task StepActiveSubtitlePositionAsync(int deltaPosition)
    {
        if (!HasActiveMedia)
        {
            return;
        }

        int current = ActiveSubtitlePosition;
        int next = Math.Clamp(
            current + deltaPosition,
            AppSettings.MinSubtitlePosition,
            AppSettings.MaxSubtitlePosition);
        if (next == current)
        {
            return;
        }

        _videoSubtitlePositionOverride = next == AppSettings.DefaultSubtitlePosition ? null : next;
        SyncActiveSubtitleAppearanceProperties();

        await _mediaEngine.SetSubtitlePositionAsync(next).ConfigureAwait(false);
        await PersistPerVideoSubtitleOverridesAsync().ConfigureAwait(false);
    }

    public async Task ResetActiveSubtitleAppearanceAsync()
    {
        if (!HasActiveMedia)
        {
            return;
        }

        _videoSubtitleScaleOverride = null;
        _videoSubtitlePositionOverride = null;
        SyncActiveSubtitleAppearanceProperties();

        await _mediaEngine.SetSubtitleScaleAsync(ActiveSubtitleScalePercent / 100.0).ConfigureAwait(false);
        await _mediaEngine.SetSubtitlePositionAsync(ActiveSubtitlePosition).ConfigureAwait(false);
        await PersistPerVideoSubtitleOverridesAsync().ConfigureAwait(false);
    }

    private Task PersistPerVideoSubtitleOverridesAsync()
    {
        ResumeEntry? snapshot = TryCaptureResumeSnapshot(treatAsCompleted: false, forceForSubtitleOverride: true);
        return SaveResumeSnapshotAsync(snapshot);
    }

    private void SyncActiveSubtitleAppearanceProperties()
    {
        ActiveSubtitleScalePercent = _videoSubtitleScaleOverride ?? CurrentSettings.SubtitleFontScalePercent;
        ActiveSubtitlePosition = _videoSubtitlePositionOverride ?? AppSettings.DefaultSubtitlePosition;
        HasPerVideoSubtitleOverride = _videoSubtitleScaleOverride.HasValue || _videoSubtitlePositionOverride.HasValue;
    }

    public Task SelectAudioTrackAsync(int? trackId)
    {
        return _mediaEngine.SelectTrackAsync(TrackType.Audio, trackId);
    }

    public async Task SelectSubtitleTrackAsync(int? trackId)
    {
        if (trackId.HasValue && SecondarySubtitleTrackId == trackId)
        {
            SecondarySubtitleTrackId = null;
            await _mediaEngine.SelectSecondarySubtitleTrackAsync(null);
        }

        PrimarySubtitleTrackId = trackId;
        await _mediaEngine.SelectTrackAsync(TrackType.Subtitle, trackId);
        SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task SelectSecondarySubtitleTrackAsync(int? trackId)
    {
        int? resolved = null;
        if (trackId is > 0 && trackId != PrimarySubtitleTrackId)
        {
            for (int i = 0; i < SubtitleTracks.Count; i++)
            {
                if (SubtitleTracks[i].Id == trackId.Value)
                {
                    resolved = trackId;
                    break;
                }
            }
        }

        SecondarySubtitleTrackId = resolved;
        SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
        return _mediaEngine.SelectSecondarySubtitleTrackAsync(resolved);
    }

    public ResumeEntry? TryCaptureResumeSnapshot(bool treatAsCompleted = false, bool forceForSubtitleOverride = false)
    {
        bool resumePersistenceEnabled = CurrentSettings.ResumePlayback != ResumePlaybackMode.Off;
        bool hasSubtitleOverride = _videoSubtitleScaleOverride.HasValue || _videoSubtitlePositionOverride.HasValue;

        if (!resumePersistenceEnabled && !hasSubtitleOverride && !forceForSubtitleOverride)
        {
            return null;
        }

        IMediaSource? source = _mediaEngine.CurrentSource;
        if (source is null)
        {
            return null;
        }

        TimeSpan duration = _mediaEngine.Duration;
        TimeSpan position = !resumePersistenceEnabled
            ? TimeSpan.Zero
            : treatAsCompleted && duration > TimeSpan.Zero
                ? duration
                : _resumePromptController.IsVisible && _resumePromptController.TargetPosition.HasValue
                    ? _resumePromptController.TargetPosition.Value
                    : _mediaEngine.Position;

        _lastResumeSaveUtc = DateTimeOffset.UtcNow;
        return new ResumeEntry(
            SourceKey: source.SourceKey,
            Position: position,
            Duration: duration,
            UpdatedAtUtc: _lastResumeSaveUtc,
            SubtitleScalePercent: _videoSubtitleScaleOverride,
            SubtitlePosition: _videoSubtitlePositionOverride);
    }

    public async Task SaveResumeSnapshotAsync(ResumeEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        try
        {
            await _resumeStore.SaveAsync(entry).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-fatal persistence error; never interrupt playback.
        }
    }

    public Task SaveCurrentPositionAsync(bool treatAsCompleted = false)
    {
        ResumeEntry? entry = TryCaptureResumeSnapshot(treatAsCompleted);
        return SaveResumeSnapshotAsync(entry);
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
        _audioStateSaveTimer.Dispose();
        _resumePromptController.StateChanged -= OnResumePromptStateChanged;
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
        _mediaEngine.VideoInfoChanged -= OnEngineVideoInfoChanged;
        _mediaEngine.MediaTitleChanged -= OnEngineMediaTitleChanged;
        _mediaEngine.HardwareDecodingChanged -= OnEngineHardwareDecodingChanged;
        _mediaEngine.SubtitleVisibilityChanged -= OnEngineSubtitleVisibilityChanged;
        _mediaEngine.PlaybackError -= OnEnginePlaybackError;
        if (_updateService is not null)
        {
            _updateService.StatusChanged -= OnUpdateServiceStatusChanged;
        }
    }

    private void OnUpdateServiceStatusChanged(object? sender, UpdateStatusSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        bool available = snapshot.State is UpdateState.UpdateAvailable or UpdateState.ReadyToRestart;
        if (Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            IsUpdateAvailable = available;
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    IsUpdateAvailable = available;
                }
            });
        }
    }

    partial void OnPlaybackStateChanged(PlaybackState value)
    {
        _autoHideController.PlaybackState = value;
        NotifyDerivedProperties();
        ApplyEffectiveSubtitleMargin(force: false);
        TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
        NotifyTransportStateChanged();
    }

    partial void OnDisplayTitleChanged(string value)
    {
        NotifyTransportStateChanged();
    }

    partial void OnGlassTransparencyChanged(GlassTransparencyMode value)
    {
        GlassSurface.SetGlobalTransparencyMode(value);
        OnPropertyChanged(nameof(IsGlassEffectEnabled));
        OnPropertyChanged(nameof(IsTitleBarBlurEnabled));
        OnPropertyChanged(nameof(IsPlaybackBlurEnabled));
        OnPropertyChanged(nameof(IsPlaylistDrawerBlurEnabled));
        OnPropertyChanged(nameof(IsOverlayMenuBlurEnabled));
        OnPropertyChanged(nameof(IsStatsOverlayBlurEnabled));
        OnPropertyChanged(nameof(IsStatusPillBlurEnabled));
        OnPropertyChanged(nameof(IsHoldSpeedPillBlurEnabled));
        OnPropertyChanged(nameof(IsResumePromptBlurEnabled));
    }

    partial void OnIsStatusPillBlurActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(IsStatusPillBlurEnabled));
    }

    partial void OnIsHoldSpeedPillBlurActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(IsHoldSpeedPillBlurEnabled));
    }

    partial void OnVideoTransformChanged(VideoTransformState value)
    {
        OnPropertyChanged(nameof(HasVideoTransformOverride));
    }

    partial void OnSyncDelayChanged(SyncDelayState value)
    {
        OnPropertyChanged(nameof(HasSyncDelay));
        OnPropertyChanged(nameof(SubtitleDelayLabel));
        OnPropertyChanged(nameof(AudioDelayLabel));
    }

    partial void OnIsResumePromptBlurActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(IsResumePromptBlurEnabled));
    }

    partial void OnIsStatsOverlayVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsStatsOverlayBlurEnabled));
        if (value)
        {
            RefreshPlaybackStats();
        }
    }

    partial void OnAreControlsVisibleChanged(bool value)
    {
        Volatile.Write(ref _isHudVisible, value);
        if (value)
        {
            IsControlsBlurActive = true;
            SynchronizePositionFromPending();
        }

        ApplyEffectiveSubtitleMargin(force: false);
    }

    partial void OnIsControlsBlurActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(IsTitleBarBlurEnabled));
        OnPropertyChanged(nameof(IsPlaybackBlurEnabled));
    }

    partial void OnIsPlaylistDrawerOpenChanged(bool value)
    {
        _autoHideController.IsDrawerOpen = value;
        if (value)
        {
            IsPlaylistDrawerBlurActive = true;
        }
    }

    partial void OnIsPlaylistDrawerBlurActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(IsPlaylistDrawerBlurEnabled));
    }

    partial void OnIsOverlayMenuOpenChanged(bool value)
    {
        _autoHideController.IsPopupOpen = value || IsSettingsOpen;
        OnPropertyChanged(nameof(IsOverlayMenuBlurEnabled));
    }

    partial void OnIsSettingsOpenChanged(bool value)
    {
        _autoHideController.IsPopupOpen = value || IsOverlayMenuOpen;
    }

    partial void OnIsHardwareDecodingActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(HardwareDecodingLabel));
    }

    partial void OnSpeedLabelChanged(string value)
    {
        OnPropertyChanged(nameof(SpeedTooltip));
        OnPropertyChanged(nameof(SpeedBadgeLabel));
    }

    partial void OnShowSpeedBadgeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSpeedBadgeVisible));
    }

    partial void OnShowResolutionBadgeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsResolutionBadgeVisible));
    }

    partial void OnShowHdrBadgeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsHdrBadgeVisible));
    }

    partial void OnVideoWidthChanged(int value)
    {
        OnPropertyChanged(nameof(ResolutionBadgeLabel));
        OnPropertyChanged(nameof(IsResolutionBadgeVisible));
    }

    partial void OnVideoHeightChanged(int value)
    {
        OnPropertyChanged(nameof(ResolutionBadgeLabel));
        OnPropertyChanged(nameof(IsResolutionBadgeVisible));
    }

    partial void OnIsHdrContentChanged(bool value)
    {
        OnPropertyChanged(nameof(IsHdrBadgeVisible));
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
        NotifyTransportStateChanged();
    }

    partial void OnStatusErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasStatusError));
    }

    partial void OnIsFullscreenChanged(bool value)
    {
        _autoHideController.IsFullscreen = value;
        ApplyEffectiveSubtitleMargin(force: false);
        TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
    }

    private async Task LoadPlaylistItemAsync(PlaylistItem item, bool respectResume = true)
    {
        if (IsMpvMissing)
        {
            return;
        }

        StatusErrorMessage = null;
        ClearAbLoopState();
        VideoTransform = VideoTransformState.Default;
        SyncDelay = SyncDelayState.Zero;
        PrimarySubtitleTrackId = null;
        SecondarySubtitleTrackId = null;
        _pendingExternalSubtitlesAfterLoad = null;
        _pendingExternalSubtitlesGeneration = -1;
        _resumePromptController.NotifyMediaChanged();
        _thumbnailProvider?.ClearMedia();
        _ = Interlocked.Increment(ref _loadGeneration);
        _lastResumeSaveUtc = DateTimeOffset.UtcNow;

        TimeSpan? startPosition = null;
        ResumeEntry? saved = null;
        try
        {
            saved = await _resumeStore.GetAsync(item.Source.SourceKey);
            ResumeLoadDecision decision = _resumePromptController.EvaluateOnMediaLoad(
                CurrentSettings.ResumePlayback,
                saved?.Position,
                saved?.Duration ?? TimeSpan.Zero,
                respectResume);

            if (decision.Action == ResumeLoadAction.AutoSeek)
            {
                startPosition = decision.TargetPosition;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ignore resume read failure and start from 00:00 with default subtitle appearance.
        }

        _videoSubtitleScaleOverride = saved?.SubtitleScalePercent;
        _videoSubtitlePositionOverride = saved?.SubtitlePosition;
        SyncActiveSubtitleAppearanceProperties();

        try
        {
            DisplayTitle = item.DisplayName;
            WindowTitle = $"{item.DisplayName} — AvioX";
            await _mediaEngine.LoadAsync(item.Source, startPosition);
            await _mediaEngine.SetVideoTransformAsync(VideoTransformState.Default);
            await _mediaEngine.SetSubtitleScaleAsync(ActiveSubtitleScalePercent / 100.0);
            await _mediaEngine.SetSubtitlePositionAsync(ActiveSubtitlePosition);
            ApplyEffectiveSubtitleMargin(force: true);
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
        ClearAbLoopState();
        VideoTransform = VideoTransformState.Default;
        SyncDelay = SyncDelayState.Zero;
        PrimarySubtitleTrackId = null;
        SecondarySubtitleTrackId = null;
        IsSubtitleVisible = true;
        _pendingExternalSubtitlesAfterLoad = null;
        _pendingExternalSubtitlesGeneration = -1;
        _resumePromptController.NotifyMediaChanged();
        _thumbnailProvider?.ClearMedia();
        _videoSubtitleScaleOverride = null;
        _videoSubtitlePositionOverride = null;
        SyncActiveSubtitleAppearanceProperties();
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
        int? activeScaleOverride = _videoSubtitleScaleOverride;

        AppSettings engineComparison = NormalizeForEngineComparison(normalized);
        if (engineComparison != _lastAppliedEngineSettings)
        {
            _lastAppliedEngineSettings = engineComparison;
            _ = ApplySettingsAndPreserveVideoOverridesAsync(normalized, activeScaleOverride);
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (Application.Current is App app)
            {
                app.ApplyTheme(normalized.AppTheme);
            }

            GlassTransparency = normalized.GlassTransparency;
            VolumeBoostEnabled = normalized.VolumeBoostEnabled;
            MaxVolume = normalized.EffectiveMaxVolumePercent;
            EnableStableVolume = normalized.EnableStableVolume;

            bool hasPendingAudioEdit;
            lock (_audioStatePersistGate)
            {
                hasPendingAudioEdit = _hasPendingAudioStateSave;
            }

            if (Volume > MaxVolume)
            {
                Volume = MaxVolume;
                _ = _mediaEngine.SetVolumeAsync(MaxVolume);
            }
            else if (!hasPendingAudioEdit)
            {
                if ((int)Math.Round(Volume, MidpointRounding.AwayFromZero) != normalized.Volume)
                {
                    Volume = normalized.Volume;
                    _ = _mediaEngine.SetVolumeAsync(normalized.Volume);
                }

                if (IsMuted != normalized.IsMuted)
                {
                    IsMuted = normalized.IsMuted;
                    _ = _mediaEngine.SetMutedAsync(normalized.IsMuted);
                }
            }

            SyncActiveSubtitleAppearanceProperties();

            ShowChapterMarkers = normalized.ShowChapterMarkers;
            SeekbarThumbnailPreview = normalized.SeekbarThumbnailPreview;
            ShowSpeedBadge = normalized.ShowSpeedBadge;
            ShowResolutionBadge = normalized.ShowResolutionBadge;
            ShowHdrBadge = normalized.ShowHdrBadge;
            _autoHideController.AutoHideDelaySeconds = normalized.ControlsAutoHideSeconds;
            if (PlaybackState == PlaybackState.Idle)
            {
                IsHardwareDecodingActive = normalized.HardwareDecodingMode != HardwareDecodingMode.Software;
            }

            TransportIconsInvalidated?.Invoke(this, EventArgs.Empty);
        });
    }

    private void ScheduleAudioStatePersistence(double volumePercent, bool isMuted)
    {
        if (_disposed)
        {
            return;
        }

        int roundedVolume = (int)Math.Clamp(
            Math.Round(volumePercent, MidpointRounding.AwayFromZero),
            0,
            MaxVolume);

        lock (_audioStatePersistGate)
        {
            _pendingSavedVolume = roundedVolume;
            _pendingSavedIsMuted = isMuted;
            _hasPendingAudioStateSave = true;
            _audioStateSaveTimer.Change(AudioStateSaveDebounceInterval, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnAudioStateSaveTimerElapsed(object? state)
    {
        if (_disposed)
        {
            return;
        }

        _ = FlushPendingAudioStateAsync();
    }

    private void OnResumePromptStateChanged(object? sender, EventArgs e)
    {
        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            ResumePromptMessage = _resumePromptController.PromptMessage;
            IsResumePromptVisible = _resumePromptController.IsVisible;
        });
    }

    private void NotifyTransportStateChanged()
    {
        if (_disposed)
        {
            return;
        }

        TransportStateChanged?.Invoke(this, BuildTransportState());
    }

    private static AppSettings NormalizeForEngineComparison(AppSettings settings)
    {
        return settings with
        {
            Volume = AppSettings.StandardMaxVolumePercent,
            IsMuted = false
        };
    }

    private async Task ApplySettingsAndPreserveVideoOverridesAsync(AppSettings normalized, int? activeScaleOverride)
    {
        await _mediaEngine.ApplySettingsAsync(normalized).ConfigureAwait(false);
        if (activeScaleOverride.HasValue && HasActiveMedia)
        {
            await _mediaEngine.SetSubtitleScaleAsync(activeScaleOverride.Value / 100.0).ConfigureAwait(false);
        }

        // Preserve runtime Subtitle Auto-Lift offset without altering persisted settings.
        int effectiveMarginY = SubtitleAutoLiftCalculator.CalculateEffectiveMarginY(
            normalized.SubtitleVerticalMarginPercent,
            isHudVisible: HasActiveMedia && AreControlsVisible && IsPlaybackIslandVisible,
            _viewportHeightDip,
            IsFullscreen);
        _lastAppliedSubtitleMarginY = effectiveMarginY;
        await _mediaEngine.SetSubtitleMarginYAsync(effectiveMarginY).ConfigureAwait(false);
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
        OnPropertyChanged(nameof(ShowPrevNextControls));
        NotifyTransportStateChanged();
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
        OnPropertyChanged(nameof(IsDecoderBadgeVisible));
        OnPropertyChanged(nameof(IsSpeedBadgeVisible));
        OnPropertyChanged(nameof(IsResolutionBadgeVisible));
        OnPropertyChanged(nameof(IsHdrBadgeVisible));
    }

    private void UpdateFormattedTimestamps()
    {
        bool forceHours = DurationSeconds >= 3600.0;
        long posSecond = (long)Math.Floor(Math.Max(0.0, PositionSeconds));
        long durSecond = (long)Math.Floor(Math.Max(0.0, DurationSeconds));

        if (posSecond != _lastFormattedPositionSecond || forceHours != _lastFormattedForceHours)
        {
            _lastFormattedPositionSecond = posSecond;
            FormattedPosition = TimeFormatter.FormatTimestamp(posSecond, forceHours);
        }

        if (durSecond != _lastFormattedDurationSecond || forceHours != _lastFormattedForceHours)
        {
            _lastFormattedDurationSecond = durSecond;
            FormattedDuration = TimeFormatter.FormatTimestamp(durSecond, forceHours);
        }

        _lastFormattedForceHours = forceHours;
    }

    private void OnAutoHideVisibilityChanged(object? sender, EventArgs e)
    {
        AreControlsVisible = _autoHideController.AreControlsVisible;
        IsCursorHidden = _autoHideController.IsCursorHidden;
    }

    private void OnEngineStateChanged(object? sender, PlaybackState state)
    {
        if (_disposed)
        {
            return;
        }

        long observedGeneration = Volatile.Read(ref _loadGeneration);

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            PlaybackState = state;
            if (state == PlaybackState.Idle)
            {
                DisplayTitle = "AvioX";
                WindowTitle = "AvioX";
                VideoWidth = 0;
                VideoHeight = 0;
                VideoDisplayWidth = 0;
                VideoDisplayHeight = 0;
                IsHdrContent = false;
                IsHardwareDecodingActive = CurrentSettings.HardwareDecodingMode != HardwareDecodingMode.Software;
                _thumbnailProvider?.ClearMedia();
                OnPropertyChanged(nameof(HasVideoTrack));
            }
            else if (state == PlaybackState.Paused)
            {
                _ = SaveCurrentPositionAsync();
            }
            else if (state == PlaybackState.Ended)
            {
                HandlePlaybackEnded(observedGeneration);
            }
            else if (state is PlaybackState.Playing or PlaybackState.Paused or PlaybackState.Buffering &&
                     _pendingExternalSubtitlesAfterLoad is { Count: > 0 } pendingSubs &&
                     observedGeneration == _pendingExternalSubtitlesGeneration)
            {
                List<string> toAttach = pendingSubs;
                _pendingExternalSubtitlesAfterLoad = null;
                _pendingExternalSubtitlesGeneration = -1;
                _ = AddExternalSubtitlesAsync(toAttach);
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

    public void UpdateActiveRenderingBackend(RenderingBackend backend)
    {
        ActiveBackendLabel = RenderingBackendResolver.ToDisplayLabel(backend);
    }

    public void ToggleStatsOverlay()
    {
        IsStatsOverlayVisible = !IsStatsOverlayVisible;
    }

    public void RefreshPlaybackStats()
    {
        if (!IsStatsOverlayVisible || _disposed)
        {
            return;
        }

        if (Application.Current is null)
        {
            PlaybackStatsSnapshot? syncStats = SafeGetPlaybackStats();
            ApplyPlaybackStatsSnapshot(syncStats);
            return;
        }

        if (Interlocked.CompareExchange(ref _statsRefreshInFlight, 1, 0) != 0)
        {
            return;
        }

        long observedGeneration = Volatile.Read(ref _loadGeneration);
        _ = Task.Run(() =>
        {
            try
            {
                if (_disposed || !IsStatsOverlayVisible)
                {
                    return;
                }

                PlaybackStatsSnapshot? stats = SafeGetPlaybackStats();
                if (_disposed || !IsStatsOverlayVisible || Volatile.Read(ref _loadGeneration) != observedGeneration)
                {
                    return;
                }

                Dispatcher.UIThread.Post(() =>
                {
                    if (_disposed || !IsStatsOverlayVisible || Volatile.Read(ref _loadGeneration) != observedGeneration)
                    {
                        return;
                    }

                    ApplyPlaybackStatsSnapshot(stats);
                }, DispatcherPriority.Background);
            }
            catch
            {
                // Swallow teardown/concurrent-close races so background stats never throw unobserved exceptions.
            }
            finally
            {
                Interlocked.Exchange(ref _statsRefreshInFlight, 0);
            }
        });
    }

    private PlaybackStatsSnapshot? SafeGetPlaybackStats()
    {
        if (_disposed)
        {
            return null;
        }

        try
        {
            return _mediaEngine.GetPlaybackStats();
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void ApplyPlaybackStatsSnapshot(PlaybackStatsSnapshot? stats)
    {
        if (stats is null || !HasActiveMedia)
        {
            StatsCodecResolution = "—";
            StatsHwdec = "—";
            StatsHdrToneMapping = "—";
            StatsFps = "—";
            StatsDroppedFrames = "0";
            return;
        }

        string codecLabel = !string.IsNullOrWhiteSpace(stats.VideoCodec)
            ? stats.VideoCodec.ToUpperInvariant()
            : string.Empty;
        string resolutionLabel = stats.VideoWidth > 0 && stats.VideoHeight > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{stats.VideoWidth}×{stats.VideoHeight}")
            : string.Empty;

        StatsCodecResolution = (codecLabel.Length > 0, resolutionLabel.Length > 0) switch
        {
            (true, true) => $"{codecLabel} · {resolutionLabel}",
            (true, false) => codecLabel,
            (false, true) => resolutionLabel,
            _ => "—"
        };

        StatsHwdec = MpvOptionBuilder.IsHardwareDecodingActiveValue(stats.HardwareDecoder)
            ? stats.HardwareDecoder!
            : "Software";

        if (stats.IsHdr)
        {
            string gammaLabel = string.IsNullOrWhiteSpace(stats.VideoGamma)
                ? "HDR"
                : stats.VideoGamma.ToUpperInvariant();
            string tmLabel = string.IsNullOrWhiteSpace(stats.ToneMapping)
                ? "bt.2390"
                : stats.ToneMapping;
            string peakSuffix = stats.HdrComputePeak ? " · peak" : string.Empty;
            StatsHdrToneMapping = $"{gammaLabel} · {tmLabel}{peakSuffix}";
        }
        else
        {
            StatsHdrToneMapping = "SDR";
        }

        StatsFps = (stats.EstimatedFps, stats.ContainerFps) switch
        {
            ({ } est, { } cont) when est > 0.0 && cont > 0.0 =>
                string.Create(CultureInfo.InvariantCulture, $"{est:0.00} / {cont:0.00}"),
            ({ } est, _) when est > 0.0 =>
                string.Create(CultureInfo.InvariantCulture, $"{est:0.00}"),
            (_, { } cont) when cont > 0.0 =>
                string.Create(CultureInfo.InvariantCulture, $"{cont:0.00}"),
            _ => "—"
        };

        StatsDroppedFrames = stats.DroppedFrames.HasValue
            ? stats.DroppedFrames.Value.ToString(CultureInfo.InvariantCulture)
            : "0";
    }

    private double GetLatestPositionSeconds()
    {
        return Volatile.Read(ref _hasUnappliedPosition) != 0
            ? Volatile.Read(ref _pendingPositionSeconds)
            : PositionSeconds;
    }

    private void SynchronizePositionFromPending()
    {
        if (Volatile.Read(ref _hasUnappliedPosition) == 0)
        {
            return;
        }

        Interlocked.Exchange(ref _lastPositionUiUpdateTicks, _timeProvider.GetUtcNow().UtcTicks);
        ApplyPendingPositionToUi();
    }

    private void ApplyPendingPositionToUi()
    {
        Volatile.Write(ref _hasUnappliedPosition, 0);
        PositionSeconds = Volatile.Read(ref _pendingPositionSeconds);
        UpdateFormattedTimestamps();
    }

    private void OnEnginePositionChanged(object? sender, TimeSpan position)
    {
        if (_disposed)
        {
            return;
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        if (PlaybackState == PlaybackState.Playing &&
            nowUtc - _lastResumeSaveUtc >= PeriodicResumeSaveInterval)
        {
            _lastResumeSaveUtc = nowUtc;
            _ = SaveCurrentPositionAsync();
        }

        Volatile.Write(ref _pendingPositionSeconds, position.TotalSeconds);
        Volatile.Write(ref _hasUnappliedPosition, 1);

        if (!Volatile.Read(ref _isHudVisible))
        {
            long lastTicks = Interlocked.Read(ref _lastPositionUiUpdateTicks);
            if (lastTicks != DateTimeOffset.MinValue.UtcTicks &&
                (nowUtc.UtcTicks - lastTicks) < HiddenHudPositionThrottleInterval.Ticks)
            {
                return;
            }
        }

        Interlocked.Exchange(ref _lastPositionUiUpdateTicks, nowUtc.UtcTicks);

        if (Interlocked.Exchange(ref _positionDispatchPending, 1) == 0)
        {
            RunOnUiThread(() =>
            {
                Interlocked.Exchange(ref _positionDispatchPending, 0);
                if (_disposed)
                {
                    return;
                }

                ApplyPendingPositionToUi();
            });
        }
    }

    private static void RunOnUiThread(Action action)
    {
        if (Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action, DispatcherPriority.Normal);
        }
    }

    private void OnEngineDurationChanged(object? sender, TimeSpan duration)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            DurationSeconds = duration.TotalSeconds;
            UpdateFormattedTimestamps();
            SyncThumbnailProviderMedia();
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
        RunOnUiThread(() =>
        {
            List<MediaTrack> audio = [];
            List<MediaTrack> subtitle = [];
            int? primarySubId = null;
            int? secondarySubId = null;

            for (int i = 0; i < tracks.Count; i++)
            {
                MediaTrack track = tracks[i];
                if (track.Type == TrackType.Audio)
                {
                    audio.Add(track);
                }
                else if (track.Type == TrackType.Subtitle)
                {
                    subtitle.Add(track);
                    if (track.IsSelected && primarySubId is null)
                    {
                        primarySubId = track.Id;
                    }
                    else if (track.IsSecondarySelected && secondarySubId is null)
                    {
                        secondarySubId = track.Id;
                    }
                }
            }

            if (secondarySubId.HasValue &&
                (secondarySubId == primarySubId || !subtitle.Any(t => t.Id == secondarySubId.Value)))
            {
                secondarySubId = null;
                _ = _mediaEngine.SelectSecondarySubtitleTrackAsync(null);
            }

            AudioTracks = audio;
            SubtitleTracks = subtitle;
            PrimarySubtitleTrackId = primarySubId;
            SecondarySubtitleTrackId = secondarySubId;
            SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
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

    private void OnEngineVideoInfoChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        int width = _mediaEngine.VideoWidth;
        int height = _mediaEngine.VideoHeight;
        (int displayWidth, int displayHeight) = _mediaEngine.VideoDisplaySize;
        bool isHdr = _mediaEngine.IsHdrContent;

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            VideoWidth = width;
            VideoHeight = height;
            VideoDisplayWidth = displayWidth > 0 ? displayWidth : width;
            VideoDisplayHeight = displayHeight > 0 ? displayHeight : height;
            IsHdrContent = isHdr;
            OnPropertyChanged(nameof(HasVideoTrack));
            SyncThumbnailProviderMedia();
        });
    }

    private void SyncThumbnailProviderMedia()
    {
        if (_thumbnailProvider is null)
        {
            return;
        }

        string? localPath = CurrentLocalFilePath;
        if (!HasActiveMedia ||
            string.IsNullOrWhiteSpace(localPath) ||
            DurationSeconds <= 0.0 ||
            VideoDisplayWidth <= 0 ||
            VideoDisplayHeight <= 0)
        {
            _thumbnailProvider.ClearMedia();
            return;
        }

        _thumbnailProvider.SetMedia(localPath, DurationSeconds, VideoDisplayWidth, VideoDisplayHeight);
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

    private void OnEngineHardwareDecodingChanged(object? sender, bool isActive)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            IsHardwareDecodingActive = isActive;
        });
    }

    private void OnEngineSubtitleVisibilityChanged(object? sender, bool isVisible)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            IsSubtitleVisible = isVisible;
            SubtitleStateChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnEnginePlaybackError(object? sender, string message)
    {
        Dispatcher.UIThread.Post(() => StatusErrorMessage = message);
    }
}
