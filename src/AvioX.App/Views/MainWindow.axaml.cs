using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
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

    private readonly MainWindowViewModel? _viewModel;
    private readonly IMpvRenderHost? _renderHost;
    private readonly SingleInstanceIpcService? _ipcService;
    private readonly AppUpdateService? _updateService;
    private readonly Func<SettingsViewModel>? _settingsViewModelFactory;
    private readonly DeferredMediaOpener? _deferredMediaOpener;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _blurDetachTimer;
    private readonly DispatcherTimer _fullscreenSettleTimer;
    private readonly DispatcherTimer _uncloakFallbackTimer;
    private readonly DispatcherTimer _statusPillTimer;
    private readonly InWindowTooltipController _tooltipController;
    private Bitmap? _idleBrandLogoBitmap;
    private WindowState _preFullscreenState = WindowState.Normal;
    private bool _isFullscreenTransitionInProgress;
    private int _fullscreenTransitionGeneration;
    private int _hoveredIslandCount;
    private PlaybackOverlayMenuKind? _activeOverlayMenuKind;
    private bool _shutdownPrepared;
    private bool _initialUncloakCompleted;
    private bool _backgroundUpdateCheckStarted;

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

        // Strictly exceeds the 200ms Opacity DoubleTransition on TitleBarIsland / PlaybackIsland by 30ms
        // so GlassSurface keeps live BackdropEffect intact throughout fade-out and detaches at Opacity == 0.
        _blurDetachTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(230)
        };
        _blurDetachTimer.Tick += OnBlurDetachTimerTick;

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

        _tooltipController = new InWindowTooltipController(this, RootGrid, InWindowTooltip, InWindowTooltipText);
        SettingsOverlay.CloseRequested += OnSettingsOverlayCloseRequested;
        SettingsOverlay.RestartRequested += OnSettingsOverlayRestartRequested;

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

        VideoView.RenderHost = renderHost;
        VideoView.NativeLibraryMissing += OnNativeLibraryMissing;
        VideoView.RenderInitializationFailed += OnRenderInitializationFailed;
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
        _autoHideTimer.Stop();
        _blurDetachTimer.Stop();
        RestoreFullscreenTransitionGuard();
        _tooltipController.Hide();
        CloseOverlayMenu();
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
        _blurDetachTimer.Stop();
        _blurDetachTimer.Tick -= OnBlurDetachTimerTick;
        _fullscreenSettleTimer.Stop();
        _fullscreenSettleTimer.Tick -= OnFullscreenSettleTimerTick;
        _uncloakFallbackTimer.Stop();
        _uncloakFallbackTimer.Tick -= OnUncloakFallbackTimerTick;
        _statusPillTimer.Stop();
        _statusPillTimer.Tick -= OnStatusPillTimerTick;
        SettingsOverlay.CloseRequested -= OnSettingsOverlayCloseRequested;
        SettingsOverlay.RestartRequested -= OnSettingsOverlayRestartRequested;
        SettingsOverlay.Dispose();
        _tooltipController.Dispose();

        ActualThemeVariantChanged -= OnWindowThemeVariantChanged;
        PointerEntered -= OnWindowPointerEntered;
        PointerExited -= OnWindowPointerExited;
        RemoveHandler(KeyDownEvent, OnPreviewKeyDown);

        VideoView.NativeLibraryMissing -= OnNativeLibraryMissing;
        VideoView.RenderInitializationFailed -= OnRenderInitializationFailed;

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
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.SeekRelativeAsync(-_viewModel.CurrentSettings.SeekStepSeconds);
                break;

            case Key.Right:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.SeekRelativeAsync(_viewModel.CurrentSettings.SeekStepSeconds);
                break;

            case Key.Up:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.AdjustVolumeAsync(5.0);
                break;

            case Key.Down:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.AdjustVolumeAsync(-5.0);
                break;

            case Key.M:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.ToggleMuteAsync();
                break;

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

    private void OnSettingsOverlayRestartRequested(object? sender, EventArgs e)
    {
        RestartApplication();
    }

    private void RestartApplication()
    {
        string? processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath))
        {
            return;
        }

        string? activeMediaPath = _viewModel?.CurrentLocalFilePath;
        SettingsOverlay.FlushPendingSettingsSync();
        Win32WindowHelper.SetCloaked(this, cloaked: true);
        PrepareShutdownOnce();

        // Release the single-instance Named Pipe synchronously so the relaunched process becomes primary.
        _ipcService?.Dispose();

        try
        {
            ProcessStartInfo startInfo = new()
            {
                FileName = processPath,
                UseShellExecute = false
            };

            if (!string.IsNullOrWhiteSpace(activeMediaPath) && File.Exists(activeMediaPath))
            {
                startInfo.ArgumentList.Add(activeMediaPath);
            }

            _ = Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception)
        {
            Win32WindowHelper.SetCloaked(this, cloaked: false);
            _viewModel?.ReportRenderError($"Failed to restart AvioX: {ex.Message}");
            return;
        }

        Close();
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
        PlaybackStatusPill.IsVisible = true;
        PlaybackStatusPill.Opacity = 1.0;
        _statusPillTimer.Stop();
        _statusPillTimer.Start();
    }

    private void OnStatusPillTimerTick(object? sender, EventArgs e)
    {
        _statusPillTimer.Stop();
        PlaybackStatusPill.Opacity = 0.0;
        PlaybackStatusPill.IsVisible = false;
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

    private void OnIdleOpenVideoClick(object? sender, RoutedEventArgs e)
    {
        _ = OpenVideoPickerAsync();
    }

    private void OnWindowPointerEntered(object? sender, PointerEventArgs e)
    {
        _viewModel?.AutoHide.NotifyPointerEntered();
    }

    private void OnWindowPointerExited(object? sender, PointerEventArgs e)
    {
        _hoveredIslandCount = 0;
        _viewModel?.AutoHide.NotifyPointerExited();
    }

    private void OnVideoPointerMoved(object? sender, PointerEventArgs e)
    {
        _viewModel?.AutoHide.NotifyUserActivity();
    }

    private void OnVideoPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _viewModel?.AutoHide.NotifyUserActivity();
    }

    private void OnVideoDoubleTapped(object? sender, TappedEventArgs e)
    {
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

    private void OnBlurDetachTimerTick(object? sender, EventArgs e)
    {
        _blurDetachTimer.Stop();
        if (_viewModel is not null && !_viewModel.AreControlsVisible)
        {
            _viewModel.IsControlsBlurActive = false;
        }
    }

    private void ApplyControlsVisibility()
    {
        if (_viewModel is null)
        {
            return;
        }

        bool visible = _viewModel.AreControlsVisible;
        if (visible)
        {
            _blurDetachTimer.Stop();
            _viewModel.IsControlsBlurActive = true;
        }
        else
        {
            _tooltipController.Hide();
            _blurDetachTimer.Stop();
            _blurDetachTimer.Start();
        }

        TitleBarIsland.Opacity = visible ? 1.0 : 0.0;
        TitleBarIsland.IsHitTestVisible = visible;

        PlaybackIsland.Opacity = visible ? 1.0 : 0.0;
        PlaybackIsland.IsHitTestVisible = visible;

        VideoHitSurface.Cursor = _viewModel.IsCursorHidden
            ? HiddenCursor
            : Cursor.Default;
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
                VideoView.RequestImmediateRedraw();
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
            VideoView.RequestImmediateRedraw();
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

        VideoView.RequestImmediateRedraw();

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
        VideoView.RequestImmediateRedraw();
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
        VideoView.RequestImmediateRedraw();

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

        if (_viewModel.IsOverlayMenuOpen && _activeOverlayMenuKind == request.Kind)
        {
            _ = CloseOverlayMenu();
            return;
        }

        _viewModel.AutoHide.NotifyUserActivity();
        OverlayMenuItemsPanel.Children.Clear();

        switch (request.Kind)
        {
            case PlaybackOverlayMenuKind.Speed:
                OverlayMenuSurface.MinWidth = 116;
                OverlayMenuSurface.MaxWidth = 160;
                BuildSpeedOverlayMenu();
                break;

            case PlaybackOverlayMenuKind.Audio:
                OverlayMenuSurface.MinWidth = 210;
                OverlayMenuSurface.MaxWidth = 320;
                BuildAudioOverlayMenu();
                break;

            case PlaybackOverlayMenuKind.Subtitle:
                OverlayMenuSurface.MinWidth = 230;
                OverlayMenuSurface.MaxWidth = 340;
                BuildSubtitleOverlayMenu();
                break;
        }

        _activeOverlayMenuKind = request.Kind;
        PlaybackIsland.SetActiveOverlayMenu(request.Kind);
        _tooltipController.Hide();
        OverlayMenuSurface.Opacity = 0.0;
        OverlayMenuSurface.RenderTransform = TransformOperations.Parse("translateY(8px)");
        _viewModel.IsOverlayMenuOpen = true;

        PositionOverlayMenuAboveAnchor(request.Kind, request.Anchor);

        Dispatcher.UIThread.Post(() =>
        {
            if (_viewModel is { IsOverlayMenuOpen: true })
            {
                OverlayMenuSurface.Opacity = 1.0;
                OverlayMenuSurface.RenderTransform = TransformOperations.Parse("translateY(0px)");
            }
        }, DispatcherPriority.Render);
    }

    private void PositionOverlayMenuAboveAnchor(PlaybackOverlayMenuKind kind, Control anchor)
    {
        OverlayMenuSurface.Measure(new Size(OverlayMenuSurface.MaxWidth, 340));

        double rootWidth = RootGrid.Bounds.Width;
        double rootHeight = RootGrid.Bounds.Height;
        double menuWidth = Math.Max(OverlayMenuSurface.MinWidth, OverlayMenuSurface.DesiredSize.Width);

        double rightMargin;
        if (kind == PlaybackOverlayMenuKind.Speed)
        {
            Point? anchorTopLeft = anchor.TranslatePoint(new Point(0, 0), RootGrid);
            double desiredRightMargin = anchorTopLeft.HasValue
                ? rootWidth - (anchorTopLeft.Value.X + (anchor.Bounds.Width / 2.0) + (menuWidth / 2.0))
                : 8.0;
            double maxRightMargin = Math.Max(8.0, rootWidth - menuWidth - 8.0);
            rightMargin = Math.Clamp(desiredRightMargin, 8.0, maxRightMargin);
        }
        else
        {
            // Audio & Subtitle popups dock flush to the right window edge (8px inset).
            rightMargin = 8.0;
        }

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

    private bool CloseOverlayMenu()
    {
        if (_viewModel is null || !_viewModel.IsOverlayMenuOpen)
        {
            return false;
        }

        _activeOverlayMenuKind = null;
        PlaybackIsland.SetActiveOverlayMenu(null);
        _viewModel.IsOverlayMenuOpen = false;
        OverlayMenuItemsPanel.Children.Clear();
        return true;
    }

    private void BuildSpeedOverlayMenu()
    {
        if (_viewModel is null)
        {
            return;
        }

        double currentSpeed = _viewModel.Speed;
        foreach (double preset in SpeedPresets)
        {
            bool isSelected = Math.Abs(currentSpeed - preset) < 0.01;
            string label = string.Create(CultureInfo.InvariantCulture, $"{preset:0.##}x");
            OverlayMenuItemsPanel.Children.Add(CreateOverlayMenuItem(label, isSelected, useTabularNumbers: true, () =>
            {
                _ = CloseOverlayMenu();
                _ = _viewModel.SetSpeedAsync(preset);
            }));
        }
    }

    private void BuildAudioOverlayMenu()
    {
        if (_viewModel is null)
        {
            return;
        }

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
            _ = CloseOverlayMenu();
            _ = _viewModel.SelectAudioTrackAsync(null);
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
                    _ = CloseOverlayMenu();
                    _ = _viewModel.SelectAudioTrackAsync(trackId);
                }));
        }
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

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.IsPlaylistDrawerOpen) && _viewModel is not null)
        {
            if (_viewModel.IsPlaylistDrawerOpen)
            {
                PlaylistDrawer.Opacity = 0.0;
                PlaylistDrawer.RenderTransform = TransformOperations.Parse("translateX(16px)");
                Dispatcher.UIThread.Post(() =>
                {
                    if (_viewModel is { IsPlaylistDrawerOpen: true })
                    {
                        PlaylistDrawer.Opacity = 1.0;
                        PlaylistDrawer.RenderTransform = TransformOperations.Parse("translateX(0px)");
                    }
                }, DispatcherPriority.Render);
            }
            else
            {
                PlaylistDrawer.Opacity = 0.0;
                PlaylistDrawer.RenderTransform = TransformOperations.Parse("translateX(16px)");
            }
        }
    }
}
