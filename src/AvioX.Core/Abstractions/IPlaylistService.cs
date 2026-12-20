using AvioX.Core.Models;
using AvioX.Core.Playlist;

namespace AvioX.Core.Abstractions;

public interface IPlaylistService
{
    IReadOnlyList<PlaylistItem> Items { get; }
    int CurrentIndex { get; }
    PlaylistItem? CurrentItem { get; }
    RepeatMode RepeatMode { get; }
    bool IsShuffleEnabled { get; }
    bool HasNext { get; }
    bool HasPrevious { get; }

    event EventHandler? PlaylistChanged;

    PlaylistItem? LoadFromFile(string filePath, bool autoLoadFolder);
    PlaylistItem? SetItems(IEnumerable<IMediaSource> sources, int activeIndex = 0);
    int AddItems(IEnumerable<IMediaSource> sources);
    void RemoveAt(int index);
    void Clear();
    PlaylistItem? SelectIndex(int index);
    PlaylistItem? MoveNext(bool isAutoAdvance = false);
    PlaylistItem? MovePrevious();
    void ToggleShuffle();
    void CycleRepeatMode();
}
