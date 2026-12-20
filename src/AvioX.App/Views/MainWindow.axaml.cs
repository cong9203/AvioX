using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvioX.App.Services;
using AvioX.App.ViewModels;
using AvioX.Core.Formatting;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Media.Mpv;

namespace AvioX.App.Views;

public sealed partial class MainWindow : Window, IDisposable
{
    private static readonly Uri AppIconUri = new("avares://AvioX.App/Assets/app.ico");
    private static readonly Uri AppLogoUri = new("avares://AvioX.App/Assets/app.png");
    private static readonly Cursor HiddenCursor = new(StandardCursorType.None);

    private readonly MainWindowViewModel? _viewModel;
    private readonly SingleInstanceIpcService? _ipcService;
    private readonly Func<SettingsWindow>? _settingsWindowFactory;
    private readonly DispatcherTimer _autoHideTimer;
    private SettingsWindow? _settingsWindow;
    private Bitmap? _idleBrandLogoBitmap;
    private WindowState _preFullscreenState = WindowState.Normal;
    private int _hoveredIslandCount;

    public MainWindow()
    {
        InitializeComponent();
        TryLoadWindowIcon();

        _autoHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        _autoHideTimer.Tick += OnAutoHideTimerTick;

        PropertyChanged += OnWindowPropertyChanged;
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
        Func<SettingsWindow> settingsWindowFactory)
        : this()
    {
        _viewModel = viewModel;
        _ipcService = ipcService;
        _settingsWindowFactory = settingsWindowFactory;
        DataContext = viewModel;

        VideoView.RenderHost = renderHost;
        VideoView.NativeLibraryMissing += OnNativeLibraryMissing;
        VideoView.RenderInitializationFailed += OnRenderInitializationFailed;

        viewModel.VideoSizeAvailable += OnVideoSizeAvailable;
        viewModel.TransportIconsInvalidated += OnTransportIconsInvalidated;
        viewModel.RepeatModeVisualChanged += OnRepeatModeVisualChanged;
        viewModel.AutoHide.VisibilityChanged += OnAutoHideVisibilityChanged;
        ipcService.ArgumentsReceived += OnIpcArgumentsReceived;

        TitleBarIsland.UpdateMaximizeRestoreIcon(WindowState == WindowState.Maximized);
        PlaylistDrawer.UpdateRepeatIcon(viewModel.RepeatMode);
        SyncTransportIcons();
        ApplyControlsVisibility();
        _autoHideTimer.Start();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        if (_viewModel is not null && App.StartupFilePaths is { Count: > 0 } startupPaths)
        {
            IReadOnlyList<string> paths = startupPaths;
            App.StartupFilePaths = null;
            _ = _viewModel.OpenPathsAsync(paths);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_settingsWindow is not null)
        {
            SettingsWindow settingsWin = _settingsWindow;
            _settingsWindow = null;
            settingsWin.Close();
        }

        if (_viewModel is not null)
        {
            _viewModel.SaveCurrentPositionAsync().GetAwaiter().GetResult();
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _autoHideTimer.Stop();
        _autoHideTimer.Tick -= OnAutoHideTimerTick;

        VideoView.NativeLibraryMissing -= OnNativeLibraryMissing;
        VideoView.RenderInitializationFailed -= OnRenderInitializationFailed;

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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (_viewModel is null)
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
            OpenOrFocusSettingsWindow();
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
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.MovePreviousTrackAsync();
                break;

            case Key.PageDown:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                _ = _viewModel.MoveNextTrackAsync();
                break;

            case Key.F:
                e.Handled = true;
                _viewModel.AutoHide.NotifyUserActivity();
                ToggleFullscreen();
                break;

            case Key.Escape:
                if (PlaybackIsland.CloseAllPopups())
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
        TitleBarIsland.SettingsRequested += (_, _) => OpenOrFocusSettingsWindow();
        TitleBarIsland.MinimizeRequested += (_, _) => WindowState = WindowState.Minimized;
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
        PlaybackIsland.SpeedSelected += (_, speed) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.SetSpeedAsync(speed);
            }
        };
        PlaybackIsland.AudioTrackSelected += (_, trackId) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.SelectAudioTrackAsync(trackId);
            }
        };
        PlaybackIsland.SubtitleTrackSelected += (_, trackId) =>
        {
            if (_viewModel is not null)
            {
                _ = _viewModel.SelectSubtitleTrackAsync(trackId);
            }
        };
        PlaybackIsland.LoadExternalSubtitleRequested += (_, _) => _ = OpenSubtitlePickerAsync();
        PlaybackIsland.FullscreenToggleRequested += (_, _) => ToggleFullscreen();
        PlaybackIsland.SliderDragStateChanged += (_, dragging) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.AutoHide.IsDraggingSlider = dragging;
            }
        };
        PlaybackIsland.PopupOpenStateChanged += (_, isOpen) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.AutoHide.IsPopupOpen = isOpen;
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
            IdleBrandLogo.Source = _idleBrandLogoBitmap;
            IdleBrandLogo.IsVisible = true;
        }
    }

    private void OpenOrFocusSettingsWindow()
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Activate();
            return;
        }

        if (_settingsWindowFactory is null)
        {
            return;
        }

        SettingsWindow settingsWindow = _settingsWindowFactory();
        _settingsWindow = settingsWindow;

        if (_viewModel is not null)
        {
            _viewModel.AutoHide.IsPopupOpen = true;
        }

        settingsWindow.Closed += (_, _) =>
        {
            if (ReferenceEquals(_settingsWindow, settingsWindow))
            {
                _settingsWindow = null;
            }

            if (_viewModel is not null)
            {
                _viewModel.AutoHide.IsPopupOpen = PlaybackIsland.IsAnyPopupOpen;
            }
        };

        settingsWindow.Show(this);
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

    private void ApplyControlsVisibility()
    {
        if (_viewModel is null)
        {
            return;
        }

        bool visible = _viewModel.AreControlsVisible;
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
                _ = _viewModel.OpenPathsAsync(paths);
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
    }

    private void ToggleMaximizeRestore()
    {
        if (WindowState == WindowState.FullScreen)
        {
            ExitFullscreen();
            return;
        }

        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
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
            WindowState = WindowState.FullScreen;
        }
    }

    private void ExitFullscreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = _preFullscreenState;
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != WindowStateProperty)
        {
            return;
        }

        bool isMaximized = WindowState == WindowState.Maximized;
        bool isFullscreen = WindowState == WindowState.FullScreen;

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
}
