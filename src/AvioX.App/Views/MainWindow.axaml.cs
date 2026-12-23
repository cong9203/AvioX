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
using AvioX.Core.Formatting;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Media.Mpv;
using Material.Icons;
using Material.Icons.Avalonia;

namespace AvioX.App.Views;

public sealed partial class MainWindow : Window, IDisposable
{
    private static readonly Uri AppIconUri = new("avares://AvioX/Assets/app.ico");
    private static readonly Uri AppLogoUri = new("avares://AvioX/Assets/app-glyph.png");
    private static readonly Cursor HiddenCursor = new(StandardCursorType.None);
    private static readonly double[] SpeedPresets = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0];

    private enum TuneMenuPage
    {
        Main,
        Speed,
        Audio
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

    private readonly MainWindowViewModel? _viewModel;
    private readonly IMpvRenderHost? _renderHost;
    private readonly SingleInstanceIpcService? _ipcService;
    private readonly AppUpdateService? _updateService;
    private readonly Func<SettingsViewModel>? _settingsViewModelFactory;
    private readonly DeferredMediaOpener? _deferredMediaOpener;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _fullscreenSettleTimer;
    private readonly DispatcherTimer _uncloakFallbackTimer;
    private readonly DispatcherTimer _statusPillTimer;
    private readonly DispatcherTimer _videoClickPlayPauseTimer;
    private readonly DispatcherTimer _statsOverlayTimer;
    private readonly InWindowTooltipController _tooltipController;
    private readonly TranslateTransform _playlistDrawerTranslate = new(PlaylistDrawerSlideOffsetX, 0.0);
    private readonly ScaleTransform _overlayMenuScale = new(OverlayMenuClosedScale, OverlayMenuClosedScale);
    private readonly TranslateTransform _overlayMenuTranslate = new(0.0, OverlayMenuOpenOffsetY);
    private readonly TranslateTransform _overlaySubmenuTranslate = new(0.0, 0.0);
    private Bitmap? _idleBrandLogoBitmap;
    private WindowState _preFullscreenState = WindowState.Normal;
    private bool _isFullscreenTransitionInProgress;
    private int _fullscreenTransitionGeneration;
    private int _controlsFadeGeneration;
    private bool? _lastAppliedControlsVisible;
    private int _playlistDrawerAnimGeneration;
    private int _overlayMenuAnimGeneration;
    private int _tuneSubmenuAnimGeneration;
    private int _statusPillAnimGeneration;
    private int _hoveredIslandCount;
    private PlaybackOverlayMenuKind? _activeOverlayMenuKind;
    private TuneMenuPage _activeTunePage = TuneMenuPage.Main;
    private bool _isOverlayMenuClosing;
    private bool _shutdownPrepared;
    private bool _initialUncloakCompleted;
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

        _statusPillTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1800)
        };
        _statusPillTimer.Tick += OnStatusPillTimerTick;

        _videoClickPlayPauseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _videoClickPlayPauseTimer.Tick += OnVideoClickPlayPauseTimerTick;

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

        _tooltipController = new InWindowTooltipController(this, RootGrid, InWindowTooltip, InWindowTooltipText);
        SettingsOverlay.CloseRequested += OnSettingsOverlayCloseRequested;

        PropertyChanged += OnWindowPropertyChanged;
        ActualThemeVariantChanged += OnWindowThemeVariantChanged;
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
        AppUpdateService? updateService = null)
        : this()
    {
        _viewModel = viewModel;
        _renderHost = renderHost;
        _ipcService = ipcService;
        _updateService = updateService;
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
        viewModel.RepeatModeVisualChanged += OnRepeatModeVisualChanged;
        viewModel.AutoHide.VisibilityChanged += OnAutoHideVisibilityChanged;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        ipcService.ArgumentsReceived += OnIpcArgumentsReceived;

        TitleBarIsland.UpdateMaximizeRestoreIcon(WindowState == WindowState.Maximized);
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
        Win32WindowHelper.SetCloaked(this, cloaked: true);
        PrepareShutdownOnce();
        base.OnClosing(e);
    }

    private void OnUncloakFallbackTimerTick(object? sender, EventArgs e)
    {
        UncloakWindowOnce();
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

        if (!_backgroundUpdateCheckStarted && _updateService is not null)
        {
            _backgroundUpdateCheckStarted = true;
            _ = _updateService.CheckForUpdatesAsync(isBackgroundCheck: true);
        }
    }

    private void PrepareForUpdateRestart()
    {
        SettingsOverlay.FlushPendingSettingsSync();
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
        _autoHideTimer.Stop();
        _statusPillTimer.Stop();
        _videoClickPlayPauseTimer.Stop();
        RestoreFullscreenTransitionGuard();
        _tooltipController.Hide();
        CloseOverlayMenu(immediate: true);
        CloseSettingsOverlay(immediate: true);

        // Capture plain immutable resume data on UI thread before halting libmpv and persisting off-context.
        ResumeEntry? resumeSnapshot = _viewModel?.TryCaptureResumeSnapshot();

        // Immediately stop new frame redraws/events and begin async libmpv audio/demuxer teardown.
        _renderHost?.BeginShutdown();

        if (_viewModel is not null && resumeSnapshot is not null)
        {
            Task saveTask = Task.Run(() => _viewModel.SaveResumeSnapshotAsync(resumeSnapshot));
            _ = saveTask.Wait(TimeSpan.FromMilliseconds(500));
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
        _statusPillTimer.Stop();
        _statusPillTimer.Tick -= OnStatusPillTimerTick;
        _videoClickPlayPauseTimer.Stop();
        _videoClickPlayPauseTimer.Tick -= OnVideoClickPlayPauseTimerTick;
        _statsOverlayTimer.Stop();
        _statsOverlayTimer.Tick -= OnStatsOverlayTimerTick;
        SettingsOverlay.CloseRequested -= OnSettingsOverlayCloseRequested;
        SettingsOverlay.Dispose();
        _tooltipController.Dispose();

        ActualThemeVariantChanged -= OnWindowThemeVariantChanged;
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

        if (_viewModel is not null)
        {
            _viewModel.VideoSizeAvailable -= OnVideoSizeAvailable;
            _viewModel.TransportIconsInvalidated -= OnTransportIconsInvalidated;
            _viewModel.RepeatModeVisualChanged -= OnRepeatModeVisualChanged;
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
        _idleBrandLogoBitmap?.Dispose();
        _idleBrandLogoBitmap = null;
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
                if (!SettingsOverlay.TryHandleEscape())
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

        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.TogglePlayPauseAsync();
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

                    _ = _viewModel.SeekRelativeAsync(-step);
                    if (keepHudHidden)
                    {
                        ShowPlaybackStatusPill($"-{step}s");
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

                    _ = _viewModel.SeekRelativeAsync(step);
                    if (keepHudHidden)
                    {
                        ShowPlaybackStatusPill($"+{step}s");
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
                    if (keepHudHidden)
                    {
                        ShowPlaybackStatusPill($"Volume {(int)Math.Round(_viewModel.Volume)}%");
                    }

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
                    if (keepHudHidden)
                    {
                        ShowPlaybackStatusPill($"Volume {(int)Math.Round(_viewModel.Volume)}%");
                    }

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
                    if (keepHudHidden)
                    {
                        ShowPlaybackStatusPill(nextMuted ? "Muted" : $"Volume {(int)Math.Round(_viewModel.Volume)}%");
                    }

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

        if (AssetLoader.Exists(AppLogoUri))
        {
            using Stream logoStream = AssetLoader.Open(AppLogoUri);
            _idleBrandLogoBitmap = new Bitmap(logoStream);
            IdleBrandLogoImage.Source = _idleBrandLogoBitmap;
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
            ShowPlaybackStatusPill($"Chapter: {title}");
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
            ShowPlaybackStatusPill($"Chapter: {title}");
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
            ShowPlaybackStatusPill(status);
        }
    }

    private void ShowPlaybackStatusPill(string message)
    {
        PlaybackStatusPillText.Text = message;
        int generation = ++_statusPillAnimGeneration;
        double startOpacity = PlaybackStatusPill.IsVisible ? PlaybackStatusPill.Opacity : 0.0;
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

    private void OnStatusPillTimerTick(object? sender, EventArgs e)
    {
        _statusPillTimer.Stop();
        int generation = ++_statusPillAnimGeneration;
        if (!PlaybackStatusPill.IsVisible)
        {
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
            });
    }

    private void ToggleSettingsOverlay()
    {
        if (_viewModel?.IsSettingsOpen == true || SettingsOverlay.IsOpen)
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

        SettingsViewModel settingsViewModel = _settingsViewModelFactory();
        _viewModel.IsSettingsOpen = true;
        SettingsOverlay.Open(settingsViewModel);
    }

    private void CloseSettingsOverlay(bool immediate = false)
    {
        if (!SettingsOverlay.IsOpen && _viewModel?.IsSettingsOpen != true)
        {
            return;
        }

        _tooltipController.Hide();
        SettingsOverlay.Close(immediate);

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
                RenderHost = _renderHost
            };
            d3d11View.SetMediaActive(_viewModel?.HasActiveMedia == true);
            d3d11View.NativeLibraryMissing += OnNativeLibraryMissing;
            d3d11View.FallbackToAngleRequested += OnD3D11FallbackToAngleRequested;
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

    private void OnVideoPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.AutoHide.NotifyUserActivity();

        if (_viewModel.HasActiveMedia &&
            e.ClickCount == 1 &&
            e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _videoClickPlayPauseTimer.Stop();
            _videoClickPlayPauseTimer.Start();
        }
    }

    private void OnVideoClickPlayPauseTimerTick(object? sender, EventArgs e)
    {
        _videoClickPlayPauseTimer.Stop();
        if (_viewModel is { HasActiveMedia: true })
        {
            _ = _viewModel.TogglePlayPauseAsync();
        }
    }

    private void OnVideoDoubleTapped(object? sender, TappedEventArgs e)
    {
        _videoClickPlayPauseTimer.Stop();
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
            if (!string.IsNullOrWhiteSpace(localPath))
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
        OverlayMenuItemsPanel.Opacity = 1.0;
        _overlaySubmenuTranslate.X = 0.0;
        OverlayMenuItemsPanel.Children.Clear();

        switch (request.Kind)
        {
            case PlaybackOverlayMenuKind.Tune:
                OverlayMenuSurface.MinWidth = 256;
                OverlayMenuSurface.MaxWidth = 310;
                BuildTuneMainMenu();
                break;

            case PlaybackOverlayMenuKind.Subtitle:
                OverlayMenuSurface.MinWidth = 230;
                OverlayMenuSurface.MaxWidth = 340;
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
        OverlayMenuSurface.Measure(new Size(OverlayMenuSurface.MaxWidth, 340));

        double rootHeight = RootGrid.Bounds.Height;
        const double rightMargin = 8.0;

        // Anchor strictly above the detached seekbar + 8px clearance so menus never overlap AvioPlaybackIsland.
        double? seekBarTop = PlaybackIsland.GetSeekBarTopIn(RootGrid);
        double bottomMargin = seekBarTop.HasValue
            ? Math.Max(88.0, rootHeight - seekBarTop.Value + 8.0)
            : 88.0;

        OverlayMenuSurface.Margin = new Thickness(8, 8, rightMargin, bottomMargin);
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

            case TuneMenuPage.Audio:
                BuildTuneAudioSubmenu();
                break;
        }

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
        OverlayMenuItemsPanel.Children.Add(CreateStableVolumeMenuRow());

        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        // 2. Playback Speed drill-down row
        string speedSummary = FormatSpeedDisplay(_viewModel.Speed);
        OverlayMenuItemsPanel.Children.Add(CreateDrillDownMenuItem(
            MaterialIconKind.PlaySpeed,
            "Playback Speed",
            speedSummary,
            useTabularSummary: true,
            () => NavigateTuneMenu(TuneMenuPage.Speed, isForward: true)));

        // 3. Audio Track drill-down row
        string audioSummary = FormatActiveAudioSummary(_viewModel.AudioTracks);
        OverlayMenuItemsPanel.Children.Add(CreateDrillDownMenuItem(
            MaterialIconKind.VolumeSource,
            "Audio Track",
            audioSummary,
            useTabularSummary: false,
            () => NavigateTuneMenu(TuneMenuPage.Audio, isForward: true)));
    }

    private Button CreateStableVolumeMenuRow()
    {
        bool initialChecked = _viewModel?.EnableStableVolume == true;

        ToggleButton toggleSwitch = new()
        {
            IsChecked = initialChecked,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Center
        };
        toggleSwitch.Classes.Add("switch");
        toggleSwitch.IsCheckedChanged += (_, _) =>
        {
            if (_viewModel is not null)
            {
                bool next = toggleSwitch.IsChecked == true;
                if (_viewModel.EnableStableVolume != next)
                {
                    _ = _viewModel.SetStableVolumeAsync(next);
                }
            }
        };

        Grid rowGrid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 10
        };

        MaterialIcon icon = new()
        {
            Kind = MaterialIconKind.Equalizer,
            Width = 17,
            Height = 17,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveOverlayBrush("TextSecondaryBrush")
        };
        Grid.SetColumn(icon, 0);
        rowGrid.Children.Add(icon);

        TextBlock title = new()
        {
            Text = "Stable Volume",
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
        rowButton.Click += (_, _) =>
        {
            toggleSwitch.IsChecked = !(toggleSwitch.IsChecked == true);
        };

        return rowButton;
    }

    private Button CreateDrillDownMenuItem(
        MaterialIconKind leadingIcon,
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

        MaterialIcon icon = new()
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

        MaterialIcon chevron = new()
        {
            Kind = MaterialIconKind.ChevronRight,
            Width = 16,
            Height = 16,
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

        MaterialIcon backIcon = new()
        {
            Kind = MaterialIconKind.ChevronLeft,
            Width = 17,
            Height = 17,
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
                NavigateTuneMenu(TuneMenuPage.Main, isForward: false);
            }));
        }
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

        IReadOnlyList<MediaTrack> tracks = _viewModel.SubtitleTracks;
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
            _ = CloseOverlayMenu();
            _ = _viewModel.SelectSubtitleTrackAsync(null);
        }));

        foreach (MediaTrack track in tracks)
        {
            int trackId = track.Id;
            OverlayMenuItemsPanel.Children.Add(CreateOverlayMenuItem(
                FormatOverlayTrackLabel(track, "Subtitle"),
                track.IsSelected,
                useTabularNumbers: false,
                () =>
                {
                    _ = CloseOverlayMenu();
                    _ = _viewModel.SelectSubtitleTrackAsync(trackId);
                }));
        }

        OverlayMenuItemsPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(4, 4),
            Background = ResolveOverlayBrush("BorderSubtleBrush")
        });

        OverlayMenuItemsPanel.Children.Add(CreateOverlayMenuItem("Load External Subtitle...", isSelected: false, useTabularNumbers: false, () =>
        {
            _ = CloseOverlayMenu();
            _ = OpenSubtitlePickerAsync();
        }));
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
            MaterialIcon checkIcon = new()
            {
                Kind = MaterialIconKind.Check,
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
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsPlaybackIslandVisible))
        {
            PlaybackIsland.IsVisible = _viewModel.IsPlaybackIslandVisible &&
                                       (_viewModel.AreControlsVisible || PlaybackIsland.Opacity > 0.001);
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
        else if (e.PropertyName == nameof(MainWindowViewModel.IsPlaylistDrawerOpen))
        {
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
