using AvioX.Core.Models;

namespace AvioX.Core.Abstractions;

public interface IPlaylistService
{
    IReadOnlyList<PlaylistItem> Items { get; }
    int CurrentIndex { get; }
    PlaylistItem? CurrentItem { get; }

    event EventHandler? PlaylistChanged;

    Task LoadFromSourceAsync(IMediaSource source, bool autoLoadFolder, CancellationToken cancellationToken = default);
    Task<PlaylistItem?> MoveNextAsync(CancellationToken cancellationToken = default);
    Task<PlaylistItem?> MovePreviousAsync(CancellationToken cancellationToken = default);
    Task<PlaylistItem?> SelectIndexAsync(int index, CancellationToken cancellationToken = default);
    void Clear();
}
