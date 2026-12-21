using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Material.Icons;

namespace AvioX.App.Views.Controls;

public sealed partial class AvioTitleBarIsland : UserControl, IDisposable
{
    private static readonly Uri AppLogoUri = new("avares://AvioX.App/Assets/app-glyph.png");

    private Bitmap? _logoBitmap;

    public AvioTitleBarIsland()
    {
        InitializeComponent();
        TryLoadLogo();
    }

    public event EventHandler<PointerPressedEventArgs>? DragMoveRequested;
    public event EventHandler? OpenFileRequested;
    public event EventHandler? PinToggleRequested;
    public event EventHandler? PlaylistToggleRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? MinimizeRequested;
    public event EventHandler? MaximizeRestoreRequested;
    public event EventHandler? CloseRequested;

    public void UpdateMaximizeRestoreIcon(bool isMaximized)
    {
        MaximizeRestoreIcon.Kind = isMaximized
            ? MaterialIconKind.WindowRestore
            : MaterialIconKind.WindowMaximize;
    }

    public void UpdatePinIcon(bool isPinned)
    {
        PinIcon.Kind = isPinned
            ? MaterialIconKind.Pin
            : MaterialIconKind.PinOutline;
    }

    public void Dispose()
    {
        _logoBitmap?.Dispose();
        _logoBitmap = null;
    }

    private void TryLoadLogo()
    {
        if (AssetLoader.Exists(AppLogoUri))
        {
            using Stream logoStream = AssetLoader.Open(AppLogoUri);
            _logoBitmap = new Bitmap(logoStream);
            TitleBarLogoImage.Source = _logoBitmap;
            TitleBarLogoImage.IsVisible = true;
        }
    }

    private void OnIslandPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual sourceVisual && sourceVisual.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        DragMoveRequested?.Invoke(this, e);
    }

    private void OnIslandDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual sourceVisual && sourceVisual.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        MaximizeRestoreRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnOpenFileClick(object? sender, RoutedEventArgs e)
    {
        OpenFileRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnPinClick(object? sender, RoutedEventArgs e)
    {
        PinToggleRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnPlaylistClick(object? sender, RoutedEventArgs e)
    {
        PlaylistToggleRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        MinimizeRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e)
    {
        MaximizeRestoreRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
