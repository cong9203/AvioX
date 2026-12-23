using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using AvioX.App.DesignSystem.Controls;
using AvioX.App.Services;

namespace AvioX.App.Views.Controls;

public sealed partial class AvioTitleBarIsland : UserControl, IDisposable
{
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
            ? AvioIconKind.Copy
            : AvioIconKind.Square;
    }

    public void UpdatePinIcon(bool isPinned)
    {
        PinIcon.Kind = isPinned
            ? AvioIconKind.PushPinFill
            : AvioIconKind.PushPin;
    }

    public void UpdatePlaylistIcon(bool isOpen)
    {
        PlaylistIcon.Kind = isOpen
            ? AvioIconKind.QueueFill
            : AvioIconKind.Queue;
    }

    public void Dispose()
    {
        TitleBarLogoImage.Source = null;
    }

    private void TryLoadLogo()
    {
        Bitmap? logoBitmap = AppBrandAssets.GetBrandLogo();
        if (logoBitmap is not null)
        {
            TitleBarLogoImage.Source = logoBitmap;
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
