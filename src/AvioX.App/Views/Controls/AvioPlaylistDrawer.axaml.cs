using Avalonia.Controls;
using Avalonia.Interactivity;
using AvioX.Core.Playlist;
using Material.Icons;

namespace AvioX.App.Views.Controls;

public sealed partial class AvioPlaylistDrawer : UserControl
{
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

    public void UpdateRepeatIcon(RepeatMode repeatMode)
    {
        RepeatIcon.Kind = repeatMode == RepeatMode.RepeatOne
            ? MaterialIconKind.RepeatOnce
            : MaterialIconKind.Repeat;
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
