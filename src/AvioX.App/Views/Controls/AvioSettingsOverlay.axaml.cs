using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using AvioX.App.ViewModels;
using AvioX.Core.Models;

namespace AvioX.App.Views.Controls;

public sealed partial class AvioSettingsOverlay : UserControl, IDisposable
{
    private const double OpenFadeDurationMs = 120.0;
    private const double CloseFadeDurationMs = 90.0;
    private static readonly Uri AppLogoUri = new("avares://AvioX/Assets/app-glyph.png");

    private SettingsViewModel? _viewModel;
    private Bitmap? _aboutLogoBitmap;
    private int _fadeGeneration;
    private int _switchTransitionGeneration;
    private bool _isOpen;

    public AvioSettingsOverlay()
    {
        InitializeComponent();
        SetSwitchTransitionsSuppressed(true);
        TryLoadBrandLogo();
    }

    public bool IsOpen => _isOpen;

    public event EventHandler? CloseRequested;

    public event EventHandler? RestartRequested;

    public void Open(SettingsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        SetSwitchTransitionsSuppressed(true);

        if (_viewModel is not null && !ReferenceEquals(_viewModel, viewModel))
        {
            _ = _viewModel.CommitTextSettingsAsync();
            DataContext = null;
        }

        _viewModel = viewModel;
        _viewModel.RefreshRuntimeInfo();
        DataContext = viewModel;
        _isOpen = true;

        int generation = ++_fadeGeneration;
        IsVisible = true;
        IsHitTestVisible = true;
        ScheduleEnableSwitchTransitions();
        StartOpacityFade(generation, fromOpacity: Opacity, toOpacity: 1.0, durationMs: OpenFadeDurationMs, easeOut: true, hideOnComplete: false);
    }

    public void Close(bool immediate = false)
    {
        SettingsViewModel? closingVm = _viewModel;
        _isOpen = false;
        int generation = ++_fadeGeneration;
        IsHitTestVisible = false;

        if (closingVm is not null)
        {
            closingVm.CloseLicensesViewer();
            if (immediate)
            {
                Task commitTask = Task.Run(() => closingVm.CommitTextSettingsAsync());
                _ = commitTask.Wait(TimeSpan.FromMilliseconds(400));
            }
            else
            {
                _ = closingVm.CommitTextSettingsAsync();
            }
        }

        if (immediate || !IsVisible || Opacity <= 0.01)
        {
            Opacity = 0.0;
            IsVisible = false;
            DetachViewModel(closingVm);
            return;
        }

        StartOpacityFade(generation, fromOpacity: Opacity, toOpacity: 0.0, durationMs: CloseFadeDurationMs, easeOut: false, hideOnComplete: true, detachVmOnComplete: closingVm);
    }

    public bool TryHandleEscape()
    {
        if (_viewModel is not null && _viewModel.IsLicensesViewerOpen)
        {
            _viewModel.CloseLicensesViewer();
            return true;
        }

        return false;
    }

    public void FlushPendingSettingsSync()
    {
        if (_viewModel is not null)
        {
            Task commitTask = Task.Run(() => _viewModel.CommitTextSettingsAsync());
            _ = commitTask.Wait(TimeSpan.FromMilliseconds(400));
        }
    }

    public void Dispose()
    {
        _fadeGeneration++;
        _viewModel?.Dispose();
        _viewModel = null;
        DataContext = null;
        _aboutLogoBitmap?.Dispose();
        _aboutLogoBitmap = null;
    }

    private void DetachViewModel(SettingsViewModel? target)
    {
        if (target is not null && ReferenceEquals(_viewModel, target))
        {
            SetSwitchTransitionsSuppressed(true);
            target.Dispose();
            _viewModel = null;
            DataContext = null;
        }
    }

    private void SetSwitchTransitionsSuppressed(bool suppressed)
    {
        foreach (ILogical logical in this.GetLogicalDescendants())
        {
            if (logical is ToggleButton toggle && toggle.Classes.Contains("switch"))
            {
                toggle.Classes.Set("no-transitions", suppressed);
            }
        }
    }

    private void ScheduleEnableSwitchTransitions()
    {
        int generation = ++_switchTransitionGeneration;
        Dispatcher.UIThread.Post(() =>
        {
            if (_isOpen && _switchTransitionGeneration == generation)
            {
                SetSwitchTransitionsSuppressed(false);
            }
        }, DispatcherPriority.Background);
    }

    private void StartOpacityFade(
        int generation,
        double fromOpacity,
        double toOpacity,
        double durationMs,
        bool easeOut,
        bool hideOnComplete,
        SettingsViewModel? detachVmOnComplete = null)
    {
        TopLevel? topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null || durationMs <= 0.0)
        {
            Opacity = toOpacity;
            if (hideOnComplete)
            {
                IsVisible = false;
                DetachViewModel(detachVmOnComplete);
            }

            return;
        }

        long startTimestamp = Stopwatch.GetTimestamp();

        void Step(TimeSpan frameTime)
        {
            if (_fadeGeneration != generation)
            {
                return;
            }

            double elapsedMs = Stopwatch.GetElapsedTime(startTimestamp, Stopwatch.GetTimestamp()).TotalMilliseconds;
            double t = Math.Clamp(elapsedMs / durationMs, 0.0, 1.0);
            double eased = easeOut
                ? 1.0 - Math.Pow(1.0 - t, 3.0)
                : t * t * t;

            Opacity = fromOpacity + ((toOpacity - fromOpacity) * eased);

            if (t >= 1.0)
            {
                Opacity = toOpacity;
                if (hideOnComplete)
                {
                    IsVisible = false;
                    DetachViewModel(detachVmOnComplete);
                }
            }
            else
            {
                topLevel.RequestAnimationFrame(Step);
            }
        }

        topLevel.RequestAnimationFrame(Step);
    }

    private void TryLoadBrandLogo()
    {
        if (AssetLoader.Exists(AppLogoUri))
        {
            using Stream logoStream = AssetLoader.Open(AppLogoUri);
            _aboutLogoBitmap = new Bitmap(logoStream);
            AboutLogoImage.Source = _aboutLogoBitmap;
            AboutLogoImage.IsVisible = true;
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnOverlayPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        e.Handled = true;
    }

    private void OnOverlayDoubleTapped(object? sender, TappedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            int.TryParse(tag, CultureInfo.InvariantCulture, out int index))
        {
            SetSwitchTransitionsSuppressed(true);
            _ = _viewModel.CommitTextSettingsAsync();
            _viewModel.SelectedTabIndex = index;
            ScheduleEnableSwitchTransitions();
        }
    }

    private void OnThemeClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            Enum.TryParse(tag, out AppTheme theme))
        {
            _viewModel.AppTheme = theme;
        }
    }

    private void OnTransparencyClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            Enum.TryParse(tag, out GlassTransparencyMode mode))
        {
            _viewModel.GlassTransparency = mode;
        }
    }

    private void OnAutoHideClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            double.TryParse(tag, CultureInfo.InvariantCulture, out double seconds))
        {
            _viewModel.ControlsAutoHideSeconds = seconds;
        }
    }

    private void OnWindowResizeClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            Enum.TryParse(tag, out WindowResizeBehavior behavior))
        {
            _viewModel.WindowResizeBehavior = behavior;
        }
    }

    private void OnEndActionClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            Enum.TryParse(tag, out EndOfPlaybackAction action))
        {
            _viewModel.EndOfPlaybackAction = action;
        }
    }

    private void OnBackendClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            Enum.TryParse(tag, out RenderingBackend backend))
        {
            _viewModel.RenderingBackend = backend;
        }
    }

    private void OnHwDecClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            Enum.TryParse(tag, out HardwareDecodingMode mode))
        {
            _viewModel.HardwareDecodingMode = mode;
        }
    }

    private void OnHdrClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            Enum.TryParse(tag, out HdrToneMapping toneMapping))
        {
            _viewModel.HdrToneMapping = toneMapping;
        }
    }

    private void OnSeekStepClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            int.TryParse(tag, CultureInfo.InvariantCulture, out int step))
        {
            _viewModel.SeekStepSeconds = step;
        }
    }

    private void OnMaxVolumeClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            int.TryParse(tag, CultureInfo.InvariantCulture, out int maxVol))
        {
            _viewModel.MaxVolumePercent = maxVol;
        }
    }

    private void OnSubAutoClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            Enum.TryParse(tag, out ExternalSubtitleAutoLoad mode))
        {
            _viewModel.ExternalSubtitleAutoLoad = mode;
        }
    }

    private void OnFontScaleStepClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            int.TryParse(tag, CultureInfo.InvariantCulture, out int delta))
        {
            _viewModel.StepSubtitleFontScale(delta);
        }
    }

    private void OnSubMarginStepClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            int.TryParse(tag, CultureInfo.InvariantCulture, out int delta))
        {
            _viewModel.StepSubtitleVerticalMargin(delta);
        }
    }

    private void OnTextSettingLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _ = _viewModel.CommitTextSettingsAsync();
        }
    }

    private void OnTextSettingKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel is not null)
        {
            _ = _viewModel.CommitTextSettingsAsync();
        }
    }

    private void OnRestartLaterClick(object? sender, RoutedEventArgs e)
    {
        _viewModel?.DismissRestartPrompt();
    }

    private void OnRestartNowClick(object? sender, RoutedEventArgs e)
    {
        RestartRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _ = _viewModel.CheckForUpdatesAsync();
        }
    }

    private void OnDownloadUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _ = _viewModel.DownloadAndInstallUpdateAsync();
        }
    }

    private void OnRestartToUpdateClick(object? sender, RoutedEventArgs e)
    {
        _viewModel?.ApplyUpdateAndRestart();
    }

    private void OnResetRequestClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.IsResetConfirmationVisible = true;
        }
    }

    private void OnResetCancelClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.IsResetConfirmationVisible = false;
        }
    }

    private void OnResetConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _ = _viewModel.ResetToDefaultsAsync();
        }
    }

    private void OnGitHubRepoClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            TryOpenExternalUrl(_viewModel.GitHubRepoUrl);
        }
    }

    private void OnReleaseNotesClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
        {
            TryOpenExternalUrl(_viewModel.ReleaseNotesUrl);
        }
    }

    private void OnOpenLicensesClick(object? sender, RoutedEventArgs e)
    {
        _viewModel?.OpenLicensesViewer();
    }

    private void OnCloseLicensesClick(object? sender, RoutedEventArgs e)
    {
        _viewModel?.CloseLicensesViewer();
    }

    private static void TryOpenExternalUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url)
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch failures if no default browser handler is registered.
        }
    }
}
