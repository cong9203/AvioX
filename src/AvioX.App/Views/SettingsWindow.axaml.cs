using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using AvioX.App.ViewModels;
using AvioX.Core.Models;

namespace AvioX.App.Views;

public sealed partial class SettingsWindow : Window, IDisposable
{
    private static readonly Uri AppIconUri = new("avares://AvioX.App/Assets/app.ico");
    private static readonly Uri AppLogoUri = new("avares://AvioX.App/Assets/app.png");

    private readonly SettingsViewModel? _viewModel;
    private Bitmap? _aboutLogoBitmap;

    public SettingsWindow()
    {
        InitializeComponent();
        TryLoadBrandAssets();
    }

    public SettingsWindow(SettingsViewModel viewModel)
        : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CommitTextSettingsAsync().GetAwaiter().GetResult();
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        Dispose();
        base.OnClosed(e);
    }

    public void Dispose()
    {
        _aboutLogoBitmap?.Dispose();
        _aboutLogoBitmap = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void TryLoadBrandAssets()
    {
        if (AssetLoader.Exists(AppIconUri))
        {
            using Stream iconStream = AssetLoader.Open(AppIconUri);
            Icon = new WindowIcon(iconStream);
        }

        if (AssetLoader.Exists(AppLogoUri))
        {
            using Stream logoStream = AssetLoader.Open(AppLogoUri);
            _aboutLogoBitmap = new Bitmap(logoStream);
            AboutLogo.Source = _aboutLogoBitmap;
            AboutLogo.IsVisible = true;
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual sourceVisual && sourceVisual.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        BeginMoveDrag(e);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Button { Tag: string tag } &&
            int.TryParse(tag, CultureInfo.InvariantCulture, out int index))
        {
            _ = _viewModel.CommitTextSettingsAsync();
            _viewModel.SelectedTabIndex = index;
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
}
