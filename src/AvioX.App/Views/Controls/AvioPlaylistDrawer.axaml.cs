using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvioX.App.DesignSystem.Controls;
using AvioX.Core.Playlist;

namespace AvioX.App.Views.Controls;

public sealed partial class AvioPlaylistDrawer : UserControl
{
    private static readonly BitmapCache AnimationBitmapCache = new();

    public AvioPlaylistDrawer()
    {
        InitializeComponent();
    }

    public event EventHandler? CloseRequested;
    public event EventHandler? ShuffleToggleRequested;
    public event EventHandler? RepeatCycleRequested;
    public event EventHandler? AddFilesRequested;
    public event EventHandler? ClearRequested;
    public event EventHandler<int>? ItemSelected;
    public event EventHandler<int>? ItemRemoveRequested;

    public void UpdateShuffleIcon(bool isShuffleEnabled)
    {
        ShuffleIcon.Kind = isShuffleEnabled
            ? AvioIconKind.ShuffleFill
            : AvioIconKind.Shuffle;
    }

    public void UpdateRepeatIcon(RepeatMode repeatMode)
    {
        RepeatIcon.Kind = repeatMode switch
        {
            RepeatMode.RepeatOne => AvioIconKind.RepeatOnceFill,
            RepeatMode.RepeatAll => AvioIconKind.RepeatFill,
            _ => AvioIconKind.Repeat
        };
    }

    public void SetAnimationCacheEnabled(bool enabled)
    {
        DrawerContentGrid.CacheMode = enabled ? AnimationBitmapCache : null;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnShuffleClick(object? sender, RoutedEventArgs e)
    {
        ShuffleToggleRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnRepeatClick(object? sender, RoutedEventArgs e)
    {
        RepeatCycleRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnAddFilesClick(object? sender, RoutedEventArgs e)
    {
        AddFilesRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnClearClick(object? sender, RoutedEventArgs e)
    {
        ClearRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnItemClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index })
        {
            ItemSelected?.Invoke(this, index);
        }
    }

    private void OnItemRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index })
        {
            ItemRemoveRequested?.Invoke(this, index);
        }
    }
}
