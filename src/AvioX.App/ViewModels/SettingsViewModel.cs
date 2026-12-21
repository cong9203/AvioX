using System.Globalization;
using System.Reflection;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvioX.App.ViewModels;

public sealed record ShortcutEntry(string Keys, string Action);

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private bool _isLoading;
    private bool _hasPendingTextEdits;

    // Navigation & UI state
    [ObservableProperty]
    private int _selectedTabIndex;

    [ObservableProperty]
    private bool _isResetConfirmationVisible;

    [ObservableProperty]
    private bool _isRestartPromptDismissed;

    // Playback (5)
    [ObservableProperty]
    private bool _autoResumeEnabled;

    [ObservableProperty]
    private bool _autoLoadFolderToPlaylist;

    [ObservableProperty]
    private int _seekStepSeconds;

    [ObservableProperty]
    private EndOfPlaybackAction _endOfPlaybackAction;

    [ObservableProperty]
    private bool _pauseOnMinimize;

    // Video & Audio (6)
    [ObservableProperty]
    private RenderingBackend _renderingBackend;

    [ObservableProperty]
    private HardwareDecodingMode _hardwareDecodingMode;

    [ObservableProperty]
    private HdrToneMapping _hdrToneMapping;

    [ObservableProperty]
    private string _preferredAudioLanguages = string.Empty;

    [ObservableProperty]
    private int _maxVolumePercent;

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
    private bool _enableLiveBlur;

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

    public SettingsViewModel(ISettingsStore settingsStore, IMpvRenderHost? renderHost = null)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        _settingsStore = settingsStore;

        string? version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        AppVersion = string.IsNullOrWhiteSpace(version) ? "0.1.0" : version.Split('+')[0];
        ActiveBackendLabel = App.ActiveRenderingBackend == RenderingBackend.Angle ? "ANGLE" : "WGL";
        MpvStatusLabel = renderHost?.IsInitialized == true ? "Loaded (OpenGL)" : "Not Loaded";

        LoadFromSettings(_settingsStore.Current);
    }

    public string AppVersion { get; }

    public string RuntimeLabel { get; } = ".NET 10 · Avalonia 12.2.2";

    public string ActiveBackendLabel { get; }

    public string MpvStatusLabel { get; }

    public IReadOnlyList<ShortcutEntry> Shortcuts { get; } =
    [
        new("Space", "Play / Pause"),
        new("Left / Right", "Seek backward / forward"),
        new("Up / Down", "Volume +5% / -5%"),
        new("M", "Toggle mute"),
        new("F / Double-Click", "Toggle fullscreen"),
        new("Esc", "Close popup, drawer, or exit fullscreen"),
        new("Ctrl + O", "Open video file"),
        new("L", "Toggle Playlist Drawer"),
        new("Alt + Left / Right", "Previous / next track"),
        new("PageUp / PageDown", "Previous / next chapter"),
        new("B", "Cycle A–B loop (A → B → Off)"),
        new("Ctrl + ,", "Open / focus Settings")
    ];

    // Tab visibility helpers
    public bool IsTabGeneral => SelectedTabIndex == 0;
    public bool IsTabVideo => SelectedTabIndex == 1;
    public bool IsTabAudioSubtitles => SelectedTabIndex == 2;
    public bool IsTabShortcuts => SelectedTabIndex == 3;
    public bool IsTabAbout => SelectedTabIndex == 4;

    // Segmented selector active states
    public bool IsThemeDark => AppTheme == AppTheme.Dark;
    public bool IsThemeLight => AppTheme == AppTheme.Light;
    public bool IsThemeSystem => AppTheme == AppTheme.System;

    public bool IsAutoHideNever => ControlsAutoHideSeconds <= 0.0;
    public bool IsAutoHide15 => Math.Abs(ControlsAutoHideSeconds - 1.5) < 0.01;
    public bool IsAutoHide25 => Math.Abs(ControlsAutoHideSeconds - 2.5) < 0.01;
    public bool IsAutoHide40 => Math.Abs(ControlsAutoHideSeconds - 4.0) < 0.01;

    public bool IsResizeKeep => WindowResizeBehavior == WindowResizeBehavior.KeepCurrentSize;
    public bool IsResizeFit => WindowResizeBehavior == WindowResizeBehavior.FitVideoAspectRatio;

    public bool IsEndPlayNext => EndOfPlaybackAction == EndOfPlaybackAction.PlayNext;
    public bool IsEndPause => EndOfPlaybackAction == EndOfPlaybackAction.Pause;
    public bool IsEndRepeat => EndOfPlaybackAction == EndOfPlaybackAction.Repeat;

    public bool IsBackendWgl => RenderingBackend == RenderingBackend.Wgl;
    public bool IsBackendAngle => RenderingBackend == RenderingBackend.Angle;

    public bool IsRestartPromptVisible =>
        !IsRestartPromptDismissed && RenderingBackend != App.ActiveRenderingBackend;

    public bool IsHwDecAutoSafe => HardwareDecodingMode == HardwareDecodingMode.AutoSafe;
    public bool IsHwDecSoftware => HardwareDecodingMode == HardwareDecodingMode.Software;

    public bool IsHdrBt2390 => HdrToneMapping == HdrToneMapping.Bt2390;
    public bool IsHdrSpline => HdrToneMapping == HdrToneMapping.Spline;
    public bool IsHdrClip => HdrToneMapping == HdrToneMapping.Clip;

    public bool IsSeekStep5 => SeekStepSeconds == 5;
    public bool IsSeekStep10 => SeekStepSeconds == 10;
    public bool IsSeekStep15 => SeekStepSeconds == 15;

    public bool IsMaxVolume100 => MaxVolumePercent == 100;
    public bool IsMaxVolume150 => MaxVolumePercent == 150;

    public bool IsSubAutoFuzzy => ExternalSubtitleAutoLoad == ExternalSubtitleAutoLoad.Fuzzy;
    public bool IsSubAutoExact => ExternalSubtitleAutoLoad == ExternalSubtitleAutoLoad.Exact;
    public bool IsSubAutoOff => ExternalSubtitleAutoLoad == ExternalSubtitleAutoLoad.Off;

    public string SubtitleFontScaleLabel =>
        string.Create(CultureInfo.InvariantCulture, $"{SubtitleFontScalePercent}%");

    public string SubtitleVerticalMarginLabel =>
        string.Create(CultureInfo.InvariantCulture, $"{SubtitleVerticalMarginPercent}%");

    public AppSettings BuildSettingsSnapshot()
    {
        return new AppSettings
        {
            AutoResumeEnabled = AutoResumeEnabled,
            AutoLoadFolderToPlaylist = AutoLoadFolderToPlaylist,
            SeekStepSeconds = SeekStepSeconds,
            EndOfPlaybackAction = EndOfPlaybackAction,
            PauseOnMinimize = PauseOnMinimize,
            RenderingBackend = RenderingBackend,
            HardwareDecodingMode = HardwareDecodingMode,
            HdrToneMapping = HdrToneMapping,
            PreferredAudioLanguages = PreferredAudioLanguages,
            MaxVolumePercent = MaxVolumePercent,
            EnableStableVolume = EnableStableVolume,
            PreferredSubtitleLanguages = PreferredSubtitleLanguages,
            ExternalSubtitleAutoLoad = ExternalSubtitleAutoLoad,
            SubtitleFontFamily = SubtitleFontFamily,
            SubtitleFontScalePercent = SubtitleFontScalePercent,
            SubtitleVerticalMarginPercent = SubtitleVerticalMarginPercent,
            AppTheme = AppTheme,
            EnableLiveBlur = EnableLiveBlur,
            ControlsAutoHideSeconds = ControlsAutoHideSeconds,
            ShowChapterMarkers = ShowChapterMarkers,
            WindowResizeBehavior = WindowResizeBehavior,
            ShowSpeedBadge = ShowSpeedBadge,
            ShowResolutionBadge = ShowResolutionBadge,
            ShowHdrBadge = ShowHdrBadge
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

    public void DismissRestartPrompt()
    {
        IsRestartPromptDismissed = true;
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
            AutoResumeEnabled = normalized.AutoResumeEnabled;
            AutoLoadFolderToPlaylist = normalized.AutoLoadFolderToPlaylist;
            SeekStepSeconds = normalized.SeekStepSeconds;
            EndOfPlaybackAction = normalized.EndOfPlaybackAction;
            PauseOnMinimize = normalized.PauseOnMinimize;

            RenderingBackend = normalized.RenderingBackend;
            HardwareDecodingMode = normalized.HardwareDecodingMode;
            HdrToneMapping = normalized.HdrToneMapping;
            PreferredAudioLanguages = normalized.PreferredAudioLanguages;
            MaxVolumePercent = normalized.MaxVolumePercent;
            EnableStableVolume = normalized.EnableStableVolume;

            PreferredSubtitleLanguages = normalized.PreferredSubtitleLanguages;
            ExternalSubtitleAutoLoad = normalized.ExternalSubtitleAutoLoad;
            SubtitleFontFamily = normalized.SubtitleFontFamily;
            SubtitleFontScalePercent = normalized.SubtitleFontScalePercent;
            SubtitleVerticalMarginPercent = normalized.SubtitleVerticalMarginPercent;

            AppTheme = normalized.AppTheme;
            EnableLiveBlur = normalized.EnableLiveBlur;
            ControlsAutoHideSeconds = normalized.ControlsAutoHideSeconds;
            ShowChapterMarkers = normalized.ShowChapterMarkers;
            WindowResizeBehavior = normalized.WindowResizeBehavior;

            ShowSpeedBadge = normalized.ShowSpeedBadge;
            ShowResolutionBadge = normalized.ShowResolutionBadge;
            ShowHdrBadge = normalized.ShowHdrBadge;
        }
        finally
        {
            _isLoading = false;
        }
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsTabGeneral));
        OnPropertyChanged(nameof(IsTabVideo));
        OnPropertyChanged(nameof(IsTabAudioSubtitles));
        OnPropertyChanged(nameof(IsTabShortcuts));
        OnPropertyChanged(nameof(IsTabAbout));
    }

    partial void OnAppThemeChanged(AppTheme value)
    {
        OnPropertyChanged(nameof(IsThemeDark));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeSystem));
        PersistIfInteractive();
    }

    partial void OnEnableLiveBlurChanged(bool value) => PersistIfInteractive();

    partial void OnControlsAutoHideSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(IsAutoHideNever));
        OnPropertyChanged(nameof(IsAutoHide15));
        OnPropertyChanged(nameof(IsAutoHide25));
        OnPropertyChanged(nameof(IsAutoHide40));
        PersistIfInteractive();
    }

    partial void OnAutoResumeEnabledChanged(bool value) => PersistIfInteractive();
    partial void OnAutoLoadFolderToPlaylistChanged(bool value) => PersistIfInteractive();
    partial void OnPauseOnMinimizeChanged(bool value) => PersistIfInteractive();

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

    partial void OnIsRestartPromptDismissedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsRestartPromptVisible));
    }

    partial void OnRenderingBackendChanged(RenderingBackend value)
    {
        OnPropertyChanged(nameof(IsBackendWgl));
        OnPropertyChanged(nameof(IsBackendAngle));
        if (!_isLoading)
        {
            IsRestartPromptDismissed = false;
        }

        OnPropertyChanged(nameof(IsRestartPromptVisible));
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

    partial void OnMaxVolumePercentChanged(int value)
    {
        OnPropertyChanged(nameof(IsMaxVolume100));
        OnPropertyChanged(nameof(IsMaxVolume150));
        PersistIfInteractive();
    }

    partial void OnEnableStableVolumeChanged(bool value) => PersistIfInteractive();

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
