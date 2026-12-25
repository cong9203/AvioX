using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Threading;
using AvioX.App.Services;
using AvioX.Core.Abstractions;
using AvioX.Core.Formatting;
using AvioX.Core.Models;
using AvioX.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvioX.App.ViewModels;

public sealed record ShortcutEntry(string Keys, string Action, bool ShowDivider = true);

public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsStore _settingsStore;
    private readonly IMediaEngine? _mediaEngine;
    private readonly IUpdateService? _updateService;
    private readonly IFileAssociationService? _fileAssociationService;
    private readonly Lazy<string> _thirdPartyNotices = new(ThirdPartyNoticesLoader.Load);
    private bool _isLoading;
    private bool _hasPendingTextEdits;
    private bool _disposed;

    // Navigation & UI state
    [ObservableProperty]
    private int _selectedTabIndex;

    [ObservableProperty]
    private bool _isLicensesViewerOpen;

    [ObservableProperty]
    private string _libMpvBadgeLabel = "libmpv: unavailable";

    [ObservableProperty]
    private bool _isResetConfirmationVisible;

    [ObservableProperty]
    private bool _areVideoFilesAssociated;

    [ObservableProperty]
    private UpdateState _updateState = UpdateState.Idle;

    [ObservableProperty]
    private string _updateStatusMessage = string.Empty;

    [ObservableProperty]
    private string? _updateTargetVersion;

    [ObservableProperty]
    private int _downloadProgressPercent;

    // Playback (7)
    [ObservableProperty]
    private ResumePlaybackMode _resumePlayback = ResumePlaybackMode.Ask;

    [ObservableProperty]
    private bool _autoLoadFolderToPlaylist;

    [ObservableProperty]
    private int _seekStepSeconds;

    [ObservableProperty]
    private EndOfPlaybackAction _endOfPlaybackAction;

    [ObservableProperty]
    private bool _pauseOnMinimize;

    [ObservableProperty]
    private bool _smartAutoPause = true;

    [ObservableProperty]
    private bool _seekbarThumbnailPreview = true;

    // Video & Audio (6)
    [ObservableProperty]
    private HardwareDecodingMode _hardwareDecodingMode;

    [ObservableProperty]
    private HdrToneMapping _hdrToneMapping;

    [ObservableProperty]
    private bool _hdrComputePeak;

    [ObservableProperty]
    private string _preferredAudioLanguages = string.Empty;

    [ObservableProperty]
    private bool _volumeBoostEnabled;

    [ObservableProperty]
    private bool _enableStableVolume;

    // Subtitles (5)
    [ObservableProperty]
    private string _preferredSubtitleLanguages = string.Empty;

    [ObservableProperty]
    private ExternalSubtitleAutoLoad _externalSubtitleAutoLoad;

    [ObservableProperty]
    private string _subtitleFontFamily = "Inter";

    [ObservableProperty]
    private int _subtitleFontScalePercent;

    [ObservableProperty]
    private int _subtitleVerticalMarginPercent;

    // Appearance (5)
    [ObservableProperty]
    private AppTheme _appTheme;

    [ObservableProperty]
    private GlassTransparencyMode _glassTransparency;

    [ObservableProperty]
    private double _controlsAutoHideSeconds;

    [ObservableProperty]
    private bool _showChapterMarkers;

    [ObservableProperty]
    private WindowResizeBehavior _windowResizeBehavior;

    // Title Bar Badges (3)
    [ObservableProperty]
    private bool _showSpeedBadge;

    [ObservableProperty]
    private bool _showResolutionBadge;

    [ObservableProperty]
    private bool _showHdrBadge;

    // Updates (1)
    [ObservableProperty]
    private bool _autoCheckForUpdates;

    public SettingsViewModel(
        ISettingsStore settingsStore,
        IMpvRenderHost? renderHost = null,
        IUpdateService? updateService = null,
        IFileAssociationService? fileAssociationService = null,
        IMediaEngine? mediaEngine = null)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        _settingsStore = settingsStore;
        _mediaEngine = mediaEngine ?? renderHost as IMediaEngine;
        _updateService = updateService;
        _fileAssociationService = fileAssociationService;

        string? version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        AppVersion = string.IsNullOrWhiteSpace(version) ? "0.4.2" : version.Split('+')[0];

        Version? avaloniaVersion = typeof(Application).Assembly.GetName().Version;
        AvaloniaBadgeLabel = avaloniaVersion is not null
            ? $"Avalonia {avaloniaVersion.Major}.{avaloniaVersion.Minor}"
            : "Avalonia 12.2";

        LoadFromSettings(_settingsStore.Current);
        RefreshRuntimeInfo();

        if (_fileAssociationService is not null)
        {
            _isLoading = true;
            try
            {
                AreVideoFilesAssociated = _fileAssociationService.IsRegistered();
            }
            finally
            {
                _isLoading = false;
            }
        }

        if (_updateService is not null)
        {
            ApplyUpdateSnapshot(_updateService.Status);
            _updateService.StatusChanged += OnUpdateServiceStatusChanged;
        }
    }

    public string AppVersion { get; }

    public string DotNetBadgeLabel { get; } = ".NET 11";

    public string CSharpBadgeLabel { get; } = "C# 15";

    public string AvaloniaBadgeLabel { get; }

    public string GitHubRepoUrl { get; } = "https://github.com/cong9203/AvioX";

    public string ReleaseNotesUrl => $"https://github.com/cong9203/AvioX/releases/tag/v{AppVersion}";

    public string ThirdPartyNoticesText => _thirdPartyNotices.Value;

    public bool HasUpdateStatusMessage => !string.IsNullOrWhiteSpace(UpdateStatusMessage);

    public IReadOnlyList<ShortcutEntry> Shortcuts { get; } =
    [
        new("Space", "Play / Pause", ShowDivider: false),
        new("Hold Left-Click", "Hold for 2× speed"),
        new("Left / Right", "Seek backward / forward"),
        new("0 – 9", "Jump to 0% – 90%"),
        new(". / ,", "Step forward / backward 1 frame"),
        new("Up / Down", "Volume +5% / -5%"),
        new("M", "Toggle mute"),
        new("V", "Toggle subtitles visibility"),
        new("Z / X", "Subtitle delay -0.1s / +0.1s"),
        new("Shift + Z / X", "Audio delay -50ms / +50ms"),
        new("F / Double-Click", "Toggle fullscreen"),
        new("Esc", "Close popup, drawer, or exit fullscreen"),
        new("Ctrl + O", "Open video file"),
        new("L", "Toggle Playlist Drawer"),
        new("Alt + Left / Right", "Previous / next track"),
        new("PageUp / PageDown", "Previous / next chapter"),
        new("B", "Cycle A–B loop (A → B → Off)"),
        new("I / Tab", "Toggle Stats Overlay"),
        new("Ctrl + ,", "Open / focus Settings")
    ];

    // Tab visibility helpers
    public bool IsTabGeneral => SelectedTabIndex == 0;
    public bool IsTabVideo => SelectedTabIndex == 1;
    public bool IsTabAudioSubtitles => SelectedTabIndex == 2;
    public bool IsTabShortcuts => SelectedTabIndex == 3;
    public bool IsTabAbout => SelectedTabIndex == 4;

    public string ActiveTabTitle => SelectedTabIndex switch
    {
        1 => "Video & HDR",
        2 => "Audio & Subtitles",
        3 => "Shortcuts",
        4 => "About",
        _ => "General"
    };

    public bool IsFileAssociationSupported => _fileAssociationService is not null;

    // Auto-update derived properties
    public const int DownloadPhaseMaxPercent = 70;

    public bool IsCheckingForUpdates => UpdateState == UpdateState.Checking;
    public bool IsDownloadingUpdate => UpdateState == UpdateState.Downloading;
    public bool IsPreparingUpdate => UpdateState == UpdateState.Preparing;
    public bool IsUpdateBusy => UpdateState is UpdateState.Checking or UpdateState.Downloading or UpdateState.Preparing;
    public bool IsUpdateProgressVisible => UpdateState is UpdateState.Downloading or UpdateState.Preparing;
    public bool IsUpdateAvailable => UpdateState is UpdateState.UpdateAvailable or UpdateState.ReadyToRestart;
    public bool IsUpdateDownloadReady => UpdateState == UpdateState.UpdateAvailable;
    public bool IsUpdateReadyToRestart => UpdateState == UpdateState.ReadyToRestart;
    public bool CanCheckForUpdates => !IsUpdateBusy && !IsUpdateDownloadReady && !IsUpdateReadyToRestart;
    public double DownloadProgressFraction =>
        Math.Clamp(DownloadProgressPercent, 0, DownloadPhaseMaxPercent) / (double)DownloadPhaseMaxPercent;
    public string DownloadProgressLabel =>
        string.Create(CultureInfo.InvariantCulture, $"{DownloadProgressPercent}%");
    public string UpdateBusyButtonLabel => UpdateState switch
    {
        UpdateState.Checking => "Checking…",
        UpdateState.Downloading => DownloadProgressLabel,
        UpdateState.Preparing => "Preparing…",
        _ => string.Empty
    };

    // Segmented selector active states
    public bool IsThemeDark => AppTheme == AppTheme.Dark;
    public bool IsThemeLight => AppTheme == AppTheme.Light;
    public bool IsThemeSystem => AppTheme == AppTheme.System;

    public bool IsTransparencyOff => GlassTransparency == GlassTransparencyMode.Off;
    public bool IsTransparencyClear => GlassTransparency == GlassTransparencyMode.Clear;
    public bool IsTransparencyDefault => GlassTransparency == GlassTransparencyMode.Default;
    public bool IsTransparencyFrosted => GlassTransparency == GlassTransparencyMode.Frosted;

    public bool IsAutoHideNever => ControlsAutoHideSeconds <= 0.0;
    public bool IsAutoHide15 => Math.Abs(ControlsAutoHideSeconds - 1.5) < 0.01;
    public bool IsAutoHide25 => Math.Abs(ControlsAutoHideSeconds - 2.5) < 0.01;
    public bool IsAutoHide40 => Math.Abs(ControlsAutoHideSeconds - 4.0) < 0.01;

    public bool IsResizeKeep => WindowResizeBehavior == WindowResizeBehavior.KeepCurrentSize;
    public bool IsResizeFit => WindowResizeBehavior == WindowResizeBehavior.FitVideoAspectRatio;

    public bool IsEndPlayNext => EndOfPlaybackAction == EndOfPlaybackAction.PlayNext;
    public bool IsEndPause => EndOfPlaybackAction == EndOfPlaybackAction.Pause;
    public bool IsEndRepeat => EndOfPlaybackAction == EndOfPlaybackAction.Repeat;

    public IReadOnlyList<string> ResumePlaybackOptions { get; } = ["Off", "Ask", "Auto"];

    public int ResumePlaybackIndex
    {
        get => (int)ResumePlayback;
        set
        {
            if (value is >= 0 and <= 2)
            {
                ResumePlayback = (ResumePlaybackMode)value;
            }
        }
    }

    public bool IsHwDecAutoSafe => HardwareDecodingMode == HardwareDecodingMode.AutoSafe;
    public bool IsHwDecSoftware => HardwareDecodingMode == HardwareDecodingMode.Software;

    public bool IsHdrBt2390 => HdrToneMapping == HdrToneMapping.Bt2390;
    public bool IsHdrSpline => HdrToneMapping == HdrToneMapping.Spline;
    public bool IsHdrClip => HdrToneMapping == HdrToneMapping.Clip;

    public bool IsSeekStep5 => SeekStepSeconds == 5;
    public bool IsSeekStep10 => SeekStepSeconds == 10;
    public bool IsSeekStep15 => SeekStepSeconds == 15;

    public bool IsSubAutoFuzzy => ExternalSubtitleAutoLoad == ExternalSubtitleAutoLoad.Fuzzy;
    public bool IsSubAutoExact => ExternalSubtitleAutoLoad == ExternalSubtitleAutoLoad.Exact;
    public bool IsSubAutoOff => ExternalSubtitleAutoLoad == ExternalSubtitleAutoLoad.Off;

    public string SubtitleFontScaleLabel =>
        string.Create(CultureInfo.InvariantCulture, $"{SubtitleFontScalePercent}%");

    public string SubtitleVerticalMarginLabel =>
        string.Create(CultureInfo.InvariantCulture, $"{SubtitleVerticalMarginPercent}%");

    public AppSettings BuildSettingsSnapshot()
    {
        AppSettings current = _settingsStore.Current;
        return new AppSettings
        {
            ResumePlayback = ResumePlayback,
            AutoLoadFolderToPlaylist = AutoLoadFolderToPlaylist,
            SeekStepSeconds = SeekStepSeconds,
            EndOfPlaybackAction = EndOfPlaybackAction,
            PauseOnMinimize = PauseOnMinimize,
            SmartAutoPause = SmartAutoPause,
            SeekbarThumbnailPreview = SeekbarThumbnailPreview,
            RenderingBackend = current.RenderingBackend,
            HardwareDecodingMode = HardwareDecodingMode,
            HdrToneMapping = HdrToneMapping,
            HdrComputePeak = HdrComputePeak,
            PreferredAudioLanguages = PreferredAudioLanguages,
            VolumeBoostEnabled = VolumeBoostEnabled,
            EnableStableVolume = EnableStableVolume,
            Volume = current.Volume,
            IsMuted = current.IsMuted,
            PreferredSubtitleLanguages = PreferredSubtitleLanguages,
            ExternalSubtitleAutoLoad = ExternalSubtitleAutoLoad,
            SubtitleFontFamily = SubtitleFontFamily,
            SubtitleFontScalePercent = SubtitleFontScalePercent,
            SubtitleVerticalMarginPercent = SubtitleVerticalMarginPercent,
            AppTheme = AppTheme,
            GlassTransparency = GlassTransparency,
            ControlsAutoHideSeconds = ControlsAutoHideSeconds,
            ShowChapterMarkers = ShowChapterMarkers,
            WindowResizeBehavior = WindowResizeBehavior,
            ShowSpeedBadge = ShowSpeedBadge,
            ShowResolutionBadge = ShowResolutionBadge,
            ShowHdrBadge = ShowHdrBadge,
            AutoCheckForUpdates = AutoCheckForUpdates
        }.Normalize();
    }

    public async Task SaveCurrentAsync(CancellationToken cancellationToken = default)
    {
        AppSettings normalized = BuildSettingsSnapshot();
        _hasPendingTextEdits = false;
        LoadFromSettings(normalized);
        await _settingsStore.SaveAsync(normalized, cancellationToken).ConfigureAwait(false);
    }

    public async Task CommitTextSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (!_hasPendingTextEdits)
        {
            return;
        }

        await SaveCurrentAsync(cancellationToken).ConfigureAwait(false);
    }

    public void RefreshRuntimeInfo()
    {
        LibMpvBadgeLabel = MpvVersionFormatter.FormatBadgeLabel(_mediaEngine?.EngineVersion);
    }

    public void OpenLicensesViewer()
    {
        IsLicensesViewerOpen = true;
    }

    public void CloseLicensesViewer()
    {
        IsLicensesViewerOpen = false;
    }

    public Task CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (_updateService is null)
        {
            return Task.CompletedTask;
        }

        return _updateService.CheckForUpdatesAsync(isBackgroundCheck: false, cancellationToken);
    }

    public Task DownloadAndInstallUpdateAsync(CancellationToken cancellationToken = default)
    {
        if (_updateService is null)
        {
            return Task.CompletedTask;
        }

        return _updateService.DownloadUpdatesAsync(cancellationToken);
    }

    public void ApplyUpdateAndRestart()
    {
        _updateService?.ApplyUpdatesAndRestart();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_updateService is not null)
        {
            _updateService.StatusChanged -= OnUpdateServiceStatusChanged;
        }
    }

    public async Task ResetToDefaultsAsync(CancellationToken cancellationToken = default)
    {
        _hasPendingTextEdits = false;
        IsResetConfirmationVisible = false;
        AppSettings defaults = await _settingsStore.ResetToDefaultsAsync(cancellationToken).ConfigureAwait(false);
        LoadFromSettings(defaults);
    }

    public void StepSubtitleFontScale(int delta)
    {
        SubtitleFontScalePercent = Math.Clamp(
            SubtitleFontScalePercent + delta,
            AppSettings.MinSubtitleFontScalePercent,
            AppSettings.MaxSubtitleFontScalePercent);
    }

    public void StepSubtitleVerticalMargin(int delta)
    {
        SubtitleVerticalMarginPercent = Math.Clamp(
            SubtitleVerticalMarginPercent + delta,
            AppSettings.MinSubtitleVerticalMarginPercent,
            AppSettings.MaxSubtitleVerticalMarginPercent);
    }

    public void LoadFromSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AppSettings normalized = settings.Normalize();

        _isLoading = true;
        try
        {
            ResumePlayback = normalized.ResumePlayback;
            AutoLoadFolderToPlaylist = normalized.AutoLoadFolderToPlaylist;
            SeekStepSeconds = normalized.SeekStepSeconds;
            EndOfPlaybackAction = normalized.EndOfPlaybackAction;
            PauseOnMinimize = normalized.PauseOnMinimize;
            SmartAutoPause = normalized.SmartAutoPause;
            SeekbarThumbnailPreview = normalized.SeekbarThumbnailPreview;

            HardwareDecodingMode = normalized.HardwareDecodingMode;
            HdrToneMapping = normalized.HdrToneMapping;
            HdrComputePeak = normalized.HdrComputePeak;
            PreferredAudioLanguages = normalized.PreferredAudioLanguages;
            VolumeBoostEnabled = normalized.VolumeBoostEnabled;
            EnableStableVolume = normalized.EnableStableVolume;

            PreferredSubtitleLanguages = normalized.PreferredSubtitleLanguages;
            ExternalSubtitleAutoLoad = normalized.ExternalSubtitleAutoLoad;
            SubtitleFontFamily = normalized.SubtitleFontFamily;
            SubtitleFontScalePercent = normalized.SubtitleFontScalePercent;
            SubtitleVerticalMarginPercent = normalized.SubtitleVerticalMarginPercent;

            AppTheme = normalized.AppTheme;
            GlassTransparency = normalized.GlassTransparency;
            ControlsAutoHideSeconds = normalized.ControlsAutoHideSeconds;
            ShowChapterMarkers = normalized.ShowChapterMarkers;
            WindowResizeBehavior = normalized.WindowResizeBehavior;

            ShowSpeedBadge = normalized.ShowSpeedBadge;
            ShowResolutionBadge = normalized.ShowResolutionBadge;
            ShowHdrBadge = normalized.ShowHdrBadge;
            AutoCheckForUpdates = normalized.AutoCheckForUpdates;
        }
        finally
        {
            _isLoading = false;
        }

        RefreshRuntimeInfo();
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        IsLicensesViewerOpen = false;
        OnPropertyChanged(nameof(IsTabGeneral));
        OnPropertyChanged(nameof(IsTabVideo));
        OnPropertyChanged(nameof(IsTabAudioSubtitles));
        OnPropertyChanged(nameof(IsTabShortcuts));
        OnPropertyChanged(nameof(IsTabAbout));
        OnPropertyChanged(nameof(ActiveTabTitle));
    }

    partial void OnAppThemeChanged(AppTheme value)
    {
        OnPropertyChanged(nameof(IsThemeDark));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeSystem));
        PersistIfInteractive();
    }

    partial void OnUpdateStatusMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasUpdateStatusMessage));
    }

    partial void OnGlassTransparencyChanged(GlassTransparencyMode value)
    {
        OnPropertyChanged(nameof(IsTransparencyOff));
        OnPropertyChanged(nameof(IsTransparencyClear));
        OnPropertyChanged(nameof(IsTransparencyDefault));
        OnPropertyChanged(nameof(IsTransparencyFrosted));
        PersistIfInteractive();
    }

    partial void OnControlsAutoHideSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(IsAutoHideNever));
        OnPropertyChanged(nameof(IsAutoHide15));
        OnPropertyChanged(nameof(IsAutoHide25));
        OnPropertyChanged(nameof(IsAutoHide40));
        PersistIfInteractive();
    }

    partial void OnResumePlaybackChanged(ResumePlaybackMode value)
    {
        OnPropertyChanged(nameof(ResumePlaybackIndex));
        PersistIfInteractive();
    }

    partial void OnAutoLoadFolderToPlaylistChanged(bool value) => PersistIfInteractive();
    partial void OnPauseOnMinimizeChanged(bool value) => PersistIfInteractive();
    partial void OnSmartAutoPauseChanged(bool value) => PersistIfInteractive();
    partial void OnSeekbarThumbnailPreviewChanged(bool value) => PersistIfInteractive();

    partial void OnWindowResizeBehaviorChanged(WindowResizeBehavior value)
    {
        OnPropertyChanged(nameof(IsResizeKeep));
        OnPropertyChanged(nameof(IsResizeFit));
        PersistIfInteractive();
    }

    partial void OnEndOfPlaybackActionChanged(EndOfPlaybackAction value)
    {
        OnPropertyChanged(nameof(IsEndPlayNext));
        OnPropertyChanged(nameof(IsEndPause));
        OnPropertyChanged(nameof(IsEndRepeat));
        PersistIfInteractive();
    }

    partial void OnHardwareDecodingModeChanged(HardwareDecodingMode value)
    {
        OnPropertyChanged(nameof(IsHwDecAutoSafe));
        OnPropertyChanged(nameof(IsHwDecSoftware));
        PersistIfInteractive();
    }

    partial void OnHdrToneMappingChanged(HdrToneMapping value)
    {
        OnPropertyChanged(nameof(IsHdrBt2390));
        OnPropertyChanged(nameof(IsHdrSpline));
        OnPropertyChanged(nameof(IsHdrClip));
        PersistIfInteractive();
    }

    partial void OnHdrComputePeakChanged(bool value) => PersistIfInteractive();

    partial void OnSeekStepSecondsChanged(int value)
    {
        OnPropertyChanged(nameof(IsSeekStep5));
        OnPropertyChanged(nameof(IsSeekStep10));
        OnPropertyChanged(nameof(IsSeekStep15));
        PersistIfInteractive();
    }

    partial void OnShowChapterMarkersChanged(bool value) => PersistIfInteractive();
    partial void OnShowSpeedBadgeChanged(bool value) => PersistIfInteractive();
    partial void OnShowResolutionBadgeChanged(bool value) => PersistIfInteractive();
    partial void OnShowHdrBadgeChanged(bool value) => PersistIfInteractive();
    partial void OnAutoCheckForUpdatesChanged(bool value) => PersistIfInteractive();

    partial void OnVolumeBoostEnabledChanged(bool value) => PersistIfInteractive();

    partial void OnEnableStableVolumeChanged(bool value) => PersistIfInteractive();

    partial void OnAreVideoFilesAssociatedChanged(bool value)
    {
        if (_isLoading || _fileAssociationService is null)
        {
            return;
        }

        try
        {
            if (value)
            {
                _fileAssociationService.Register();
            }
            else
            {
                _fileAssociationService.Unregister();
            }
        }
        catch
        {
            // Keep UI responsive even if HKCU access is denied.
        }
    }

    partial void OnUpdateStateChanged(UpdateState value)
    {
        OnPropertyChanged(nameof(IsCheckingForUpdates));
        OnPropertyChanged(nameof(IsDownloadingUpdate));
        OnPropertyChanged(nameof(IsPreparingUpdate));
        OnPropertyChanged(nameof(IsUpdateBusy));
        OnPropertyChanged(nameof(IsUpdateProgressVisible));
        OnPropertyChanged(nameof(IsUpdateAvailable));
        OnPropertyChanged(nameof(IsUpdateDownloadReady));
        OnPropertyChanged(nameof(IsUpdateReadyToRestart));
        OnPropertyChanged(nameof(CanCheckForUpdates));
        OnPropertyChanged(nameof(UpdateBusyButtonLabel));
    }

    partial void OnDownloadProgressPercentChanged(int value)
    {
        OnPropertyChanged(nameof(DownloadProgressLabel));
        OnPropertyChanged(nameof(DownloadProgressFraction));
        OnPropertyChanged(nameof(UpdateBusyButtonLabel));
    }

    private void OnUpdateServiceStatusChanged(object? sender, UpdateStatusSnapshot snapshot)
    {
        RunOnUiThread(() =>
        {
            if (!_disposed)
            {
                ApplyUpdateSnapshot(snapshot);
            }
        });
    }

    private void ApplyUpdateSnapshot(UpdateStatusSnapshot snapshot)
    {
        UpdateState = snapshot.State;
        UpdateTargetVersion = snapshot.TargetVersion;
        DownloadProgressPercent = Math.Clamp(snapshot.DownloadProgressPercent ?? 0, 0, 100);
        UpdateStatusMessage = !string.IsNullOrWhiteSpace(snapshot.Message)
            ? snapshot.Message
            : snapshot.State switch
            {
                UpdateState.Checking => "Checking for updates…",
                UpdateState.UpToDate => $"You're up to date (v{AppVersion})",
                UpdateState.UpdateAvailable => $"AvioX v{snapshot.TargetVersion} is available",
                UpdateState.Downloading => $"Downloading update… {DownloadProgressPercent}%",
                UpdateState.Preparing => "Verifying & preparing update…",
                UpdateState.ReadyToRestart => $"AvioX v{snapshot.TargetVersion} is ready. Restart to finish updating.",
                UpdateState.NotInstalled => "Auto-update is available in installed builds.",
                UpdateState.Error => "Could not check for updates.",
                _ => string.Empty
            };
    }

    private static void RunOnUiThread(Action action)
    {
        if (Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }

    partial void OnExternalSubtitleAutoLoadChanged(ExternalSubtitleAutoLoad value)
    {
        OnPropertyChanged(nameof(IsSubAutoFuzzy));
        OnPropertyChanged(nameof(IsSubAutoExact));
        OnPropertyChanged(nameof(IsSubAutoOff));
        PersistIfInteractive();
    }

    partial void OnSubtitleFontScalePercentChanged(int value)
    {
        OnPropertyChanged(nameof(SubtitleFontScaleLabel));
        PersistIfInteractive();
    }

    partial void OnSubtitleVerticalMarginPercentChanged(int value)
    {
        OnPropertyChanged(nameof(SubtitleVerticalMarginLabel));
        PersistIfInteractive();
    }

    partial void OnPreferredAudioLanguagesChanged(string value) => MarkPendingTextEdit();
    partial void OnPreferredSubtitleLanguagesChanged(string value) => MarkPendingTextEdit();
    partial void OnSubtitleFontFamilyChanged(string value) => MarkPendingTextEdit();

    private void MarkPendingTextEdit()
    {
        if (!_isLoading)
        {
            _hasPendingTextEdits = true;
        }
    }

    private void PersistIfInteractive()
    {
        if (_isLoading)
        {
            return;
        }

        _ = SaveCurrentAsync();
    }
}
