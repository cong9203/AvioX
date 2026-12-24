using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvioX.App.Controls;
using AvioX.App.DesignSystem.Controls;
using AvioX.App.Services;
using AvioX.App.ViewModels;
using AvioX.App.Views.Controls;
using AvioX.Core.Abstractions;
using AvioX.Core.Controllers;
using AvioX.Core.Formatting;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Media.Mpv;

namespace AvioX.App.Views;

public sealed partial class MainWindow : Window, IDisposable
{
    private static readonly Uri AppIconUri = new("avares://AvioX/Assets/app.ico");
    private static readonly Cursor HiddenCursor = new(StandardCursorType.None);
    private static readonly double[] SpeedPresets = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0];

    private enum TuneMenuPage
    {
        Main,
        Speed,
        Video,
        Audio
    }

    private enum SubtitleMenuTab
    {
        Tracks,
        Sync,
        Appearance
    }

    private const double ControlsFadeInDurationMs = 180.0;
    private const double ControlsFadeOutDurationMs = 200.0;
    private const double PlaylistDrawerOpenDurationMs = 180.0;
    private const double PlaylistDrawerCloseDurationMs = 160.0;
    private const double PlaylistDrawerSlideOffsetX = 18.0;
    private const double WarmupOpacityEpsilon = 0.002;
    private const double OverlayMenuOpenDurationMs = 180.0;
    private const double OverlayMenuCloseDurationMs = 150.0;
    private const double OverlayMenuOpenOffsetY = 10.0;
    private const double OverlayMenuCloseOffsetY = 8.0;
    private const double OverlayMenuClosedScale = 0.96;
    private const double TuneSubmenuDurationMs = 150.0;
    private const double TuneSubmenuSlideOffsetX = 16.0;
    private const double StatusPillFadeInDurationMs = 120.0;
    private const double StatusPillFadeOutDurationMs = 150.0;
    private const double HoldSpeedPillFadeInDurationMs = 100.0;
    private const double HoldSpeedPillFadeOutDurationMs = 110.0;
    private const double ResumePromptFadeInDurationMs = 150.0;
    private const double ResumePromptFadeOutDurationMs = 160.0;
    private const double ResumePromptSlideOffsetY = 6.0;

    private readonly MainWindowViewModel? _viewModel;
    private readonly IMpvRenderHost? _renderHost;
    private readonly SingleInstanceIpcService? _ipcService;
    private readonly AppUpdateService? _updateService;
    private readonly ISystemMediaTransportService? _smtcService;
    private readonly WindowsTaskbarToolbarService? _taskbarToolbarService;
    private readonly WindowsSmartAutoPauseService? _smartAutoPauseService;
    private readonly Func<SettingsViewModel>? _settingsViewModelFactory;
    private readonly DeferredMediaOpener? _deferredMediaOpener;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _fullscreenSettleTimer;
    private readonly DispatcherTimer _uncloakFallbackTimer;
    private readonly DispatcherTimer _glassDeferralFallbackTimer;
    private readonly DispatcherTimer _statusPillTimer;
    private readonly DispatcherTimer _resumePromptTimer;
    private readonly DispatcherTimer _videoClickPlayPauseTimer;
    private readonly DispatcherTimer _holdSpeedTimer;
    private readonly DispatcherTimer _statsOverlayTimer;
    private readonly HoldSpeedBoostController _holdSpeedController = new();
    private readonly InWindowTooltipController _tooltipController;
    private readonly TranslateTransform _playlistDrawerTranslate = new(PlaylistDrawerSlideOffsetX, 0.0);
    private readonly ScaleTransform _overlayMenuScale = new(OverlayMenuClosedScale, OverlayMenuClosedScale);
    private readonly TranslateTransform _overlayMenuTranslate = new(0.0, OverlayMenuOpenOffsetY);
    private readonly TranslateTransform _overlaySubmenuTranslate = new(0.0, 0.0);
    private readonly TranslateTransform _resumePromptTranslate = new(0.0, ResumePromptSlideOffsetY);
    private AvioSettingsOverlay? _settingsOverlay;
    private WindowState _preFullscreenState = WindowState.Normal;
    private bool _isFullscreenTransitionInProgress;
    private int _fullscreenTransitionGeneration;
    private int _controlsFadeGeneration;
    private bool? _lastAppliedControlsVisible;
    private int _playlistDrawerAnimGeneration;
    private int _overlayMenuAnimGeneration;
    private int _tuneSubmenuAnimGeneration;
    private int _statusPillAnimGeneration;
    private int _holdSpeedPillAnimGeneration;
    private int _resumePromptAnimGeneration;
    private bool _isPointerOverResumePrompt;
    private bool _isRebuildingSubtitleMenu;
    private bool _isSubtitleSecondaryComboOpen;
    private int _hoveredIslandCount;
    private PlaybackOverlayMenuKind? _activeOverlayMenuKind;
    private TuneMenuPage _activeTunePage = TuneMenuPage.Main;
    private SubtitleMenuTab _activeSubtitleTab = SubtitleMenuTab.Tracks;
    private bool _isOverlayMenuClosing;
    private bool _shutdownPrepared;
    private bool _disposed;
    private bool _initialUncloakCompleted;
    private bool _startupGlassDeferralReleased;
    private bool _backgroundUpdateCheckStarted;
    private MpvVideoView? _glVideoView;
    private MpvD3D11VideoView? _d3d11VideoView;
    private bool _fallbackToAngleCompleted;

    public MainWindow()
    {
        InitializeComponent();
        Win32WindowHelper.ApplyInitialThemeBackground(this);
        Win32WindowHelper.ApplyImmersiveDarkMode(this);
        TryLoadWindowIcon();

        _autoHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _autoHideTimer.Tick += OnAutoHideTimerTick;

        // Bounded settle timer so DWMWA_TRANSITIONS_FORCEDISABLED stays active across Win32's
        // intermediate SWP_FRAMECHANGED steps during Fullscreen enter/exit, then reliably restores 0.
        _fullscreenSettleTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(110)
        };
        _fullscreenSettleTimer.Tick += OnFullscreenSettleTimerTick;

        _uncloakFallbackTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _uncloakFallbackTimer.Tick += OnUncloakFallbackTimerTick;

        _glassDeferralFallbackTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1200)
        };
        _glassDeferralFallbackTimer.Tick += OnGlassDeferralFallbackTimerTick;

        _statusPillTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1800)
        };
        _statusPillTimer.Tick += OnStatusPillTimerTick;

        _resumePromptTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _resumePromptTimer.Tick += OnResumePromptTimerTick;

        _videoClickPlayPauseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(180)
        };
        _videoClickPlayPauseTimer.Tick += OnVideoClickPlayPauseTimerTick;

        _holdSpeedTimer = new DispatcherTimer
        {
            Interval = HoldSpeedBoostController.HoldThreshold
        };
        _holdSpeedTimer.Tick += OnHoldSpeedTimerTick;

        _statsOverlayTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _statsOverlayTimer.Tick += OnStatsOverlayTimerTick;

        PlaylistDrawer.RenderTransform = _playlistDrawerTranslate;
        TransformGroup overlayMenuTransform = new();
        overlayMenuTransform.Children.Add(_overlayMenuScale);
        overlayMenuTransform.Children.Add(_overlayMenuTranslate);
        OverlayMenuSurface.RenderTransform = overlayMenuTransform;
        OverlayMenuItemsPanel.RenderTransform = _overlaySubmenuTranslate;
        ResumePromptPill.RenderTransform = _resumePromptTranslate;

        _tooltipController = new InWindowTooltipController(this, RootGrid, InWindowTooltip, InWindowTooltipText);

        PropertyChanged += OnWindowPropertyChanged;
        ActualThemeVariantChanged += OnWindowThemeVariantChanged;
        Deactivated += OnWindowDeactivated;
        PointerEntered += OnWindowPointerEntered;
        PointerExited += OnWindowPointerExited;
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

        DragDrop.AddDragEnterHandler(this, OnDragEnter);
        DragDrop.AddDragLeaveHandler(this, OnDragLeave);
        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDropHandler(this, OnDrop);

        WireIslandEvents();
    }

    public MainWindow(
        MainWindowViewModel viewModel,
        IMpvRenderHost renderHost,
        SingleInstanceIpcService ipcService,
        Func<SettingsViewModel> settingsViewModelFactory,
        AppUpdateService? updateService = null,
        ISystemMediaTransportService? smtcService = null,
        WindowsTaskbarToolbarService? taskbarToolbarService = null,
        WindowsSmartAutoPauseService? smartAutoPauseService = null)
        : this()
    {
        _viewModel = viewModel;
        _renderHost = renderHost;
        _ipcService = ipcService;
        _updateService = updateService;
        _smtcService = smtcService;
        _taskbarToolbarService = taskbarToolbarService;
        _smartAutoPauseService = smartAutoPauseService;
        _settingsViewModelFactory = settingsViewModelFactory;
        _updateService?.SetBeforeRestartCallback(PrepareForUpdateRestart);
        _deferredMediaOpener = new DeferredMediaOpener(
            () => _renderHost?.IsInitialized == true,
            paths => Dispatcher.UIThread.Post(() => _ = OpenPathsAndRedrawAsync(paths)));
        DataContext = viewModel;

        MountVideoSurface(App.ActiveRenderingBackend);
        renderHost.RenderInitialized += OnRenderHostInitialized;

        viewModel.VideoSizeAvailable += OnVideoSizeAvailable;
        viewModel.TransportIconsInvalidated += OnTransportIconsInvalidated;
        viewModel.TransportStateChanged += OnTransportStateChanged;
        viewModel.RepeatModeVisualChanged += OnRepeatModeVisualChanged;
        viewModel.ExternalSubtitleLoaded += OnExternalSubtitleLoaded;
        viewModel.SubtitleStateChanged += OnViewModelSubtitleStateChanged;
        viewModel.AutoHide.VisibilityChanged += OnAutoHideVisibilityChanged;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        ipcService.ArgumentsReceived += OnIpcArgumentsReceived;

        if (_smtcService is not null)
        {
            _smtcService.CommandReceived += OnSystemMediaCommandReceived;
        }

        if (_taskbarToolbarService is not null)
        {
            _taskbarToolbarService.CommandReceived += OnSystemMediaCommandReceived;
            _taskbarToolbarService.HookWindow(this);
        }

        if (_smartAutoPauseService is not null)
        {
            _smartAutoPauseService.PauseRequested += OnSmartAutoPauseRequested;
            _smartAutoPauseService.HookWindow(this);
        }

        TitleBarIsland.UpdateMaximizeRestoreIcon(WindowState == WindowState.Maximized);
        TitleBarIsland.UpdatePinIcon(Topmost);
        TitleBarIsland.UpdatePlaylistIcon(viewModel.IsPlaylistDrawerOpen);
        PlaylistDrawer.UpdateShuffleIcon(viewModel.IsShuffleEnabled);
        PlaylistDrawer.UpdateRepeatIcon(viewModel.RepeatMode);
        SyncTransportIcons();
        ApplyControlsVisibility();
        _autoHideTimer.Start();
    }

    protected override void OnApplyTemplate(Avalonia.Controls.Primitives.TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        Win32WindowHelper.ApplyInitialThemeBackground(this);
        Win32WindowHelper.ApplyImmersiveDarkMode(this);
        if (!_initialUncloakCompleted && !_shutdownPrepared)
        {
            Win32WindowHelper.SetCloaked(this, cloaked: true);
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        Win32WindowHelper.ApplyInitialThemeBackground(this);
        if (!_initialUncloakCompleted && !_shutdownPrepared)
        {
            Win32WindowHelper.SetCloaked(this, cloaked: true);
        }

        Win32WindowHelper.ApplyImmersiveDarkMode(this);
        base.OnOpened(e);
        Win32WindowHelper.EnableNativeWindowAnimations(this);
        Win32WindowHelper.ApplyWindowCornerPreference(this);
        ApplyMaximizedOffScreenInset();
        _viewModel?.UpdateViewportHeight(RootGrid.Bounds.Height);

        if (OperatingSystem.IsWindows())
        {
            IPlatformHandle? platformHandle = TryGetPlatformHandle();
            if (platformHandle is not null && platformHandle.Handle != nint.Zero)
            {
                _smtcService?.Attach(platformHandle.Handle);
            }

            _taskbarToolbarService?.InitializeForWindow(this);
            _smartAutoPauseService?.InitializeForWindow(this);
            if (_viewModel is not null)
            {
                SyncSystemTransportState(_viewModel.BuildTransportState());
            }
        }

        if (!_initialUncloakCompleted && !_shutdownPrepared)
        {
            _uncloakFallbackTimer.Stop();
            _uncloakFallbackTimer.Start();
            RequestAnimationFrame(_ => RequestAnimationFrame(_ => UncloakWindowOnce()));
        }

        if (_viewModel is not null && App.StartupFilePaths is { Count: > 0 } startupPaths)
        {
            IReadOnlyList<string> paths = startupPaths;
            App.StartupFilePaths = null;
            if (_d3d11VideoView is not null)
            {
                _d3d11VideoView.HasPendingMedia = true;
            }

            _deferredMediaOpener?.EnqueueOrOpen(paths);
        }

        if (_renderHost?.IsInitialized == true)
        {
            _deferredMediaOpener?.MarkReady();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _uncloakFallbackTimer.Stop();
        _glassDeferralFallbackTimer.Stop();
        Win32WindowHelper.SetCloaked(this, cloaked: true);
        PrepareShutdownOnce();
        base.OnClosing(e);
    }

    private void OnUncloakFallbackTimerTick(object? sender, EventArgs e)
    {
        UncloakWindowOnce();
    }

    private void OnGlassDeferralFallbackTimerTick(object? sender, EventArgs e)
    {
        ReleaseStartupGlassDeferralOnce();
    }

    private void OnD3D11InitializationSettled(object? sender, EventArgs e)
    {
        // When launching directly into a video, wait for the first video frame to be queued
        // (bounded by _glassDeferralFallbackTimer) so video presentation is never held back
        // by Liquid Glass activation. On idle cold open, release Liquid Glass immediately.
        if (_viewModel?.HasActiveMedia == true || _deferredMediaOpener?.HasPendingPaths == true)
        {
            return;
        }

        Dispatcher.UIThread.Post(ReleaseStartupGlassDeferralOnce, DispatcherPriority.Background);
    }

    private void OnD3D11FirstFramePresented(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(ReleaseStartupGlassDeferralOnce, DispatcherPriority.Background);
    }

    private void ReleaseStartupGlassDeferralOnce()
    {
        _glassDeferralFallbackTimer.Stop();
        if (_startupGlassDeferralReleased || _shutdownPrepared)
        {
            return;
        }

        _startupGlassDeferralReleased = true;
        GlassSurface.SetStartupGlassDeferral(false);
    }

    private void UncloakWindowOnce()
    {
        _uncloakFallbackTimer.Stop();
        if (_initialUncloakCompleted || _shutdownPrepared)
        {
            return;
        }

        _initialUncloakCompleted = true;
        Win32WindowHelper.SetCloaked(this, cloaked: false);

        // Now that Frame 1 is painted and visible on screen, kick off background D3D11 + libmpv
        // initialization immediately (zero contention before first paint; DeferredMediaOpener works
        // seamlessly for direct video launches). Release LiquidGlassSurface deferral as soon as
        // D3D11 probe finishes (or after a short fallback timeout on ANGLE/WGL) so the SkSL shader
        // compile neither delays first paint nor stalls the 64x64 GPU interop probe.
        if (_d3d11VideoView is not null)
        {
            _d3d11VideoView.BeginInitialization();
            _glassDeferralFallbackTimer.Stop();
            _glassDeferralFallbackTimer.Start();
        }
        else
        {
            RequestAnimationFrame(_ =>
                Dispatcher.UIThread.Post(ReleaseStartupGlassDeferralOnce, DispatcherPriority.Background));
        }

        if (!_backgroundUpdateCheckStarted &&
            _updateService is not null &&
            _viewModel?.CurrentSettings.AutoCheckForUpdates != false)
        {
            _backgroundUpdateCheckStarted = true;
            _ = _updateService.CheckForUpdatesAsync(isBackgroundCheck: true);
        }
    }

    private void PrepareForUpdateRestart()
    {
        _settingsOverlay?.FlushPendingSettingsSync();
        Win32WindowHelper.SetCloaked(this, cloaked: true);
        PrepareShutdownOnce();
        _ipcService?.Dispose();
    }

    private void PrepareShutdownOnce()
    {
        if (_shutdownPrepared)
        {
            return;
        }

        _shutdownPrepared = true;
        _controlsFadeGeneration++;
        _playlistDrawerAnimGeneration++;
        _overlayMenuAnimGeneration++;
        _tuneSubmenuAnimGeneration++;
        _statusPillAnimGeneration++;
        _holdSpeedPillAnimGeneration++;
        _resumePromptAnimGeneration++;
        _autoHideTimer.Stop();
        _statusPillTimer.Stop();
        _resumePromptTimer.Stop();
        _videoClickPlayPauseTimer.Stop();
        _holdSpeedTimer.Stop();
        CancelHoldSpeedBoost();
        RestoreFullscreenTransitionGuard();
        _tooltipController.Hide();
        CloseOverlayMenu(immediate: true);
        CloseSettingsOverlay(immediate: true);
        ReleaseResumePromptHoverState();
        ResumePromptPill.Opacity = 0.0;
        ResumePromptPill.IsVisible = false;
        ResumePromptPill.IsHitTestVisible = false;
        if (_viewModel is not null)
        {
            _viewModel.IsResumePromptBlurActive = false;
            _viewModel.DismissResumePrompt();
        }

        _smtcService?.Clear();

        // Capture plain immutable resume data on UI thread before halting libmpv and persisting off-context.
        ResumeEntry? resumeSnapshot = _viewModel?.TryCaptureResumeSnapshot();

        // Immediately stop new frame redraws/events and begin async libmpv audio/demuxer teardown.
        _renderHost?.BeginShutdown();

        if (_viewModel is not null)
        {
            Task flushAudioTask = Task.Run(() => _viewModel.FlushPendingAudioStateAsync());
            _ = flushAudioTask.Wait(TimeSpan.FromMilliseconds(500));

            if (resumeSnapshot is not null)
            {
                Task saveTask = Task.Run(() => _viewModel.SaveResumeSnapshotAsync(resumeSnapshot));
                _ = saveTask.Wait(TimeSpan.FromMilliseconds(500));
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _autoHideTimer.Stop();
        _autoHideTimer.Tick -= OnAutoHideTimerTick;
        _fullscreenSettleTimer.Stop();
        _fullscreenSettleTimer.Tick -= OnFullscreenSettleTimerTick;
        _uncloakFallbackTimer.Stop();
        _uncloakFallbackTimer.Tick -= OnUncloakFallbackTimerTick;
        _glassDeferralFallbackTimer.Stop();
        _glassDeferralFallbackTimer.Tick -= OnGlassDeferralFallbackTimerTick;
        _statusPillTimer.Stop();
        _statusPillTimer.Tick -= OnStatusPillTimerTick;
        _resumePromptTimer.Stop();
        _resumePromptTimer.Tick -= OnResumePromptTimerTick;
        _videoClickPlayPauseTimer.Stop();
        _videoClickPlayPauseTimer.Tick -= OnVideoClickPlayPauseTimerTick;
        _holdSpeedTimer.Stop();
        _holdSpeedTimer.Tick -= OnHoldSpeedTimerTick;
        _statsOverlayTimer.Stop();
        _statsOverlayTimer.Tick -= OnStatsOverlayTimerTick;
        if (_settingsOverlay is not null)
        {
            _settingsOverlay.CloseRequested -= OnSettingsOverlayCloseRequested;
            _settingsOverlay.Dispose();
            _settingsOverlay = null;
        }

        _tooltipController.Dispose();

        ActualThemeVariantChanged -= OnWindowThemeVariantChanged;
        Deactivated -= OnWindowDeactivated;
        PointerEntered -= OnWindowPointerEntered;
        PointerExited -= OnWindowPointerExited;
        RemoveHandler(KeyDownEvent, OnPreviewKeyDown);

        DetachVideoSurfaces();

        if (_renderHost is not null)
        {
            _renderHost.RenderInitialized -= OnRenderHostInitialized;
        }

        if (_ipcService is not null)
        {
            _ipcService.ArgumentsReceived -= OnIpcArgumentsReceived;
        }

        if (_smtcService is not null)
        {
            _smtcService.CommandReceived -= OnSystemMediaCommandReceived;
            _smtcService.Dispose();
        }

        if (_taskbarToolbarService is not null)
        {
            _taskbarToolbarService.CommandReceived -= OnSystemMediaCommandReceived;
            _taskbarToolbarService.Dispose();
        }

        if (_smartAutoPauseService is not null)
        {
            _smartAutoPauseService.PauseRequested -= OnSmartAutoPauseRequested;
            _smartAutoPauseService.Dispose();
        }

        if (_viewModel is not null)
        {
            _viewModel.VideoSizeAvailable -= OnVideoSizeAvailable;
            _viewModel.TransportIconsInvalidated -= OnTransportIconsInvalidated;
            _viewModel.TransportStateChanged -= OnTransportStateChanged;
            _viewModel.RepeatModeVisualChanged -= OnRepeatModeVisualChanged;
            _viewModel.ExternalSubtitleLoaded -= OnExternalSubtitleLoaded;
            _viewModel.SubtitleStateChanged -= OnViewModelSubtitleStateChanged;
            _viewModel.AutoHide.VisibilityChanged -= OnAutoHideVisibilityChanged;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.Dispose();
        }

        TitleBarIsland.Dispose();
        Dispose();
        base.OnClosed(e);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (Dispatcher.UIThread.CheckAccess())
        {
            IdleBrandLogoImage.Source = null;
        }
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (_viewModel.IsSettingsOpen)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (_settingsOverlay?.TryHandleEscape() != true)
                {
                    CloseSettingsOverlay();
                }

                return;
            }

            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.OemComma)
            {
                e.Handled = true;
                CloseSettingsOverlay();
            }

            return;
        }

        if (e.Source is Visual sourceVisual && sourceVisual.FindAncestorOfType<TextBox>(includeSelf: true) is not null)
        {
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.O)
        {
            e.Handled = true;
            _ = OpenVideoPickerAsync();
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.OemComma)
        {
            e.Handled = true;
            ToggleSettingsOverlay();
            return;
        }

        if (e.KeyModifiers == KeyModifiers.Alt)
        {
            if (e.Key == Key.Left)
            {
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.MovePreviousTrackAsync();
                return;
            }

            if (e.Key == Key.Right)
            {
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.MoveNextTrackAsync();
                return;
            }
        }

        if (e.KeyModifiers == KeyModifiers.Shift)
        {
            if (e.Key == Key.Z)
            {
                e.Handled = true;
                _ = StepAudioDelayFromHotkeyAsync(-1);
                return;
            }

            if (e.Key == Key.X)
            {
                e.Handled = true;
                _ = StepAudioDelayFromHotkeyAsync(1);
                return;
            }
        }

        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (TryMapPercentageDigit(e.Key, out int percentageDigit))
        {
            if (!_viewModel.IsOverlayMenuOpen)
            {
                e.Handled = true;
                _ = JumpToPercentageDigitAsync(percentageDigit);
            }

            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                if (_viewModel.HasActiveMedia)
                {
                    bool willPause = _viewModel.IsPlaying;
                    _ = _viewModel.TogglePlayPauseAsync();
                    ShowPlaybackStatusPill(
                        willPause ? "Paused" : "Playing",
                        willPause ? AvioIconKind.Pause : AvioIconKind.Play);
                }

                break;

            case Key.Left:
                {
                    e.Handled = true;
                    int step = _viewModel.CurrentSettings.SeekStepSeconds;
                    bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
                    if (!keepHudHidden)
                    {
                        _viewModel.AutoHide.NotifyUserActivity();
                    }

                    if (_viewModel.HasActiveMedia)
                    {
                        _ = _viewModel.SeekRelativeAsync(-step);
                        ShowPlaybackStatusPill($"-{step}s", AvioIconKind.Rewind);
                    }

                    break;
                }

            case Key.Right:
                {
                    e.Handled = true;
                    int step = _viewModel.CurrentSettings.SeekStepSeconds;
                    bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
                    if (!keepHudHidden)
                    {
                        _viewModel.AutoHide.NotifyUserActivity();
                    }

                    if (_viewModel.HasActiveMedia)
                    {
                        _ = _viewModel.SeekRelativeAsync(step);
                        ShowPlaybackStatusPill($"+{step}s", AvioIconKind.FastForward);
                    }

                    break;
                }

            case Key.Up:
                {
                    e.Handled = true;
                    bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
                    if (!keepHudHidden)
                    {
                        _viewModel.AutoHide.NotifyUserActivity();
                    }

                    _ = _viewModel.AdjustVolumeAsync(5.0);
                    int nextVolume = (int)Math.Round(_viewModel.Volume);
                    ShowPlaybackStatusPill($"Volume {nextVolume}%", ResolveVolumeOsdIcon(nextVolume, _viewModel.IsMuted));

                    break;
                }

            case Key.Down:
                {
                    e.Handled = true;
                    bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
                    if (!keepHudHidden)
                    {
                        _viewModel.AutoHide.NotifyUserActivity();
                    }

                    _ = _viewModel.AdjustVolumeAsync(-5.0);
                    int nextVolume = (int)Math.Round(_viewModel.Volume);
                    ShowPlaybackStatusPill($"Volume {nextVolume}%", ResolveVolumeOsdIcon(nextVolume, _viewModel.IsMuted));

                    break;
                }

            case Key.M:
                {
                    e.Handled = true;
                    bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
                    bool nextMuted = !_viewModel.IsMuted;
                    if (!keepHudHidden)
                    {
                        _viewModel.AutoHide.NotifyUserActivity();
                    }

                    _ = _viewModel.ToggleMuteAsync();
                    int currentVolume = (int)Math.Round(_viewModel.Volume);
                    ShowPlaybackStatusPill(
                        nextMuted ? "Muted" : $"Volume {currentVolume}%",
                        nextMuted ? AvioIconKind.SpeakerSlash : ResolveVolumeOsdIcon(currentVolume, isMuted: false));

                    break;
                }

            case Key.L:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _viewModel.TogglePlaylistDrawer();
                break;

            case Key.PageUp:
                e.Handled = true;
                _ = JumpToPreviousChapterAsync();
                break;

            case Key.PageDown:
                e.Handled = true;
                _ = JumpToNextChapterAsync();
                break;

            case Key.B:
                e.Handled = true;
                _ = ToggleAbLoopCycleAsync();
                break;

            case Key.OemPeriod:
                e.Handled = true;
                _ = StepFrameFromHotkeyAsync(forward: true);
                break;

            case Key.OemComma:
                e.Handled = true;
                _ = StepFrameFromHotkeyAsync(forward: false);
                break;

            case Key.V:
                e.Handled = true;
                _ = ToggleSubtitleVisibilityFromHotkeyAsync();
                break;

            case Key.Z:
                e.Handled = true;
                _ = StepSubtitleDelayFromHotkeyAsync(-1);
                break;

            case Key.X:
                e.Handled = true;
                _ = StepSubtitleDelayFromHotkeyAsync(1);
                break;

            case Key.F:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                ToggleFullscreen();
                break;

            case Key.I:
            case Key.Tab:
                e.Handled = true;
                _viewModel.ToggleStatsOverlay();
                break;

            case Key.Escape:
                if (CloseOverlayMenu())
                {
                    e.Handled = true;
                }
                else if (_viewModel.IsPlaylistDrawerOpen)
                {
                    e.Handled = true;
                    _viewModel.IsPlaylistDrawerOpen = false;
                }
                else if (WindowState == WindowState.FullScreen)
                {
                    e.Handled = true;
                    ExitFullscreen();
                }
                break;
        }
    }

    private void WireIslandEvents()
    {
        TitleBarIsland.DragMoveRequested += (_, e) => BeginMoveDrag(e);
        TitleBarIsland.OpenFileRequested += (_, _) => _ = OpenVideoPickerAsync();
        TitleBarIsland.PinToggleRequested += (_, _) => TogglePin();
        TitleBarIsland.PlaylistToggleRequested += (_, _) => _viewModel?.TogglePlaylistDrawer();
        TitleBarIsland.SettingsRequested += (_, _) => ToggleSettingsOverlay();
        TitleBarIsland.MinimizeRequested += (_, _) => MinimizeWindow();
        TitleBarIsland.MaximizeRestoreRequested += (_, _) => ToggleMaximizeRestore();
        TitleBarIsland.CloseRequested += (_, _) => Close();

        PlaybackIsland.PreviousTrackRequested += (_, _) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.MovePreviousTrackAsync();
            }
        };
        PlaybackIsland.PlayPauseRequested += (_, _) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.TogglePlayPauseAsync();
            }
        };
        PlaybackIsland.NextTrackRequested += (_, _) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.MoveNextTrackAsync();
            }
        };
        PlaybackIsland.MuteToggleRequested += (_, _) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.ToggleMuteAsync();
            }
        };
        PlaybackIsland.SeekRequested += (_, seconds) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.SeekToSecondsAsync(seconds);
            }
        };
        PlaybackIsland.VolumeChangeRequested += (_, volume) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.SetVolumeAsync(volume);
            }
        };
        PlaybackIsland.OverlayMenuRequested += OnOverlayMenuRequested;
        PlaybackIsland.FullscreenToggleRequested += (_, _) => ToggleFullscreen();
        PlaybackIsland.SliderDragStateChanged += (_, dragging) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.AutoHide.IsDraggingSlider = dragging;
            }
        };

        PlaylistDrawer.CloseRequested += (_, _) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.IsPlaylistDrawerOpen = false;
            }
        };
        PlaylistDrawer.ShuffleToggleRequested += (_, _) => _viewModel?.ToggleShuffle();
        PlaylistDrawer.RepeatCycleRequested += (_, _) => _viewModel?.CycleRepeatMode();
        PlaylistDrawer.AddFilesRequested += (_, _) => _ = AddVideosToPlaylistPickerAsync();
        PlaylistDrawer.ClearRequested += (_, _) => _viewModel?.ClearPlaylist();
        PlaylistDrawer.ItemSelected += (_, index) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.SelectPlaylistIndexAsync(index);
            }
        };
        PlaylistDrawer.ItemRemoveRequested += (_, index) => _viewModel?.RemovePlaylistItemAt(index);
    }

    private void TryLoadWindowIcon()
    {
        if (AssetLoader.Exists(AppIconUri))
        {
            using Stream iconStream = AssetLoader.Open(AppIconUri);
            Icon = new WindowIcon(iconStream);
        }

        Bitmap? logoBitmap = AppBrandAssets.GetBrandLogo();
        if (logoBitmap is not null)
        {
            IdleBrandLogoImage.Source = logoBitmap;
            IdleBrandLogoImage.IsVisible = true;
        }
    }

    private void OnSettingsOverlayCloseRequested(object? sender, EventArgs e)
    {
        CloseSettingsOverlay();
    }

    private void OnStatsOverlayTimerTick(object? sender, EventArgs e)
    {
        if (_viewModel is { IsStatsOverlayVisible: true })
        {
            _viewModel.RefreshPlaybackStats();
        }
        else
        {
            _statsOverlayTimer.Stop();
        }
    }

    private async Task JumpToPreviousChapterAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        ChapterInfo? chapter = await _viewModel.SeekPreviousChapterAsync();
        if (chapter is not null)
        {
            _viewModel.AutoHide.NotifyUserActivity();
            string title = string.IsNullOrWhiteSpace(chapter.Title)
                ? $"Chapter {chapter.Index + 1}"
                : chapter.Title;
            ShowPlaybackStatusPill($"Chapter: {title}", AvioIconKind.BookmarkSimple);
        }
    }

    private async Task JumpToNextChapterAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        ChapterInfo? chapter = await _viewModel.SeekNextChapterAsync();
        if (chapter is not null)
        {
            _viewModel.AutoHide.NotifyUserActivity();
            string title = string.IsNullOrWhiteSpace(chapter.Title)
                ? $"Chapter {chapter.Index + 1}"
                : chapter.Title;
            ShowPlaybackStatusPill($"Chapter: {title}", AvioIconKind.BookmarkSimple);
        }
    }

    private async Task ToggleAbLoopCycleAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        string? status = await _viewModel.CycleAbLoopAsync();
        if (!string.IsNullOrWhiteSpace(status))
        {
            _viewModel.AutoHide.NotifyUserActivity();
            ShowPlaybackStatusPill(status, AvioIconKind.Repeat);
        }
    }

    private static bool TryMapPercentageDigit(Key key, out int digit)
    {
        switch (key)
        {
            case >= Key.D0 and <= Key.D9:
                digit = key - Key.D0;
                return true;
            case >= Key.NumPad0 and <= Key.NumPad9:
                digit = key - Key.NumPad0;
                return true;
            default:
                digit = -1;
                return false;
        }
    }

    private async Task JumpToPercentageDigitAsync(int digit)
    {
        if (_viewModel is not { HasActiveMedia: true })
        {
            return;
        }

        string? osd = await _viewModel.SeekToPercentageDigitAsync(digit);
        if (!string.IsNullOrWhiteSpace(osd))
        {
            bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
            if (!keepHudHidden)
            {
                _viewModel.AutoHide.NotifyUserActivity();
            }

            ShowPlaybackStatusPill(osd, AvioIconKind.FastForward);
        }
    }

    private async Task StepFrameFromHotkeyAsync(bool forward)
    {
        if (_viewModel is not { HasActiveMedia: true })
        {
            return;
        }

        CancelHoldSpeedBoost();
        await _viewModel.StepFrameAsync(forward);
        bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
        if (!keepHudHidden)
        {
            _viewModel.AutoHide.NotifyUserActivity();
        }

        ShowPlaybackStatusPill(
            forward ? "Next Frame" : "Previous Frame",
            forward ? AvioIconKind.SkipForward : AvioIconKind.SkipBack);
    }

    private async Task ToggleSubtitleVisibilityFromHotkeyAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        bool nextVisible = !_viewModel.IsSubtitleVisible;
        await _viewModel.ToggleSubtitleVisibilityAsync();
        bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
        if (!keepHudHidden)
        {
            _viewModel.AutoHide.NotifyUserActivity();
        }

        ShowPlaybackStatusPill(
            nextVisible ? "Subtitles: On" : "Subtitles: Off",
            AvioIconKind.Subtitles);
    }

    private async Task StepSubtitleDelayFromHotkeyAsync(int steps)
    {
        if (_viewModel is not { HasActiveMedia: true })
        {
            return;
        }

        await _viewModel.StepSubtitleDelayAsync(steps);
        bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
        if (!keepHudHidden)
        {
            _viewModel.AutoHide.NotifyUserActivity();
        }

        ShowPlaybackStatusPill($"Subtitle Delay: {_viewModel.SubtitleDelayLabel}", AvioIconKind.Subtitles);
    }

    private async Task StepAudioDelayFromHotkeyAsync(int steps)
    {
        if (_viewModel is not { HasActiveMedia: true })
        {
            return;
        }

        await _viewModel.StepAudioDelayAsync(steps);
        bool keepHudHidden = _viewModel.IsFullscreen && !_viewModel.AreControlsVisible;
        if (!keepHudHidden)
        {
            _viewModel.AutoHide.NotifyUserActivity();
        }

        ShowPlaybackStatusPill($"Audio Delay: {_viewModel.AudioDelayLabel}", AvioIconKind.Headphones);
    }

    private void OnExternalSubtitleLoaded(object? sender, string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && !_shutdownPrepared && !string.IsNullOrWhiteSpace(message))
            {
                ShowPlaybackStatusPill(message, AvioIconKind.Subtitles);
            }
        });
    }

    private void OnViewModelSubtitleStateChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed ||
                _shutdownPrepared ||
                _isRebuildingSubtitleMenu ||
                _isSubtitleSecondaryComboOpen ||
                _viewModel is not { IsOverlayMenuOpen: true } ||
                _isOverlayMenuClosing ||
                _activeOverlayMenuKind != PlaybackOverlayMenuKind.Subtitle)
            {
                return;
            }

            _isRebuildingSubtitleMenu = true;
            try
            {
                BuildSubtitleOverlayMenu();
                PositionOverlayMenuAboveAnchor();
            }
            finally
            {
                _isRebuildingSubtitleMenu = false;
            }
        });
    }

    private static AvioIconKind ResolveVolumeOsdIcon(double volume, bool isMuted)
    {
        return isMuted || volume <= 0.1
            ? AvioIconKind.SpeakerSlash
            : volume < 50.0 ? AvioIconKind.SpeakerLow : AvioIconKind.SpeakerHigh;
    }

    private void ShowPlaybackStatusPill(string message, AvioIconKind? icon = null)
    {
        PlaybackStatusPillText.Text = message;
        if (icon.HasValue)
        {
            PlaybackStatusPillIcon.Kind = icon.Value;
            PlaybackStatusPillIcon.IsVisible = true;
        }
        else
        {
            PlaybackStatusPillIcon.IsVisible = false;
        }

        int generation = ++_statusPillAnimGeneration;
        double startOpacity = PlaybackStatusPill.IsVisible ? PlaybackStatusPill.Opacity : 0.0;
        if (_viewModel is not null)
        {
            _viewModel.IsStatusPillBlurActive = true;
        }

        if (!PlaybackStatusPill.IsVisible)
        {
            PlaybackStatusPill.Opacity = 0.0;
            PlaybackStatusPill.IsVisible = true;
        }

        RunCubicEaseOutAnimation(
            () => _statusPillAnimGeneration == generation,
            StatusPillFadeInDurationMs,
            eased => PlaybackStatusPill.Opacity = startOpacity + ((1.0 - startOpacity) * eased));

        _statusPillTimer.Stop();
        _statusPillTimer.Start();
    }

    private void OnTransportStateChanged(object? sender, SystemMediaTransportState state)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            SyncSystemTransportState(state);
        }
        else
        {
            Dispatcher.UIThread.Post(() => SyncSystemTransportState(state));
        }
    }

    private void SyncSystemTransportState(SystemMediaTransportState state)
    {
        if (_disposed || _shutdownPrepared)
        {
            return;
        }

        _smtcService?.UpdateState(state);
        _taskbarToolbarService?.UpdateState(state);
    }

    private void OnSystemMediaCommandReceived(object? sender, SystemMediaCommand command)
    {
        if (_disposed || _shutdownPrepared)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && !_shutdownPrepared && _viewModel is not null)
            {
                _ = _viewModel.HandleSystemMediaCommandAsync(command);
            }
        });
    }

    private void OnSmartAutoPauseRequested(object? sender, EventArgs e)
    {
        if (_disposed || _shutdownPrepared)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed &&
                !_shutdownPrepared &&
                _viewModel is not null &&
                _viewModel.CurrentSettings.SmartAutoPause)
            {
                _ = _viewModel.PauseIfPlayingAsync();
            }
        });
    }

    private void OnResumePromptTimerTick(object? sender, EventArgs e)
    {
        if (_disposed || _shutdownPrepared || _viewModel is null)
        {
            _resumePromptTimer.Stop();
            return;
        }

        _ = _viewModel.ResumePrompt.Tick();
    }

    private void OnResumePromptAcceptClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_viewModel is not null)
        {
            _ = _viewModel.AcceptResumePromptAsync();
        }
    }

    private void OnResumePromptDismissClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _viewModel?.DismissResumePrompt();
    }

    private void OnResumePromptPointerEntered(object? sender, PointerEventArgs e)
    {
        if (_isPointerOverResumePrompt)
        {
            return;
        }

        _isPointerOverResumePrompt = true;
        _viewModel?.ResumePrompt.SetPointerHovered(true);
        OnIslandPointerEntered(sender, e);
    }

    private void OnResumePromptPointerExited(object? sender, PointerEventArgs e)
    {
        ReleaseResumePromptHoverState();
    }

    private void ReleaseResumePromptHoverState()
    {
        if (!_isPointerOverResumePrompt)
        {
            return;
        }

        _isPointerOverResumePrompt = false;
        _viewModel?.ResumePrompt.SetPointerHovered(false);
        _hoveredIslandCount = Math.Max(0, _hoveredIslandCount - 1);
        if (_viewModel is not null)
        {
            _viewModel.AutoHide.IsPointerOverControls = _hoveredIslandCount > 0;
        }
    }

    private void OnResumePromptPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnResumePromptDoubleTapped(object? sender, TappedEventArgs e)
    {
        e.Handled = true;
    }

    private void UpdateResumePromptVisibility(bool visible)
    {
        int generation = ++_resumePromptAnimGeneration;

        if (visible)
        {
            bool wasVisible = ResumePromptPill.IsVisible;
            double startOpacity = wasVisible ? ResumePromptPill.Opacity : 0.0;
            double startOffsetY = wasVisible ? _resumePromptTranslate.Y : ResumePromptSlideOffsetY;

            if (_viewModel is not null)
            {
                _viewModel.IsResumePromptBlurActive = true;
            }

            if (!wasVisible)
            {
                ResumePromptPill.Opacity = 0.0;
                _resumePromptTranslate.Y = ResumePromptSlideOffsetY;
                ResumePromptPill.IsVisible = true;
            }

            ResumePromptPill.IsHitTestVisible = true;
            _resumePromptTimer.Start();

            RunCubicEaseOutAnimation(
                () => _resumePromptAnimGeneration == generation && _viewModel is { IsResumePromptVisible: true },
                ResumePromptFadeInDurationMs,
                eased =>
                {
                    ResumePromptPill.Opacity = startOpacity + ((1.0 - startOpacity) * eased);
                    _resumePromptTranslate.Y = startOffsetY * (1.0 - eased);
                },
                onCompleted: () =>
                {
                    if (_resumePromptAnimGeneration == generation && _viewModel is { IsResumePromptVisible: true })
                    {
                        ResumePromptPill.Opacity = 1.0;
                        _resumePromptTranslate.Y = 0.0;
                    }
                });
        }
        else
        {
            _resumePromptTimer.Stop();
            ResumePromptPill.IsHitTestVisible = false;
            ReleaseResumePromptHoverState();

            if (!ResumePromptPill.IsVisible || ResumePromptPill.Opacity <= 0.001)
            {
                ResumePromptPill.Opacity = 0.0;
                _resumePromptTranslate.Y = ResumePromptSlideOffsetY;
                ResumePromptPill.IsVisible = false;
                if (_viewModel is not null)
                {
                    _viewModel.IsResumePromptBlurActive = false;
                }

                return;
            }

            double startOpacity = ResumePromptPill.Opacity;
            double startOffsetY = _resumePromptTranslate.Y;
            RunCubicEaseOutAnimation(
                () => _resumePromptAnimGeneration == generation && _viewModel is { IsResumePromptVisible: false },
                ResumePromptFadeOutDurationMs,
                eased =>
                {
                    ResumePromptPill.Opacity = startOpacity * (1.0 - eased);
                    _resumePromptTranslate.Y = startOffsetY + ((ResumePromptSlideOffsetY - startOffsetY) * eased);
                },
                onCompleted: () =>
                {
                    ResumePromptPill.Opacity = 0.0;
                    _resumePromptTranslate.Y = ResumePromptSlideOffsetY;
                    ResumePromptPill.IsVisible = false;
                    if (_viewModel is not null)
                    {
                        _viewModel.IsResumePromptBlurActive = false;
                    }
                });
        }
    }

    private void OnStatusPillTimerTick(object? sender, EventArgs e)
    {
        _statusPillTimer.Stop();
        int generation = ++_statusPillAnimGeneration;
        if (!PlaybackStatusPill.IsVisible)
        {
            if (_viewModel is not null)
            {
                _viewModel.IsStatusPillBlurActive = false;
            }

            return;
        }

        double startOpacity = PlaybackStatusPill.Opacity;
        RunCubicEaseOutAnimation(
            () => _statusPillAnimGeneration == generation,
            StatusPillFadeOutDurationMs,
            eased => PlaybackStatusPill.Opacity = startOpacity * (1.0 - eased),
            onCompleted: () =>
            {
                PlaybackStatusPill.Opacity = 0.0;
                PlaybackStatusPill.IsVisible = false;
                if (_viewModel is not null)
                {
                    _viewModel.IsStatusPillBlurActive = false;
                }
            });
    }

    private AvioSettingsOverlay GetOrCreateSettingsOverlay()
    {
        if (_settingsOverlay is null)
        {
            _settingsOverlay = new AvioSettingsOverlay();
            _settingsOverlay.CloseRequested += OnSettingsOverlayCloseRequested;
            SettingsOverlayHost.Children.Add(_settingsOverlay);
        }

        return _settingsOverlay;
    }

    private void ToggleSettingsOverlay()
    {
        if (_viewModel?.IsSettingsOpen == true || _settingsOverlay?.IsOpen == true)
        {
            CloseSettingsOverlay();
        }
        else
        {
            OpenSettingsOverlay();
        }
    }

    private void OpenSettingsOverlay()
    {
        if (_settingsViewModelFactory is null || _viewModel is null)
        {
            return;
        }

        CloseOverlayMenu();
        _tooltipController.Hide();

        AvioSettingsOverlay overlay = GetOrCreateSettingsOverlay();
        SettingsViewModel settingsViewModel = _settingsViewModelFactory();
        _viewModel.IsSettingsOpen = true;
        overlay.Open(settingsViewModel);
    }

    private void CloseSettingsOverlay(bool immediate = false)
    {
        if (_settingsOverlay?.IsOpen != true && _viewModel?.IsSettingsOpen != true)
        {
            return;
        }

        _tooltipController.Hide();
        _settingsOverlay?.Close(immediate);

        if (_viewModel is not null)
        {
            _viewModel.IsSettingsOpen = false;
        }

        if (!immediate)
        {
            FocusManager?.Focus(null);
        }
    }

    private void OnNativeLibraryMissing(object? sender, MpvLibraryNotFoundException ex)
    {
        _viewModel?.ReportNativeLibraryMissing(ex);
    }

    private void OnRenderInitializationFailed(object? sender, string message)
    {
        _viewModel?.ReportRenderError(message);
    }

    private void OnD3D11FallbackToAngleRequested(object? sender, string reason)
    {
        if (_shutdownPrepared || _fallbackToAngleCompleted)
        {
            return;
        }

        _fallbackToAngleCompleted = true;
        Trace.WriteLine($"[AvioX] Falling back from native D3D11 to ANGLE: {reason}");

        App.ActiveRenderingBackend = RenderingBackend.Angle;
        DetachVideoSurfaces();
        _renderHost?.NotifyBackendFallback(RenderingBackend.Angle);
        _viewModel?.UpdateActiveRenderingBackend(RenderingBackend.Angle);
        MountVideoSurface(RenderingBackend.Angle);
        ReleaseStartupGlassDeferralOnce();
    }

    private void MountVideoSurface(RenderingBackend backend)
    {
        DetachVideoSurfaces();

        if (_renderHost is null)
        {
            return;
        }

        if (backend == RenderingBackend.D3D11)
        {
            MpvD3D11VideoView d3d11View = new()
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                DeferInitialization = !_initialUncloakCompleted,
                HasPendingMedia = App.StartupFilePaths is { Count: > 0 } || _deferredMediaOpener?.HasPendingPaths == true,
                RenderHost = _renderHost
            };
            d3d11View.SetMediaActive(_viewModel?.HasActiveMedia == true);
            d3d11View.NativeLibraryMissing += OnNativeLibraryMissing;
            d3d11View.FallbackToAngleRequested += OnD3D11FallbackToAngleRequested;
            d3d11View.InitializationSettled += OnD3D11InitializationSettled;
            d3d11View.FirstFramePresented += OnD3D11FirstFramePresented;
            _d3d11VideoView = d3d11View;
            VideoSurfaceHost.Children.Add(d3d11View);
            return;
        }

        MpvVideoView glView = new()
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            RenderHost = _renderHost
        };
        glView.NativeLibraryMissing += OnNativeLibraryMissing;
        glView.RenderInitializationFailed += OnRenderInitializationFailed;
        _glVideoView = glView;
        VideoSurfaceHost.Children.Add(glView);
    }

    private void DetachVideoSurfaces()
    {
        if (_d3d11VideoView is not null)
        {
            _d3d11VideoView.NativeLibraryMissing -= OnNativeLibraryMissing;
            _d3d11VideoView.FallbackToAngleRequested -= OnD3D11FallbackToAngleRequested;
            _d3d11VideoView.InitializationSettled -= OnD3D11InitializationSettled;
            _d3d11VideoView.FirstFramePresented -= OnD3D11FirstFramePresented;
            _d3d11VideoView.Dispose();
            _d3d11VideoView = null;
        }

        if (_glVideoView is not null)
        {
            _glVideoView.NativeLibraryMissing -= OnNativeLibraryMissing;
            _glVideoView.RenderInitializationFailed -= OnRenderInitializationFailed;
            _glVideoView = null;
        }

        VideoSurfaceHost.Children.Clear();
    }

    private void RequestVideoImmediateRedraw()
    {
        _d3d11VideoView?.RequestImmediateRedraw();
        _glVideoView?.RequestImmediateRedraw();
    }

    private void OnIdleOpenVideoClick(object? sender, RoutedEventArgs e)
    {
        _ = OpenVideoPickerAsync();
    }

    private void OnWindowPointerEntered(object? sender, PointerEventArgs e)
    {
        Point position = e.GetPosition(RootGrid);
        _viewModel?.AutoHide.NotifyPointerEntered(position.Y, RootGrid.Bounds.Height);
    }

    private void OnWindowPointerExited(object? sender, PointerEventArgs e)
    {
        _hoveredIslandCount = 0;
        _viewModel?.AutoHide.NotifyPointerExited();
    }

    private void OnVideoPointerMoved(object? sender, PointerEventArgs e)
    {
        Point position = e.GetPosition(RootGrid);
        _viewModel?.AutoHide.NotifyPointerMoved(position.Y, RootGrid.Bounds.Height);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        CancelHoldSpeedBoost();
    }

    private void OnVideoPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.AutoHide.NotifyUserActivity();

        if (e.ClickCount >= 2)
        {
            _videoClickPlayPauseTimer.Stop();
            CancelHoldSpeedBoost(fromDoubleClick: true);
            return;
        }

        bool modalBlocking = _viewModel.IsSettingsOpen || _viewModel.IsOverlayMenuOpen || _viewModel.IsPlaylistDrawerOpen;
        Point position = e.GetPosition(VideoHitSurface);
        if (_viewModel.HasActiveMedia &&
            !modalBlocking &&
            e.ClickCount == 1 &&
            e.GetCurrentPoint(VideoHitSurface).Properties.IsLeftButtonPressed &&
            VideoInteractionSafeZone.IsClickToPauseAllowed(position.Y, VideoHitSurface.Bounds.Height))
        {
            _videoClickPlayPauseTimer.Stop();
            e.Pointer.Capture(VideoHitSurface);
            _holdSpeedController.BeginPress(_viewModel.Speed, canBoost: _viewModel.IsPlaying);
            _holdSpeedTimer.Stop();
            _holdSpeedTimer.Start();
        }
    }

    private void OnHoldSpeedTimerTick(object? sender, EventArgs e)
    {
        _holdSpeedTimer.Stop();
        if (_viewModel is not { HasActiveMedia: true, IsPlaying: true } ||
            _viewModel.IsSettingsOpen ||
            _viewModel.IsOverlayMenuOpen ||
            _viewModel.IsPlaylistDrawerOpen)
        {
            CancelHoldSpeedBoost();
            return;
        }

        HoldSpeedBoostActivation activation = _holdSpeedController.EvaluateHold();
        if (activation.ShouldActivate)
        {
            _ = _viewModel.SetSpeedAsync(activation.TargetSpeed);
            ShowHoldSpeedPill();
        }
    }

    private void OnVideoPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured == VideoHitSurface)
        {
            e.Pointer.Capture(null);
        }

        _holdSpeedTimer.Stop();
        HoldSpeedBoostReleaseResult release = _holdSpeedController.EndPress();
        if (release.WasBoostActive)
        {
            if (release.RestoreSpeed.HasValue && _viewModel is not null)
            {
                _ = _viewModel.SetSpeedAsync(release.RestoreSpeed.Value);
            }

            HideHoldSpeedPill();
            return;
        }

        if (release.ShouldAllowClickToPause && _viewModel is { HasActiveMedia: true })
        {
            _videoClickPlayPauseTimer.Stop();
            _videoClickPlayPauseTimer.Start();
        }
    }

    private void OnVideoPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        CancelHoldSpeedBoost();
    }

    private void CancelHoldSpeedBoost(bool fromDoubleClick = false)
    {
        _holdSpeedTimer.Stop();
        HoldSpeedBoostCancelResult result = fromDoubleClick
            ? _holdSpeedController.NotifyDoubleClick()
            : _holdSpeedController.Cancel();

        if (result.WasBoostActive)
        {
            if (result.RestoreSpeed.HasValue && _viewModel is not null)
            {
                _ = _viewModel.SetSpeedAsync(result.RestoreSpeed.Value);
            }

            HideHoldSpeedPill();
        }
    }

    private void ShowHoldSpeedPill()
    {
        int generation = ++_holdSpeedPillAnimGeneration;
        double startOpacity = HoldSpeedPill.IsVisible ? HoldSpeedPill.Opacity : 0.0;
        if (_viewModel is not null)
        {
            _viewModel.IsHoldSpeedPillBlurActive = true;
        }

        if (!HoldSpeedPill.IsVisible)
        {
            HoldSpeedPill.Opacity = 0.0;
            HoldSpeedPill.IsVisible = true;
        }

        RunCubicEaseOutAnimation(
            () => _holdSpeedPillAnimGeneration == generation && _holdSpeedController.IsBoostActive,
            HoldSpeedPillFadeInDurationMs,
            eased => HoldSpeedPill.Opacity = startOpacity + ((1.0 - startOpacity) * eased));
    }

    private void HideHoldSpeedPill()
    {
        int generation = ++_holdSpeedPillAnimGeneration;
        if (!HoldSpeedPill.IsVisible || HoldSpeedPill.Opacity <= 0.001)
        {
            HoldSpeedPill.Opacity = 0.0;
            HoldSpeedPill.IsVisible = false;
            if (_viewModel is not null)
            {
                _viewModel.IsHoldSpeedPillBlurActive = false;
            }

            return;
        }

        double startOpacity = HoldSpeedPill.Opacity;
        RunCubicEaseOutAnimation(
            () => _holdSpeedPillAnimGeneration == generation && !_holdSpeedController.IsBoostActive,
            HoldSpeedPillFadeOutDurationMs,
            eased => HoldSpeedPill.Opacity = startOpacity * (1.0 - eased),
            onCompleted: () =>
            {
                if (_holdSpeedPillAnimGeneration == generation && !_holdSpeedController.IsBoostActive)
                {
                    HoldSpeedPill.Opacity = 0.0;
                    HoldSpeedPill.IsVisible = false;
                    if (_viewModel is not null)
                    {
                        _viewModel.IsHoldSpeedPillBlurActive = false;
                    }
                }
            });
    }

    private void OnVideoClickPlayPauseTimerTick(object? sender, EventArgs e)
    {
        _videoClickPlayPauseTimer.Stop();
        if (_viewModel is { HasActiveMedia: true })
        {
            bool willPause = _viewModel.IsPlaying;
            _ = _viewModel.TogglePlayPauseAsync();
            ShowPlaybackStatusPill(
                willPause ? "Paused" : "Playing",
                willPause ? AvioIconKind.Pause : AvioIconKind.Play);
        }
    }

    private void OnVideoDoubleTapped(object? sender, TappedEventArgs e)
    {
        _videoClickPlayPauseTimer.Stop();
        CancelHoldSpeedBoost(fromDoubleClick: true);
        ToggleFullscreen();
    }

    private void OnIslandPointerEntered(object? sender, PointerEventArgs e)
    {
        _hoveredIslandCount++;
        if (_viewModel is not null)
        {
            _viewModel.AutoHide.IsPointerOverControls = true;
            _viewModel.AutoHide.NotifyUserActivity();
        }
    }

    private void OnIslandPointerExited(object? sender, PointerEventArgs e)
    {
        _hoveredIslandCount = Math.Max(0, _hoveredIslandCount - 1);
        if (_viewModel is not null)
        {
            _viewModel.AutoHide.IsPointerOverControls = _hoveredIslandCount > 0;
        }
    }

    private void OnAutoHideTimerTick(object? sender, EventArgs e)
    {
        _viewModel?.AutoHide.Evaluate();
    }

    private void OnAutoHideVisibilityChanged(object? sender, EventArgs e)
    {
        ApplyControlsVisibility();
    }

    private void ApplyControlsVisibility()
    {
        if (_viewModel is null)
        {
            return;
        }

        VideoHitSurface.Cursor = _viewModel.IsCursorHidden
            ? HiddenCursor
            : Cursor.Default;

        bool visible = _viewModel.AreControlsVisible;
        if (_lastAppliedControlsVisible is null)
        {
            _lastAppliedControlsVisible = visible;
            _controlsFadeGeneration++;
            _viewModel.IsControlsBlurActive = visible;
            TitleBarIsland.IsVisible = visible;
            TitleBarIsland.Opacity = visible ? 1.0 : 0.0;
            TitleBarIsland.IsHitTestVisible = visible;
            PlaybackIsland.IsVisible = visible && _viewModel.IsPlaybackIslandVisible;
            PlaybackIsland.Opacity = visible ? 1.0 : 0.0;
            PlaybackIsland.IsHitTestVisible = visible;
            return;
        }

        if (_lastAppliedControlsVisible == visible)
        {
            return;
        }

        _lastAppliedControlsVisible = visible;
        int generation = ++_controlsFadeGeneration;

        if (visible)
        {
            double startOpacity = TitleBarIsland.IsVisible ? TitleBarIsland.Opacity : 0.0;
            _viewModel.IsControlsBlurActive = true;
            TitleBarIsland.IsVisible = true;
            TitleBarIsland.IsHitTestVisible = true;
            PlaybackIsland.IsVisible = _viewModel.IsPlaybackIslandVisible;
            PlaybackIsland.IsHitTestVisible = true;

            if (startOpacity <= 0.001)
            {
                TitleBarIsland.Opacity = 0.0;
                PlaybackIsland.Opacity = 0.0;
            }

            double durationMs = Math.Max(60.0, ControlsFadeInDurationMs * (1.0 - startOpacity));
            RunCubicEaseOutAnimation(
                () => _controlsFadeGeneration == generation && _viewModel is { AreControlsVisible: true },
                durationMs,
                eased =>
                {
                    double opacity = startOpacity + ((1.0 - startOpacity) * eased);
                    TitleBarIsland.Opacity = opacity;
                    PlaybackIsland.Opacity = opacity;
                });
        }
        else
        {
            _tooltipController.Hide();
            TitleBarIsland.IsHitTestVisible = false;
            PlaybackIsland.IsHitTestVisible = false;

            double startOpacity = TitleBarIsland.IsVisible ? TitleBarIsland.Opacity : 0.0;
            if (startOpacity <= 0.001)
            {
                TitleBarIsland.Opacity = 0.0;
                PlaybackIsland.Opacity = 0.0;
                TitleBarIsland.IsVisible = false;
                PlaybackIsland.IsVisible = false;
                _viewModel.IsControlsBlurActive = false;
                return;
            }

            double durationMs = Math.Max(60.0, ControlsFadeOutDurationMs * startOpacity);
            RunCubicEaseOutAnimation(
                () => _controlsFadeGeneration == generation && _viewModel is { AreControlsVisible: false },
                durationMs,
                eased =>
                {
                    double opacity = startOpacity * (1.0 - eased);
                    TitleBarIsland.Opacity = opacity;
                    PlaybackIsland.Opacity = opacity;
                },
                onCompleted: () =>
                {
                    if (_viewModel is { AreControlsVisible: false })
                    {
                        TitleBarIsland.Opacity = 0.0;
                        PlaybackIsland.Opacity = 0.0;
                        TitleBarIsland.IsVisible = false;
                        PlaybackIsland.IsVisible = false;
                        _viewModel.IsControlsBlurActive = false;
                    }
                });
        }
    }

    private void RunCubicEaseOutAnimation(
        Func<bool> isActive,
        double durationMs,
        Action<double> applyEasedProgress,
        Action? onCompleted = null)
    {
        RunVSyncAnimation(
            isActive,
            durationMs,
            easeIn: false,
            warmUpFrame: false,
            applyEasedProgress,
            onCompleted);
    }

    private void RunVSyncAnimation(
        Func<bool> isActive,
        double durationMs,
        bool easeIn,
        bool warmUpFrame,
        Action<double> applyEasedProgress,
        Action? onCompleted = null)
    {
        if (durationMs <= 0.0 || _shutdownPrepared)
        {
            if (isActive())
            {
                applyEasedProgress(1.0);
                onCompleted?.Invoke();
            }

            return;
        }

        long startTimestamp = 0;
        bool warmupRemaining = warmUpFrame;

        void Step(TimeSpan _)
        {
            if (_shutdownPrepared || !isActive())
            {
                return;
            }

            if (warmupRemaining)
            {
                warmupRemaining = false;
                RequestAnimationFrame(Step);
                return;
            }

            long now = Stopwatch.GetTimestamp();
            if (startTimestamp == 0)
            {
                startTimestamp = now;
                applyEasedProgress(0.0);
                RequestAnimationFrame(Step);
                return;
            }

            double elapsedMs = Stopwatch.GetElapsedTime(startTimestamp, now).TotalMilliseconds;
            double t = Math.Clamp(elapsedMs / durationMs, 0.0, 1.0);
            double eased;
            if (easeIn)
            {
                eased = t * t * t;
            }
            else
            {
                double inv = 1.0 - t;
                eased = 1.0 - (inv * inv * inv);
            }

            applyEasedProgress(eased);

            if (t < 1.0)
            {
                RequestAnimationFrame(Step);
            }
            else
            {
                onCompleted?.Invoke();
            }
        }

        RequestAnimationFrame(Step);
    }

    private void OnTransportIconsInvalidated(object? sender, EventArgs e)
    {
        SyncTransportIcons();
    }

    private void OnRepeatModeVisualChanged(object? sender, RepeatMode repeatMode)
    {
        PlaylistDrawer.UpdateRepeatIcon(repeatMode);
    }

    private void OnRenderHostInitialized(object? sender, EventArgs e)
    {
        _deferredMediaOpener?.MarkReady();
        Dispatcher.UIThread.Post(() =>
        {
            if (!_shutdownPrepared)
            {
                RequestVideoImmediateRedraw();
            }
        }, DispatcherPriority.Render);
    }

    private async Task OpenPathsAndRedrawAsync(IReadOnlyList<string> paths)
    {
        if (_shutdownPrepared || _viewModel is null || paths.Count == 0)
        {
            return;
        }

        await _viewModel.OpenPathsAsync(paths);
        if (!_shutdownPrepared)
        {
            RequestVideoImmediateRedraw();
        }
    }

    private void OnIpcArgumentsReceived(object? sender, IReadOnlyList<string> paths)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();

            if (_viewModel is not null && paths.Count > 0)
            {
                _deferredMediaOpener?.EnqueueOrOpen(paths);
            }
        });
    }

    private void SyncTransportIcons()
    {
        if (_viewModel is null)
        {
            return;
        }

        PlaybackIsland.UpdateTransportIcons(
            _viewModel.IsPlaying,
            _viewModel.IsMuted,
            _viewModel.Volume,
            _viewModel.IsFullscreen);
    }

    private void TogglePin()
    {
        Topmost = !Topmost;
        if (_viewModel is not null)
        {
            _viewModel.IsPinned = Topmost;
        }

        TitleBarIsland.UpdatePinIcon(Topmost);
    }

    private void MinimizeWindow()
    {
        if (!Win32WindowHelper.TrySendSystemCommand(this, Win32WindowHelper.ScMinimize))
        {
            WindowState = WindowState.Minimized;
        }
    }

    private void ToggleMaximizeRestore()
    {
        if (WindowState == WindowState.FullScreen)
        {
            ExitFullscreen();
            return;
        }

        bool isMaximized = WindowState == WindowState.Maximized;
        nint command = isMaximized ? Win32WindowHelper.ScRestore : Win32WindowHelper.ScMaximize;
        if (!Win32WindowHelper.TrySendSystemCommand(this, command))
        {
            WindowState = isMaximized ? WindowState.Normal : WindowState.Maximized;
        }
    }

    private void ToggleFullscreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            ExitFullscreen();
        }
        else
        {
            _preFullscreenState = WindowState == WindowState.Maximized
                ? WindowState.Maximized
                : WindowState.Normal;
            ApplyFullscreenState(WindowState.FullScreen);
        }
    }

    private void ExitFullscreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            ApplyFullscreenState(_preFullscreenState);
        }
    }

    private void ApplyFullscreenState(WindowState targetState)
    {
        int generation = ++_fullscreenTransitionGeneration;
        _isFullscreenTransitionInProgress = true;
        _fullscreenSettleTimer.Stop();

        Win32WindowHelper.SetTransitionsDisabled(this, disabled: true);

        if (targetState == WindowState.FullScreen)
        {
            Win32WindowHelper.ApplyWindowCornerPreference(this, forceRounded: false);
            RootGrid.Margin = default;
        }

        try
        {
            WindowState = targetState;
        }
        catch
        {
            RestoreFullscreenTransitionGuard();
            throw;
        }

        RequestVideoImmediateRedraw();

        if (_fullscreenTransitionGeneration == generation)
        {
            _fullscreenSettleTimer.Start();
        }
    }

    private void OnFullscreenSettleTimerTick(object? sender, EventArgs e)
    {
        _fullscreenSettleTimer.Stop();
        _isFullscreenTransitionInProgress = false;

        ApplyMaximizedOffScreenInset();
        Win32WindowHelper.ApplyImmersiveDarkMode(this);
        Win32WindowHelper.ApplyWindowCornerPreference(this);
        Win32WindowHelper.SetTransitionsDisabled(this, disabled: false);
        RequestVideoImmediateRedraw();
    }

    private void RestoreFullscreenTransitionGuard()
    {
        _fullscreenTransitionGeneration++;
        _fullscreenSettleTimer.Stop();
        if (_isFullscreenTransitionInProgress)
        {
            _isFullscreenTransitionInProgress = false;
            Win32WindowHelper.SetTransitionsDisabled(this, disabled: false);
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty)
        {
            _viewModel?.UpdateViewportHeight(RootGrid.Bounds.Height);
            _ = CloseOverlayMenu();
            return;
        }

        if (e.Property == OffScreenMarginProperty)
        {
            ApplyMaximizedOffScreenInset();
            return;
        }

        if (e.Property != WindowStateProperty)
        {
            return;
        }

        _ = CloseOverlayMenu();

        bool isMaximized = WindowState == WindowState.Maximized;
        bool isFullscreen = WindowState == WindowState.FullScreen;
        ApplyMaximizedOffScreenInset();

        if (_viewModel is not null)
        {
            _viewModel.IsMaximized = isMaximized;
            _viewModel.IsFullscreen = isFullscreen;

            if (WindowState == WindowState.Minimized && _viewModel.CurrentSettings.PauseOnMinimize)
            {
                _ = _viewModel.PauseIfPlayingAsync();
            }
        }

        TitleBarIsland.UpdateMaximizeRestoreIcon(isMaximized);
        RequestVideoImmediateRedraw();

        Win32WindowHelper.ApplyWindowCornerPreference(this);
        if (!isFullscreen && !_isFullscreenTransitionInProgress)
        {
            Win32WindowHelper.EnableNativeWindowAnimations(this);
            Dispatcher.UIThread.Post(() =>
            {
                if (_isFullscreenTransitionInProgress)
                {
                    return;
                }

                Win32WindowHelper.EnableNativeWindowAnimations(this);
                Win32WindowHelper.ApplyWindowCornerPreference(this);
                ApplyMaximizedOffScreenInset();
            }, DispatcherPriority.Background);
        }
    }

    private void ApplyMaximizedOffScreenInset()
    {
        RootGrid.Margin = WindowState == WindowState.Maximized
            ? OffScreenMargin
            : default;
    }

    private void OnVideoSizeAvailable(object? sender, (int Width, int Height) videoSize)
    {
        if (_viewModel is null ||
            _viewModel.CurrentSettings.WindowResizeBehavior != WindowResizeBehavior.FitVideoAspectRatio ||
            WindowState != WindowState.Normal ||
            videoSize.Width <= 0 ||
            videoSize.Height <= 0)
        {
            return;
        }

        Screen? screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null)
        {
            return;
        }

        double scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
        double maxWidth = Math.Max(MinWidth, (screen.WorkingArea.Width / scaling) * 0.9);
        double maxHeight = Math.Max(MinHeight, (screen.WorkingArea.Height / scaling) * 0.9);

        double aspect = (double)videoSize.Width / videoSize.Height;
        double targetWidth = Math.Clamp(Width, MinWidth, maxWidth);
        double targetHeight = targetWidth / aspect;

        if (targetHeight > maxHeight)
        {
            targetHeight = maxHeight;
            targetWidth = targetHeight * aspect;
        }
        else if (targetHeight < MinHeight)
        {
            targetHeight = MinHeight;
            targetWidth = Math.Min(maxWidth, targetHeight * aspect);
        }

        Width = Math.Round(targetWidth);
        Height = Math.Round(targetHeight);
    }

    private async Task OpenVideoPickerAsync()
    {
        if (_viewModel is null || _viewModel.IsMpvMissing)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Video",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Video Files")
                {
                    Patterns = MediaFileFormats.VideoFilePatterns
                },
                FilePickerFileTypes.All
            ]
        });

        if (files.Count > 0)
        {
            string? localPath = files[0].TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(localPath))
            {
                await _viewModel.OpenSingleVideoAsync(localPath);
            }
        }
    }

    private async Task AddVideosToPlaylistPickerAsync()
    {
        if (_viewModel is null || _viewModel.IsMpvMissing)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add Videos to Playlist",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Video Files")
                {
                    Patterns = MediaFileFormats.VideoFilePatterns
                },
                FilePickerFileTypes.All
            ]
        });

        if (files.Count == 0)
        {
            return;
        }

        List<string> localPaths = new(files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            string? path = files[i].TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(path))
            {
                localPaths.Add(path);
            }
        }

        if (localPaths.Count > 0)
        {
            await _viewModel.AddFilesToPlaylistAsync(localPaths);
        }
    }

    private async Task OpenSubtitlePickerAsync()
    {
        if (_viewModel is null || !_viewModel.HasActiveMedia)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load External Subtitle",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Subtitle Files")
                {
                    Patterns = MediaFileFormats.SubtitleFilePatterns
                },
                FilePickerFileTypes.All
            ]
        });

        if (files.Count > 0)
        {
            string? localPath = files[0].TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(localPath))
            {
                await _viewModel.AddExternalSubtitleAsync(localPath);
            }
        }
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (_viewModel is not null && e.DataTransfer.Formats.Contains(DataFormat.File))
        {
            _viewModel.IsDragOver = true;
        }
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.IsDragOver = false;
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Formats.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.IsDragOver = false;
        }

        if (_viewModel is null || !e.DataTransfer.Formats.Contains(DataFormat.File))
        {
            return;
        }

        IStorageItem[]? items = e.DataTransfer.TryGetFiles();
        if (items is null || items.Length == 0)
        {
            return;
        }

        List<string> droppedPaths = new(items.Length);
        foreach (IStorageItem item in items)
        {
            string? localPath = item.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(localPath))
            {
                continue;
            }

            if (Directory.Exists(localPath))
            {
                string[] folderFiles = Directory.GetFiles(localPath);
                Array.Sort(folderFiles, NaturalStringComparer.Instance);
                foreach (string file in folderFiles)
                {
                    if (MediaFileFormats.IsVideoFile(file) || MediaFileFormats.IsSubtitleFile(file))
                    {
                        droppedPaths.Add(file);
                    }
                }
            }
            else
            {
                droppedPaths.Add(localPath);
            }
        }

        if (droppedPaths.Count > 0)
        {
            _ = _viewModel.OpenPathsAsync(droppedPaths);
        }
    }

    private void OnOverlayMenuRequested(object? sender, OverlayMenuRequest request)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (_viewModel.IsOverlayMenuOpen && !_isOverlayMenuClosing && _activeOverlayMenuKind == request.Kind)
        {
            _ = CloseOverlayMenu();
            return;
        }

        _viewModel.AutoHide.NotifyUserActivity();
        _isOverlayMenuClosing = false;
        int generation = ++_overlayMenuAnimGeneration;
        _tuneSubmenuAnimGeneration++;
        bool wasVisible = OverlayMenuLayer.IsVisible;

        _activeOverlayMenuKind = request.Kind;
        _activeTunePage = TuneMenuPage.Main;
        _activeSubtitleTab = SubtitleMenuTab.Tracks;
        OverlayMenuItemsPanel.Opacity = 1.0;
        _overlaySubmenuTranslate.X = 0.0;
        OverlayMenuItemsPanel.Children.Clear();

        switch (request.Kind)
        {
            case PlaybackOverlayMenuKind.Tune:
                OverlayMenuSurface.MinWidth = 280;
                OverlayMenuSurface.MaxWidth = 332;
                BuildTuneMainMenu();
                break;

            case PlaybackOverlayMenuKind.Subtitle:
                OverlayMenuSurface.MinWidth = 308;
                OverlayMenuSurface.MaxWidth = 356;
                BuildSubtitleOverlayMenu();
                break;
        }

        PlaybackIsland.SetActiveOverlayMenu(request.Kind);
        _tooltipController.Hide();
        _viewModel.IsOverlayMenuOpen = true;
        OverlayMenuLayer.IsHitTestVisible = true;

        double startOpacity = wasVisible ? OverlayMenuSurface.Opacity : 0.0;
        double startOffsetY = wasVisible ? _overlayMenuTranslate.Y : OverlayMenuOpenOffsetY;
        double startScale = wasVisible ? _overlayMenuScale.ScaleX : OverlayMenuClosedScale;

        if (!wasVisible)
        {
            OverlayMenuSurface.Opacity = 0.0;
            _overlayMenuTranslate.Y = OverlayMenuOpenOffsetY;
            _overlayMenuScale.ScaleX = OverlayMenuClosedScale;
            _overlayMenuScale.ScaleY = OverlayMenuClosedScale;
            OverlayMenuLayer.IsVisible = true;
        }

        PositionOverlayMenuAboveAnchor();

        double durationMs = wasVisible
            ? Math.Max(70.0, OverlayMenuOpenDurationMs * (1.0 - startOpacity))
            : OverlayMenuOpenDurationMs;

        RunCubicEaseOutAnimation(
            () => _overlayMenuAnimGeneration == generation && _viewModel is { IsOverlayMenuOpen: true } && !_isOverlayMenuClosing,
            durationMs,
            eased =>
            {
                OverlayMenuSurface.Opacity = startOpacity + ((1.0 - startOpacity) * eased);
                _overlayMenuTranslate.Y = startOffsetY * (1.0 - eased);
                double scale = startScale + ((1.0 - startScale) * eased);
                _overlayMenuScale.ScaleX = scale;
                _overlayMenuScale.ScaleY = scale;
            });
    }

    private void PositionOverlayMenuAboveAnchor()
    {
        double rootHeight = RootGrid.Bounds.Height;
        const double rightMargin = 8.0;

        // Anchor strictly above the detached seekbar + 8px clearance so menus never overlap AvioPlaybackIsland.
        double? seekBarTop = PlaybackIsland.GetSeekBarTopIn(RootGrid);
        double bottomMargin = seekBarTop.HasValue
            ? Math.Max(88.0, rootHeight - seekBarTop.Value + 8.0)
            : 88.0;

        // Keep vertical scroll limit bounded by available space between the title bar and seekbar
        // while leaving plenty of room (~360px) for full Subtitle Appearance and Tune panels.
        double maxScrollHeight = rootHeight > 0.0
            ? Math.Clamp(rootHeight - bottomMargin - 64.0, 140.0, 360.0)
            : 320.0;
        OverlayMenuScrollViewer.MaxHeight = maxScrollHeight;
        OverlayMenuScrollViewer.Offset = Vector.Zero;
        OverlayMenuSurface.Margin = new Thickness(8, 8, rightMargin, bottomMargin);

        // Invalidate layout upward through the parent Panel instead of calling Measure() directly
        // on the live child (which would prematurely mark OverlayMenuSurface valid without triggering
        // OverlayMenuLayer to re-arrange the taller/shorter bottom-anchored surface).
        OverlayMenuItemsPanel.InvalidateMeasure();
        OverlayMenuScrollViewer.InvalidateMeasure();
        OverlayMenuSurface.InvalidateMeasure();
        OverlayMenuLayer.InvalidateMeasure();
        OverlayMenuLayer.InvalidateArrange();
    }

    private void OnOverlayMenuBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (CloseOverlayMenu())
        {
            e.Handled = true;
        }
    }

    private bool CloseOverlayMenu(bool immediate = false)
    {
        if (_viewModel is null || (!_viewModel.IsOverlayMenuOpen && !OverlayMenuLayer.IsVisible))
        {
            return false;
        }

        if (_isOverlayMenuClosing && !immediate)
        {
            return false;
        }

        int generation = ++_overlayMenuAnimGeneration;
        _tuneSubmenuAnimGeneration++;
        _isOverlayMenuClosing = true;
        _activeOverlayMenuKind = null;
        _activeTunePage = TuneMenuPage.Main;
        _isSubtitleSecondaryComboOpen = false;
        PlaybackIsland.SetActiveOverlayMenu(null);
        OverlayMenuLayer.IsHitTestVisible = false;

        if (immediate || !OverlayMenuLayer.IsVisible || OverlayMenuSurface.Opacity <= 0.001)
        {
            FinalizeOverlayMenuClosed();
            return true;
        }

        double startOpacity = OverlayMenuSurface.Opacity;
        double startOffsetY = _overlayMenuTranslate.Y;
        double startScale = _overlayMenuScale.ScaleX;
        double durationMs = Math.Max(60.0, OverlayMenuCloseDurationMs * startOpacity);

        RunCubicEaseOutAnimation(
            () => _overlayMenuAnimGeneration == generation && _isOverlayMenuClosing,
            durationMs,
            eased =>
            {
                OverlayMenuSurface.Opacity = startOpacity * (1.0 - eased);
                _overlayMenuTranslate.Y = startOffsetY + ((OverlayMenuCloseOffsetY - startOffsetY) * eased);
                double scale = startScale + ((OverlayMenuClosedScale - startScale) * eased);
                _overlayMenuScale.ScaleX = scale;
                _overlayMenuScale.ScaleY = scale;
            },
            onCompleted: FinalizeOverlayMenuClosed);

        return true;
    }

    private void FinalizeOverlayMenuClosed()
    {
        if (!_isOverlayMenuClosing)
        {
            return;
        }

        _isOverlayMenuClosing = false;
        OverlayMenuSurface.Opacity = 0.0;
        _overlayMenuTranslate.Y = OverlayMenuOpenOffsetY;
        _overlayMenuScale.ScaleX = OverlayMenuClosedScale;
        _overlayMenuScale.ScaleY = OverlayMenuClosedScale;
        OverlayMenuLayer.IsVisible = false;
        if (_viewModel is not null)
        {
            _viewModel.IsOverlayMenuOpen = false;
        }

        OverlayMenuItemsPanel.Children.Clear();
    }

    private void NavigateTuneMenu(TuneMenuPage targetPage, bool isForward)
    {
        if (_viewModel is null || !_viewModel.IsOverlayMenuOpen || _isOverlayMenuClosing || _activeOverlayMenuKind != PlaybackOverlayMenuKind.Tune)
        {
            return;
        }

        _activeTunePage = targetPage;
        int generation = ++_tuneSubmenuAnimGeneration;
        OverlayMenuItemsPanel.Children.Clear();

        switch (targetPage)
        {
            case TuneMenuPage.Main:
                BuildTuneMainMenu();
                break;

            case TuneMenuPage.Speed:
                BuildTuneSpeedSubmenu();
                break;

            case TuneMenuPage.Video:
                BuildTuneVideoSubmenu();
                break;

            case TuneMenuPage.Audio:
                BuildTuneAudioSubmenu();
                break;
        }

        PositionOverlayMenuAboveAnchor();

        double startOffsetX = isForward ? TuneSubmenuSlideOffsetX : -TuneSubmenuSlideOffsetX;
        OverlayMenuItemsPanel.Opacity = 0.0;
        _overlaySubmenuTranslate.X = startOffsetX;

        RunCubicEaseOutAnimation(
            () => _tuneSubmenuAnimGeneration == generation && _viewModel is { IsOverlayMenuOpen: true } && !_isOverlayMenuClosing,
            TuneSubmenuDurationMs,
            eased =>
            {
                OverlayMenuItemsPanel.Opacity = eased;
                _overlaySubmenuTranslate.X = startOffsetX * (1.0 - eased);
            });
    }

    private void BuildTuneMainMenu()
    {
        if (_viewModel is null)
        {
            return;
        }

        // 1. Stable Volume (live toggle switch)
        OverlayMenuItemsPanel.Children.Add(CreateToggleMenuRow(
            AvioIconKind.Waveform,
            "Stable Volume",
            _viewModel.EnableStableVolume,
            next =>
            {
                if (_viewModel.EnableStableVolume != next)
                {
                    _ = _viewModel.SetStableVolumeAsync(next);
                }
            }));

        // 2. Volume Boost (live toggle switch, synced with Settings & MpvMediaEngine)
        OverlayMenuItemsPanel.Children.Add(CreateToggleMenuRow(
            AvioIconKind.Megaphone,
            "Volume Boost",
            _viewModel.VolumeBoostEnabled,
            next =>
            {
                if (_viewModel.VolumeBoostEnabled != next)
                {
                    _ = _viewModel.SetVolumeBoostAsync(next);
                }
            }));

        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        // 3. Playback Speed drill-down row
        string speedSummary = FormatSpeedDisplay(_viewModel.Speed);
        OverlayMenuItemsPanel.Children.Add(CreateDrillDownMenuItem(
            AvioIconKind.Gauge,
            "Playback Speed",
            speedSummary,
            useTabularSummary: true,
            () => NavigateTuneMenu(TuneMenuPage.Speed, isForward: true)));

        // 4. Video Frame Transforms drill-down row
        string videoSummary = _viewModel.VideoTransform.FormatSummary();
        OverlayMenuItemsPanel.Children.Add(CreateDrillDownMenuItem(
            AvioIconKind.MonitorPlay,
            "Video",
            videoSummary,
            useTabularSummary: false,
            () => NavigateTuneMenu(TuneMenuPage.Video, isForward: true)));

        // 5. Audio Track drill-down row
        string audioSummary = FormatActiveAudioSummary(_viewModel.AudioTracks);
        OverlayMenuItemsPanel.Children.Add(CreateDrillDownMenuItem(
            AvioIconKind.Headphones,
            "Audio Track",
            audioSummary,
            useTabularSummary: false,
            () => NavigateTuneMenu(TuneMenuPage.Audio, isForward: true)));
    }

    private Button CreateToggleMenuRow(
        AvioIconKind iconKind,
        string titleText,
        bool initialChecked,
        Action<bool> onToggled)
    {
        ToggleButton toggleSwitch = new()
        {
            IsChecked = initialChecked,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Center
        };
        toggleSwitch.Classes.Add("switch");

        // Prevent ToggleButton's bubbling Button.ClickEvent from reaching rowButton and undoing the toggle.
        toggleSwitch.Click += (_, e) => e.Handled = true;
        toggleSwitch.IsCheckedChanged += (_, _) => onToggled(toggleSwitch.IsChecked == true);

        Grid rowGrid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 10
        };

        AvioIcon icon = new()
        {
            Kind = iconKind,
            Width = 17,
            Height = 17,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        };
        Grid.SetColumn(icon, 0);
        rowGrid.Children.Add(icon);

        TextBlock title = new()
        {
            Text = titleText,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(title, 1);
        rowGrid.Children.Add(title);

        Grid.SetColumn(toggleSwitch, 2);
        rowGrid.Children.Add(toggleSwitch);

        Button rowButton = new()
        {
            Content = rowGrid,
            Focusable = false
        };
        rowButton.Classes.Add("menu-item");
        rowButton.Click += (_, e) =>
        {
            if (e.Source is Visual sourceVisual &&
                sourceVisual.FindAncestorOfType<ToggleButton>(includeSelf: true) is not null)
            {
                return;
            }

            toggleSwitch.IsChecked = !(toggleSwitch.IsChecked == true);
        };

        return rowButton;
    }

    private Button CreateDrillDownMenuItem(
        AvioIconKind leadingIcon,
        string titleText,
        string summaryText,
        bool useTabularSummary,
        Action onClick)
    {
        Grid grid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = 8
        };

        AvioIcon icon = new()
        {
            Kind = leadingIcon,
            Width = 17,
            Height = 17,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        TextBlock title = new()
        {
            Text = titleText,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);

        TextBlock summary = new()
        {
            Text = summaryText,
            MaxWidth = 108,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        };
        if (useTabularSummary)
        {
            summary.Classes.Add("tnum");
        }

        Grid.SetColumn(summary, 2);
        grid.Children.Add(summary);

        AvioIcon chevron = new()
        {
            Kind = AvioIconKind.CaretRight,
            Width = 15,
            Height = 15,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextMutedBrush")
        };
        Grid.SetColumn(chevron, 3);
        grid.Children.Add(chevron);

        Button button = new()
        {
            Content = grid,
            Focusable = false
        };
        button.Classes.Add("menu-item");
        button.Click += (_, _) => onClick();
        return button;
    }

    private Button CreateSubmenuBackHeader(string titleText)
    {
        Grid grid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 6
        };

        AvioIcon backIcon = new()
        {
            Kind = AvioIconKind.CaretLeft,
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        };
        Grid.SetColumn(backIcon, 0);
        grid.Children.Add(backIcon);

        TextBlock title = new()
        {
            Text = titleText,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);

        Button button = new()
        {
            Content = grid,
            Focusable = false
        };
        button.Classes.Add("menu-item");
        button.Click += (_, _) => NavigateTuneMenu(TuneMenuPage.Main, isForward: false);
        return button;
    }

    private void BuildTuneSpeedSubmenu()
    {
        if (_viewModel is null)
        {
            return;
        }

        OverlayMenuItemsPanel.Children.Add(CreateSubmenuBackHeader("Playback Speed"));
        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        double currentSpeed = _viewModel.Speed;
        foreach (double preset in SpeedPresets)
        {
            bool isSelected = Math.Abs(currentSpeed - preset) < 0.01;
            string label = FormatSpeedDisplay(preset);
            OverlayMenuItemsPanel.Children.Add(CreateOverlayMenuItem(label, isSelected, useTabularNumbers: true, () =>
            {
                _viewModel.Speed = preset;
                _ = _viewModel.SetSpeedAsync(preset);
                ShowPlaybackStatusPill($"Speed {label}", AvioIconKind.Gauge);
                NavigateTuneMenu(TuneMenuPage.Main, isForward: false);
            }));
        }
    }

    private void BuildTuneVideoSubmenu()
    {
        if (_viewModel is null)
        {
            return;
        }

        OverlayMenuItemsPanel.Children.Add(CreateSubmenuBackHeader("Video"));
        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        TextBlock rotationReadout = new()
        {
            Text = _viewModel.VideoTransform.FormatRotationLabel(),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        };
        rotationReadout.Classes.Add("tnum");

        Button resetButton = CreateCompactResetButton("Reset");

        void SyncTransformControls(
            AvioSegmentedPill aspectPill,
            Button[] aspectButtons,
            AvioSegmentedPill zoomPill,
            Button fitButton,
            Button fillButton)
        {
            VideoTransformState state = _viewModel.VideoTransform.Normalize();
            rotationReadout.Text = state.FormatRotationLabel();
            resetButton.IsEnabled = !state.IsDefault;

            aspectButtons[0].Classes.Set("active", state.AspectRatio == VideoAspectRatioPreset.Auto);
            aspectButtons[1].Classes.Set("active", state.AspectRatio == VideoAspectRatioPreset.Ratio16x9);
            aspectButtons[2].Classes.Set("active", state.AspectRatio == VideoAspectRatioPreset.Ratio4x3);
            aspectButtons[3].Classes.Set("active", state.AspectRatio == VideoAspectRatioPreset.Ratio21x9);

            fitButton.Classes.Set("active", state.ZoomMode == VideoZoomMode.Fit);
            fillButton.Classes.Set("active", state.ZoomMode == VideoZoomMode.Fill);
            _ = aspectPill;
            _ = zoomPill;
        }

        // Aspect Ratio segmented pill
        VideoAspectRatioPreset[] aspectPresets =
        [
            VideoAspectRatioPreset.Auto,
            VideoAspectRatioPreset.Ratio16x9,
            VideoAspectRatioPreset.Ratio4x3,
            VideoAspectRatioPreset.Ratio21x9
        ];
        AvioSegmentedPill aspectPill = new()
        {
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        Button[] aspectButtons = new Button[aspectPresets.Length];

        // Zoom / Fill segmented pill
        AvioSegmentedPill zoomPill = new()
        {
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Button fitButton = new()
        {
            Content = "Fit",
            Focusable = false,
            Padding = new Thickness(12, 4)
        };
        fitButton.Classes.Add("segment");
        Button fillButton = new()
        {
            Content = "Fill",
            Focusable = false,
            Padding = new Thickness(12, 4)
        };
        fillButton.Classes.Add("segment");
        zoomPill.Segments.Add(fitButton);
        zoomPill.Segments.Add(fillButton);

        for (int i = 0; i < aspectPresets.Length; i++)
        {
            VideoAspectRatioPreset preset = aspectPresets[i];
            Button btn = new()
            {
                Content = VideoTransformState.FormatAspectRatioLabel(preset),
                Focusable = false,
                Padding = new Thickness(8, 4)
            };
            btn.Classes.Add("segment");
            btn.Click += (_, _) =>
            {
                _ = _viewModel.SetVideoAspectRatioAsync(preset);
                SyncTransformControls(aspectPill, aspectButtons, zoomPill, fitButton, fillButton);
            };
            aspectButtons[i] = btn;
            aspectPill.Segments.Add(btn);
        }

        fitButton.Click += (_, _) =>
        {
            _ = _viewModel.SetVideoZoomModeAsync(VideoZoomMode.Fit);
            SyncTransformControls(aspectPill, aspectButtons, zoomPill, fitButton, fillButton);
        };
        fillButton.Click += (_, _) =>
        {
            _ = _viewModel.SetVideoZoomModeAsync(VideoZoomMode.Fill);
            SyncTransformControls(aspectPill, aspectButtons, zoomPill, fitButton, fillButton);
        };

        // 1. Rotate 90° row
        Grid rotateGrid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 10
        };
        AvioIcon rotateIcon = new()
        {
            Kind = AvioIconKind.ArrowCounterClockwise,
            Width = 17,
            Height = 17,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        };
        Grid.SetColumn(rotateIcon, 0);
        rotateGrid.Children.Add(rotateIcon);
        TextBlock rotateTitle = new()
        {
            Text = "Rotate 90°",
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(rotateTitle, 1);
        rotateGrid.Children.Add(rotateTitle);
        Grid.SetColumn(rotationReadout, 2);
        rotateGrid.Children.Add(rotationReadout);

        Button rotateRow = new()
        {
            Content = rotateGrid,
            Focusable = false
        };
        rotateRow.Classes.Add("menu-item");
        rotateRow.Click += (_, _) =>
        {
            _ = _viewModel.CycleVideoRotationAsync();
            SyncTransformControls(aspectPill, aspectButtons, zoomPill, fitButton, fillButton);
        };
        OverlayMenuItemsPanel.Children.Add(rotateRow);

        // 2. Horizontal Flip (Mirror) toggle row
        ToggleButton? flipToggleRef = null;
        Button flipRow = CreateToggleMenuRow(
            AvioIconKind.CornersOut,
            "Horizontal Flip",
            _viewModel.VideoTransform.IsHorizontallyFlipped,
            next =>
            {
                if (_viewModel.VideoTransform.IsHorizontallyFlipped != next)
                {
                    _ = _viewModel.SetHorizontalFlipAsync(next);
                    SyncTransformControls(aspectPill, aspectButtons, zoomPill, fitButton, fillButton);
                }
            });
        if (flipRow.Content is Grid flipGrid)
        {
            foreach (Control child in flipGrid.Children)
            {
                if (child is ToggleButton tb)
                {
                    flipToggleRef = tb;
                    break;
                }
            }
        }

        OverlayMenuItemsPanel.Children.Add(flipRow);

        // 3. Aspect Ratio selector
        StackPanel aspectBlock = new()
        {
            Spacing = 6,
            Margin = new Thickness(10, 6, 10, 6)
        };
        aspectBlock.Children.Add(new TextBlock
        {
            Text = "Aspect Ratio",
            FontSize = 12,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        });
        aspectBlock.Children.Add(aspectPill);
        OverlayMenuItemsPanel.Children.Add(aspectBlock);

        // 4. Zoom / Fill selector
        Grid zoomGrid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12
        };
        TextBlock zoomTitle = new()
        {
            Text = "Zoom",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextPrimaryBrush")
        };
        Grid.SetColumn(zoomTitle, 0);
        zoomGrid.Children.Add(zoomTitle);
        Grid.SetColumn(zoomPill, 1);
        zoomGrid.Children.Add(zoomPill);
        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Padding = new Thickness(10, 6),
            Child = zoomGrid
        });

        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        resetButton.Click += (_, _) =>
        {
            _ = _viewModel.ResetVideoTransformAsync();
            if (flipToggleRef is not null)
            {
                flipToggleRef.IsChecked = false;
            }

            SyncTransformControls(aspectPill, aspectButtons, zoomPill, fitButton, fillButton);
        };
        OverlayMenuItemsPanel.Children.Add(resetButton);

        SyncTransformControls(aspectPill, aspectButtons, zoomPill, fitButton, fillButton);
    }

    private void BuildTuneAudioSubmenu()
    {
        if (_viewModel is null)
        {
            return;
        }

        OverlayMenuItemsPanel.Children.Add(CreateSubmenuBackHeader("Audio Track"));
        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        IReadOnlyList<MediaTrack> tracks = _viewModel.AudioTracks;
        if (tracks.Count == 0)
        {
            OverlayMenuItemsPanel.Children.Add(CreateOverlayEmptyLabel("No audio tracks"));
        }
        else
        {
            bool anySelected = false;
            foreach (MediaTrack track in tracks)
            {
                if (track.IsSelected)
                {
                    anySelected = true;
                    break;
                }
            }

            OverlayMenuItemsPanel.Children.Add(CreateOverlayMenuItem("Off", !anySelected, useTabularNumbers: false, () =>
            {
                _ = _viewModel.SelectAudioTrackAsync(null);
                _ = CloseOverlayMenu();
            }));

            foreach (MediaTrack track in tracks)
            {
                int trackId = track.Id;
                OverlayMenuItemsPanel.Children.Add(CreateOverlayMenuItem(
                    FormatOverlayTrackLabel(track, "Audio"),
                    track.IsSelected,
                    useTabularNumbers: false,
                    () =>
                    {
                        _ = _viewModel.SelectAudioTrackAsync(trackId);
                        _ = CloseOverlayMenu();
                    }));
            }
        }

        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 6, 4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        OverlayMenuItemsPanel.Children.Add(CreateAudioDelayStepperRow());
    }

    private static string FormatSpeedDisplay(double speed)
    {
        return Math.Abs(speed - Math.Round(speed)) < 0.001
            ? string.Create(CultureInfo.InvariantCulture, $"{speed:0.0}x")
            : string.Create(CultureInfo.InvariantCulture, $"{speed:0.##}x");
    }

    private static string FormatActiveAudioSummary(IReadOnlyList<MediaTrack> tracks)
    {
        if (tracks.Count == 0)
        {
            return "None";
        }

        foreach (MediaTrack track in tracks)
        {
            if (track.IsSelected)
            {
                if (!string.IsNullOrWhiteSpace(track.Title))
                {
                    return track.Title;
                }

                if (!string.IsNullOrWhiteSpace(track.Language))
                {
                    return track.Language.ToUpperInvariant();
                }

                return $"Track {track.Id}";
            }
        }

        return "Off";
    }

    private void BuildSubtitleOverlayMenu()
    {
        if (_viewModel is null)
        {
            return;
        }

        OverlayMenuItemsPanel.Children.Clear();

        StackPanel tabBodyPanel = new()
        {
            Spacing = 2
        };

        AvioSegmentedPill pill = new()
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(2, 2, 2, 0)
        };

        Button tracksTab = new()
        {
            Content = "Tracks",
            Focusable = false,
            Padding = new Thickness(12, 5)
        };
        tracksTab.Classes.Add("segment");

        Button syncTab = new()
        {
            Content = "Sync",
            Focusable = false,
            Padding = new Thickness(12, 5)
        };
        syncTab.Classes.Add("segment");

        Button appearanceTab = new()
        {
            Content = "Appearance",
            Focusable = false,
            Padding = new Thickness(12, 5)
        };
        appearanceTab.Classes.Add("segment");

        void RenderActiveTab(bool reposition)
        {
            tracksTab.Classes.Set("active", _activeSubtitleTab == SubtitleMenuTab.Tracks);
            syncTab.Classes.Set("active", _activeSubtitleTab == SubtitleMenuTab.Sync);
            appearanceTab.Classes.Set("active", _activeSubtitleTab == SubtitleMenuTab.Appearance);

            tabBodyPanel.Children.Clear();
            switch (_activeSubtitleTab)
            {
                case SubtitleMenuTab.Tracks:
                    BuildSubtitleTracksTab(tabBodyPanel);
                    break;
                case SubtitleMenuTab.Sync:
                    BuildSubtitleSyncTab(tabBodyPanel);
                    break;
                default:
                    BuildSubtitleAppearanceTab(tabBodyPanel);
                    break;
            }

            if (reposition)
            {
                PositionOverlayMenuAboveAnchor();
            }
        }

        tracksTab.Click += (_, _) =>
        {
            if (_activeSubtitleTab != SubtitleMenuTab.Tracks)
            {
                _activeSubtitleTab = SubtitleMenuTab.Tracks;
                RenderActiveTab(reposition: true);
            }
        };

        syncTab.Click += (_, _) =>
        {
            if (_activeSubtitleTab != SubtitleMenuTab.Sync)
            {
                _activeSubtitleTab = SubtitleMenuTab.Sync;
                RenderActiveTab(reposition: true);
            }
        };

        appearanceTab.Click += (_, _) =>
        {
            if (_activeSubtitleTab != SubtitleMenuTab.Appearance)
            {
                _activeSubtitleTab = SubtitleMenuTab.Appearance;
                RenderActiveTab(reposition: true);
            }
        };

        pill.Segments.Add(tracksTab);
        pill.Segments.Add(syncTab);
        pill.Segments.Add(appearanceTab);

        OverlayMenuItemsPanel.Children.Add(pill);
        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 6, 4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });
        OverlayMenuItemsPanel.Children.Add(tabBodyPanel);

        RenderActiveTab(reposition: false);
    }

    private void BuildSubtitleTracksTab(StackPanel targetPanel)
    {
        if (_viewModel is null)
        {
            return;
        }

        targetPanel.Children.Add(CreateToggleMenuRow(
            AvioIconKind.Subtitles,
            "Show Subtitles",
            _viewModel.IsSubtitleVisible,
            next =>
            {
                if (_viewModel.IsSubtitleVisible != next)
                {
                    _ = _viewModel.SetSubtitleVisibilityAsync(next);
                }
            }));

        targetPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        IReadOnlyList<MediaTrack> tracks = _viewModel.SubtitleTracks;
        int? primaryId = _viewModel.PrimarySubtitleTrackId;
        bool anyPrimarySelected = primaryId.HasValue;

        targetPanel.Children.Add(CreateOverlayMenuItem("Off", !anyPrimarySelected, useTabularNumbers: false, () =>
        {
            _ = _viewModel.SelectSubtitleTrackAsync(null);
            _ = CloseOverlayMenu();
        }));

        foreach (MediaTrack track in tracks)
        {
            int trackId = track.Id;
            bool isPrimary = primaryId == trackId;
            targetPanel.Children.Add(CreateOverlayMenuItem(
                FormatOverlayTrackLabel(track, "Subtitle"),
                isPrimary,
                useTabularNumbers: false,
                () =>
                {
                    _ = _viewModel.SelectSubtitleTrackAsync(trackId);
                    _ = CloseOverlayMenu();
                }));
        }

        // Dual Subtitles (secondary-sid) selector using fixed monochrome ComboBox with AvioScrollIsolation.
        targetPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 6, 4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        StackPanel secondaryBlock = new()
        {
            Spacing = 6,
            Margin = new Thickness(8, 2, 8, 4)
        };
        secondaryBlock.Children.Add(new TextBlock
        {
            Text = "Secondary Subtitle",
            FontSize = 12,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        });

        List<int?> secondaryTrackIds = [null];
        List<string> secondaryLabels = ["Off"];
        int selectedSecondaryIndex = 0;
        int? activeSecondaryId = _viewModel.SecondarySubtitleTrackId;

        foreach (MediaTrack track in tracks)
        {
            if (primaryId == track.Id)
            {
                continue;
            }

            if (activeSecondaryId == track.Id)
            {
                selectedSecondaryIndex = secondaryTrackIds.Count;
            }

            secondaryTrackIds.Add(track.Id);
            secondaryLabels.Add(FormatOverlayTrackLabel(track, "Subtitle"));
        }

        ComboBox secondaryCombo = new()
        {
            ItemsSource = secondaryLabels,
            SelectedIndex = selectedSecondaryIndex,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = tracks.Count > 0
        };
        secondaryCombo.DropDownOpened += (_, _) => _isSubtitleSecondaryComboOpen = true;
        secondaryCombo.DropDownClosed += (_, _) => _isSubtitleSecondaryComboOpen = false;
        secondaryCombo.SelectionChanged += (_, _) =>
        {
            if (_isRebuildingSubtitleMenu)
            {
                return;
            }

            int idx = secondaryCombo.SelectedIndex;
            if (idx >= 0 && idx < secondaryTrackIds.Count)
            {
                int? chosenId = secondaryTrackIds[idx];
                if (_viewModel.SecondarySubtitleTrackId != chosenId)
                {
                    _ = _viewModel.SelectSecondarySubtitleTrackAsync(chosenId);
                }
            }
        };
        secondaryBlock.Children.Add(secondaryCombo);
        targetPanel.Children.Add(secondaryBlock);

        targetPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        targetPanel.Children.Add(CreateOverlayMenuItem("Load External Subtitle...", isSelected: false, useTabularNumbers: false, () =>
        {
            _ = CloseOverlayMenu();
            _ = OpenSubtitlePickerAsync();
        }));
    }

    private void BuildSubtitleSyncTab(StackPanel targetPanel)
    {
        if (_viewModel is null)
        {
            return;
        }

        Button resetAllButton = CreateCompactResetButton("Reset Sync Delays");
        resetAllButton.IsEnabled = _viewModel.HasSyncDelay;

        targetPanel.Children.Add(CreateDelayStepperRow(
            titleText: "Subtitle Delay",
            readoutText: _viewModel.SubtitleDelayLabel,
            decreaseTooltip: "Subtitle Delay -0.1s (Z)",
            increaseTooltip: "Subtitle Delay +0.1s (X)",
            resetTooltip: "Reset Subtitle Delay",
            isResetEnabled: _viewModel.SyncDelay.HasSubtitleDelay,
            onStep: (delta, readout, resetBtn) =>
            {
                _ = _viewModel.StepSubtitleDelayAsync(delta);
                readout.Text = _viewModel.SubtitleDelayLabel;
                resetBtn.IsEnabled = _viewModel.SyncDelay.HasSubtitleDelay;
                resetAllButton.IsEnabled = _viewModel.HasSyncDelay;
            },
            onReset: (readout, resetBtn) =>
            {
                _ = _viewModel.ResetSubtitleDelayAsync();
                readout.Text = _viewModel.SubtitleDelayLabel;
                resetBtn.IsEnabled = _viewModel.SyncDelay.HasSubtitleDelay;
                resetAllButton.IsEnabled = _viewModel.HasSyncDelay;
            }));

        targetPanel.Children.Add(CreateAudioDelayStepperRow(() =>
        {
            resetAllButton.IsEnabled = _viewModel.HasSyncDelay;
        }));

        targetPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        resetAllButton.Click += (_, _) =>
        {
            _ = _viewModel.ResetAllSyncDelaysAsync();
            if (_activeOverlayMenuKind == PlaybackOverlayMenuKind.Subtitle && !_isOverlayMenuClosing)
            {
                _isRebuildingSubtitleMenu = true;
                try
                {
                    BuildSubtitleOverlayMenu();
                    PositionOverlayMenuAboveAnchor();
                }
                finally
                {
                    _isRebuildingSubtitleMenu = false;
                }
            }
        };
        targetPanel.Children.Add(resetAllButton);
    }

    private Border CreateAudioDelayStepperRow(Action? afterChange = null)
    {
        return CreateDelayStepperRow(
            titleText: "Audio Delay",
            readoutText: _viewModel!.AudioDelayLabel,
            decreaseTooltip: "Audio Delay -50ms (Shift+Z)",
            increaseTooltip: "Audio Delay +50ms (Shift+X)",
            resetTooltip: "Reset Audio Delay",
            isResetEnabled: _viewModel.SyncDelay.HasAudioDelay,
            onStep: (delta, readout, resetBtn) =>
            {
                _ = _viewModel.StepAudioDelayAsync(delta);
                readout.Text = _viewModel.AudioDelayLabel;
                resetBtn.IsEnabled = _viewModel.SyncDelay.HasAudioDelay;
                afterChange?.Invoke();
            },
            onReset: (readout, resetBtn) =>
            {
                _ = _viewModel.ResetAudioDelayAsync();
                readout.Text = _viewModel.AudioDelayLabel;
                resetBtn.IsEnabled = _viewModel.SyncDelay.HasAudioDelay;
                afterChange?.Invoke();
            });
    }

    private Border CreateDelayStepperRow(
        string titleText,
        string readoutText,
        string decreaseTooltip,
        string increaseTooltip,
        string resetTooltip,
        bool isResetEnabled,
        Action<int, TextBlock, Button> onStep,
        Action<TextBlock, Button> onReset)
    {
        Grid grid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 10
        };

        TextBlock title = new()
        {
            Text = titleText,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextPrimaryBrush")
        };
        Grid.SetColumn(title, 0);
        grid.Children.Add(title);

        StackPanel controls = new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };

        TextBlock readout = new()
        {
            Text = readoutText,
            Width = 54,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.Medium,
            Foreground = ResolveOverlayBrush("TextPrimaryBrush")
        };
        readout.Classes.Add("tnum");

        Button resetButton = new()
        {
            Focusable = false,
            IsEnabled = isResetEnabled,
            Content = new AvioIcon { Kind = AvioIconKind.ArrowCounterClockwise, Width = 13, Height = 13 }
        };
        resetButton.Classes.Add("stepper");
        AvioTooltip.SetText(resetButton, resetTooltip);
        resetButton.Click += (_, _) => onReset(readout, resetButton);

        Button decreaseButton = new()
        {
            Focusable = false,
            Content = new AvioIcon { Kind = AvioIconKind.Minus, Width = 13, Height = 13 }
        };
        decreaseButton.Classes.Add("stepper");
        AvioTooltip.SetText(decreaseButton, decreaseTooltip);
        decreaseButton.Click += (_, _) => onStep(-1, readout, resetButton);

        Button increaseButton = new()
        {
            Focusable = false,
            Content = new AvioIcon { Kind = AvioIconKind.Plus, Width = 13, Height = 13 }
        };
        increaseButton.Classes.Add("stepper");
        AvioTooltip.SetText(increaseButton, increaseTooltip);
        increaseButton.Click += (_, _) => onStep(1, readout, resetButton);

        controls.Children.Add(decreaseButton);
        controls.Children.Add(readout);
        controls.Children.Add(increaseButton);
        controls.Children.Add(resetButton);

        Grid.SetColumn(controls, 1);
        grid.Children.Add(controls);

        return new Border
        {
            Padding = new Thickness(10, 6),
            Child = grid
        };
    }

    private Button CreateCompactResetButton(string labelText)
    {
        Grid grid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8
        };

        AvioIcon icon = new()
        {
            Kind = AvioIconKind.ArrowCounterClockwise,
            Width = 15,
            Height = 15,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        TextBlock label = new()
        {
            Text = labelText,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);

        Button button = new()
        {
            Content = grid,
            Focusable = false
        };
        button.Classes.Add("menu-item");
        return button;
    }

    private void BuildSubtitleAppearanceTab(StackPanel targetPanel)
    {
        if (_viewModel is null)
        {
            return;
        }

        TextBlock scaleReadout = new()
        {
            Width = 46,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.Medium,
            Foreground = ResolveOverlayBrush("TextPrimaryBrush")
        };
        scaleReadout.Classes.Add("tnum");

        TextBlock positionReadout = new()
        {
            Width = 46,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.Medium,
            Foreground = ResolveOverlayBrush("TextPrimaryBrush")
        };
        positionReadout.Classes.Add("tnum");

        TextBlock persistenceHint = new()
        {
            FontSize = 11.5,
            Margin = new Thickness(10, 4, 10, 2),
            Foreground = ResolveOverlayBrush("TextMutedBrush")
        };

        Button resetButton = CreateSubtitleResetButton();

        void RefreshAppearanceReadouts()
        {
            scaleReadout.Text = string.Create(CultureInfo.InvariantCulture, $"{_viewModel.ActiveSubtitleScalePercent}%");
            positionReadout.Text = string.Create(CultureInfo.InvariantCulture, $"{_viewModel.ActiveSubtitlePosition}%");
            bool hasOverride = _viewModel.HasPerVideoSubtitleOverride;
            persistenceHint.Text = hasOverride ? "Saved for this video" : "Using default for this video";
            resetButton.IsEnabled = hasOverride;
        }

        resetButton.Click += (_, _) =>
        {
            _ = _viewModel.ResetActiveSubtitleAppearanceAsync();
            RefreshAppearanceReadouts();
        };

        // 1. Font Size row (sub-scale: 50%..200% in 5% steps)
        targetPanel.Children.Add(CreateSubtitleStepperRow(
            titleText: "Font Size",
            decreaseIcon: AvioIconKind.Minus,
            decreaseTooltip: "Decrease Subtitle Size",
            onDecrease: () =>
            {
                _ = _viewModel.StepActiveSubtitleScaleAsync(-5);
                RefreshAppearanceReadouts();
            },
            readout: scaleReadout,
            increaseIcon: AvioIconKind.Plus,
            increaseTooltip: "Increase Subtitle Size",
            onIncrease: () =>
            {
                _ = _viewModel.StepActiveSubtitleScaleAsync(5);
                RefreshAppearanceReadouts();
            }));

        // 2. Vertical Position row (sub-pos: 0%..110%, default 100%; lower moves subtitles up)
        targetPanel.Children.Add(CreateSubtitleStepperRow(
            titleText: "Vertical Position",
            decreaseIcon: AvioIconKind.ArrowUp,
            decreaseTooltip: "Move Subtitles Up",
            onDecrease: () =>
            {
                _ = _viewModel.StepActiveSubtitlePositionAsync(-2);
                RefreshAppearanceReadouts();
            },
            readout: positionReadout,
            increaseIcon: AvioIconKind.ArrowDown,
            increaseTooltip: "Move Subtitles Down",
            onIncrease: () =>
            {
                _ = _viewModel.StepActiveSubtitlePositionAsync(2);
                RefreshAppearanceReadouts();
            }));

        targetPanel.Children.Add(persistenceHint);

        targetPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        targetPanel.Children.Add(resetButton);
        RefreshAppearanceReadouts();
    }

    private Border CreateSubtitleStepperRow(
        string titleText,
        AvioIconKind decreaseIcon,
        string decreaseTooltip,
        Action onDecrease,
        TextBlock readout,
        AvioIconKind increaseIcon,
        string increaseTooltip,
        Action onIncrease)
    {
        Grid grid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12
        };

        TextBlock title = new()
        {
            Text = titleText,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextPrimaryBrush")
        };
        Grid.SetColumn(title, 0);
        grid.Children.Add(title);

        StackPanel controls = new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        Button decreaseButton = new()
        {
            Focusable = false,
            Content = new AvioIcon { Kind = decreaseIcon, Width = 14, Height = 14 }
        };
        decreaseButton.Classes.Add("stepper");
        AvioTooltip.SetText(decreaseButton, decreaseTooltip);
        decreaseButton.Click += (_, _) => onDecrease();

        Button increaseButton = new()
        {
            Focusable = false,
            Content = new AvioIcon { Kind = increaseIcon, Width = 14, Height = 14 }
        };
        increaseButton.Classes.Add("stepper");
        AvioTooltip.SetText(increaseButton, increaseTooltip);
        increaseButton.Click += (_, _) => onIncrease();

        controls.Children.Add(decreaseButton);
        controls.Children.Add(readout);
        controls.Children.Add(increaseButton);

        Grid.SetColumn(controls, 1);
        grid.Children.Add(controls);

        return new Border
        {
            Padding = new Thickness(10, 6),
            Child = grid
        };
    }

    private Button CreateSubtitleResetButton()
    {
        Grid grid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8
        };

        AvioIcon icon = new()
        {
            Kind = AvioIconKind.ArrowCounterClockwise,
            Width = 15,
            Height = 15,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        TextBlock label = new()
        {
            Text = "Reset to Default",
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);

        Button button = new()
        {
            Content = grid,
            Focusable = false
        };
        button.Classes.Add("menu-item");
        return button;
    }

    private static Button CreateOverlayMenuItem(string text, bool isSelected, bool useTabularNumbers, Action onClick)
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

        if (useTabularNumbers)
        {
            label.Classes.Add("tnum");
        }

        Grid.SetColumn(label, 0);
        grid.Children.Add(label);

        if (isSelected)
        {
            AvioIcon checkIcon = new()
            {
                Kind = AvioIconKind.Check,
                Width = 15,
                Height = 15,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(checkIcon, 1);
            grid.Children.Add(checkIcon);
        }

        Button button = new()
        {
            Content = grid,
            Focusable = false
        };
        button.Classes.Add("menu-item");
        if (isSelected)
        {
            button.Classes.Add("active");
        }

        button.Click += (_, _) => onClick();
        return button;
    }

    private TextBlock CreateOverlayEmptyLabel(string text)
    {
        return new TextBlock
        {
            Text = text,
            Margin = new Thickness(10, 6),
            Foreground = ResolveOverlayBrush("TextMutedBrush")
        };
    }

    private static string FormatOverlayTrackLabel(MediaTrack track, string fallbackPrefix)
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

    private IBrush ResolveOverlayBrush(string key)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out object? resource) && resource is IBrush brush)
        {
            return brush;
        }

        return Brushes.White;
    }

    private void OnWindowThemeVariantChanged(object? sender, EventArgs e)
    {
        Win32WindowHelper.ApplyImmersiveDarkMode(this);
    }

    private void FinalizePlaylistDrawerClosed()
    {
        if (_viewModel is { IsPlaylistDrawerOpen: true })
        {
            return;
        }

        PlaylistDrawer.SetAnimationCacheEnabled(false);
        PlaylistDrawer.Opacity = 0.0;
        _playlistDrawerTranslate.X = PlaylistDrawerSlideOffsetX;
        PlaylistDrawer.IsVisible = false;
        if (_viewModel is not null)
        {
            _viewModel.IsPlaylistDrawerBlurActive = false;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.HasActiveMedia))
        {
            _d3d11VideoView?.SetMediaActive(_viewModel.HasActiveMedia);
            if (!_viewModel.HasActiveMedia)
            {
                CancelHoldSpeedBoost();
            }
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.PlaybackState))
        {
            if (!_viewModel.IsPlaying)
            {
                CancelHoldSpeedBoost();
            }
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.DisplayTitle))
        {
            CancelHoldSpeedBoost();
        }
        else if (e.PropertyName is nameof(MainWindowViewModel.IsSettingsOpen) or
                 nameof(MainWindowViewModel.IsOverlayMenuOpen))
        {
            if (_viewModel.IsSettingsOpen || _viewModel.IsOverlayMenuOpen)
            {
                CancelHoldSpeedBoost();
            }
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsPlaybackIslandVisible))
        {
            PlaybackIsland.IsVisible = _viewModel.IsPlaybackIslandVisible &&
                                       (_viewModel.AreControlsVisible || PlaybackIsland.Opacity > 0.001);
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsResumePromptVisible))
        {
            UpdateResumePromptVisibility(_viewModel.IsResumePromptVisible);
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsStatsOverlayVisible))
        {
            if (_viewModel.IsStatsOverlayVisible)
            {
                _viewModel.RefreshPlaybackStats();
                _statsOverlayTimer.Start();
            }
            else
            {
                _statsOverlayTimer.Stop();
            }
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsShuffleEnabled))
        {
            PlaylistDrawer.UpdateShuffleIcon(_viewModel.IsShuffleEnabled);
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsPlaylistDrawerOpen))
        {
            if (_viewModel.IsPlaylistDrawerOpen)
            {
                CancelHoldSpeedBoost();
            }

            TitleBarIsland.UpdatePlaylistIcon(_viewModel.IsPlaylistDrawerOpen);
            int generation = ++_playlistDrawerAnimGeneration;

            if (_viewModel.IsPlaylistDrawerOpen)
            {
                bool wasVisible = PlaylistDrawer.IsVisible;
                _viewModel.IsPlaylistDrawerBlurActive = true;
                PlaylistDrawer.IsHitTestVisible = true;
                PlaylistDrawer.SetAnimationCacheEnabled(true);

                double startOpacity = wasVisible ? PlaylistDrawer.Opacity : 0.0;
                double startOffsetX = wasVisible ? _playlistDrawerTranslate.X : PlaylistDrawerSlideOffsetX;

                if (!wasVisible)
                {
                    // Render 1 silent warmup frame at sub-1/255 opacity so layout, BitmapCache,
                    // SaveLayer, and LiquidGlassBlurEngine GPU surfaces initialize before motion begins.
                    PlaylistDrawer.Opacity = WarmupOpacityEpsilon;
                    _playlistDrawerTranslate.X = PlaylistDrawerSlideOffsetX;
                    PlaylistDrawer.IsVisible = true;
                }

                double durationMs = wasVisible
                    ? Math.Max(70.0, PlaylistDrawerOpenDurationMs * (1.0 - startOpacity))
                    : PlaylistDrawerOpenDurationMs;

                RunVSyncAnimation(
                    () => _playlistDrawerAnimGeneration == generation && _viewModel is { IsPlaylistDrawerOpen: true },
                    durationMs,
                    easeIn: false,
                    warmUpFrame: !wasVisible,
                    applyEasedProgress: eased =>
                    {
                        PlaylistDrawer.Opacity = startOpacity + ((1.0 - startOpacity) * eased);
                        _playlistDrawerTranslate.X = startOffsetX * (1.0 - eased);
                    },
                    onCompleted: () =>
                    {
                        if (_playlistDrawerAnimGeneration == generation && _viewModel is { IsPlaylistDrawerOpen: true })
                        {
                            PlaylistDrawer.Opacity = 1.0;
                            _playlistDrawerTranslate.X = 0.0;
                            PlaylistDrawer.SetAnimationCacheEnabled(false);
                        }
                    });
            }
            else
            {
                PlaylistDrawer.IsHitTestVisible = false;
                if (!PlaylistDrawer.IsVisible || PlaylistDrawer.Opacity <= 0.001)
                {
                    FinalizePlaylistDrawerClosed();
                    return;
                }

                PlaylistDrawer.SetAnimationCacheEnabled(true);
                double startOpacity = PlaylistDrawer.Opacity;
                double startOffsetX = _playlistDrawerTranslate.X;
                double durationMs = Math.Max(60.0, PlaylistDrawerCloseDurationMs * startOpacity);

                RunVSyncAnimation(
                    () => _playlistDrawerAnimGeneration == generation && _viewModel is { IsPlaylistDrawerOpen: false },
                    durationMs,
                    easeIn: true,
                    warmUpFrame: false,
                    applyEasedProgress: eased =>
                    {
                        PlaylistDrawer.Opacity = startOpacity * (1.0 - eased);
                        _playlistDrawerTranslate.X = startOffsetX + ((PlaylistDrawerSlideOffsetX - startOffsetX) * eased);
                    },
                    onCompleted: FinalizePlaylistDrawerClosed);
            }
        }
    }
}
