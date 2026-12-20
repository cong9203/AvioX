using AvioX.Core.Abstractions;
using AvioX.Core.Models;

namespace AvioX.Core.Playlist;

public sealed class PlaylistController : IPlaylistService
{
    private readonly IMediaDirectoryScanner _directoryScanner;
    private readonly Random _random;
    private readonly List<PlaylistItem> _items = [];
    private readonly List<int> _shuffleOrder = [];

    private int _currentIndex = -1;
    private int _shuffleCursor = -1;
    private RepeatMode _repeatMode = RepeatMode.Off;
    private bool _isShuffleEnabled;

    public PlaylistController(IMediaDirectoryScanner? directoryScanner = null, Random? random = null)
    {
        _directoryScanner = directoryScanner ?? new FileSystemMediaDirectoryScanner();
        _random = random ?? Random.Shared;
    }

    public IReadOnlyList<PlaylistItem> Items => _items;

    public int CurrentIndex => _currentIndex;

    public PlaylistItem? CurrentItem =>
        _currentIndex >= 0 && _currentIndex < _items.Count
            ? _items[_currentIndex]
            : null;

    public RepeatMode RepeatMode => _repeatMode;

    public bool IsShuffleEnabled => _isShuffleEnabled;

    public bool HasNext
    {
        get
        {
            if (_items.Count == 0)
            {
                return false;
            }

            if (_repeatMode == RepeatMode.RepeatAll)
            {
                return _items.Count > 1;
            }

            if (_isShuffleEnabled)
            {
                return _shuffleCursor >= 0 && _shuffleCursor + 1 < _shuffleOrder.Count;
            }

            return _currentIndex >= 0 && _currentIndex + 1 < _items.Count;
        }
    }

    public bool HasPrevious
    {
        get
        {
            if (_items.Count == 0)
            {
                return false;
            }

            if (_repeatMode == RepeatMode.RepeatAll)
            {
                return _items.Count > 1;
            }

            if (_isShuffleEnabled)
            {
                return _shuffleCursor > 0;
            }

            return _currentIndex > 0;
        }
    }

    public event EventHandler? PlaylistChanged;

    public PlaylistItem? LoadFromFile(string filePath, bool autoLoadFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        LocalFileSource target = new(filePath);
        if (!autoLoadFolder)
        {
            return SetItems([target], activeIndex: 0);
        }

        IReadOnlyList<string> siblingPaths = _directoryScanner.GetSiblingVideoFiles(target.FilePath);
        List<IMediaSource> sources = new(Math.Max(1, siblingPaths.Count));
        HashSet<string> seenKeys = new(StringComparer.OrdinalIgnoreCase);

        foreach (string path in siblingPaths)
        {
            LocalFileSource candidate = new(path);
            if (seenKeys.Add(candidate.SourceKey))
            {
                sources.Add(candidate);
            }
        }

        if (seenKeys.Add(target.SourceKey))
        {
            sources.Add(target);
        }

        sources.Sort(static (a, b) => NaturalStringComparer.Instance.Compare(a.DisplayName, b.DisplayName));

        int activeIndex = 0;
        for (int i = 0; i < sources.Count; i++)
        {
            if (string.Equals(sources[i].SourceKey, target.SourceKey, StringComparison.OrdinalIgnoreCase))
            {
                activeIndex = i;
                break;
            }
        }

        return SetItems(sources, activeIndex);
    }

    public PlaylistItem? SetItems(IEnumerable<IMediaSource> sources, int activeIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(sources);

        _items.Clear();
        HashSet<string> seenKeys = new(StringComparer.OrdinalIgnoreCase);

        foreach (IMediaSource source in sources)
        {
            if (source is not null && seenKeys.Add(source.SourceKey))
            {
                _items.Add(new PlaylistItem(source, source.DisplayName));
            }
        }

        if (_items.Count == 0)
        {
            _currentIndex = -1;
            _shuffleOrder.Clear();
            _shuffleCursor = -1;
            PlaylistChanged?.Invoke(this, EventArgs.Empty);
            return null;
        }

        _currentIndex = Math.Clamp(activeIndex, 0, _items.Count - 1);
        RebuildShuffleOrder(anchorCurrent: true);
        PlaylistChanged?.Invoke(this, EventArgs.Empty);
        return CurrentItem;
    }

    public int AddItems(IEnumerable<IMediaSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        HashSet<string> existingKeys = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _items.Count; i++)
        {
            existingKeys.Add(_items[i].Source.SourceKey);
        }

        int added = 0;
        foreach (IMediaSource source in sources)
        {
            if (source is not null && existingKeys.Add(source.SourceKey))
            {
                _items.Add(new PlaylistItem(source, source.DisplayName));
                added++;
            }
        }

        if (added == 0)
        {
            return 0;
        }

        if (_currentIndex < 0 && _items.Count > 0)
        {
            _currentIndex = 0;
        }

        RebuildShuffleOrder(anchorCurrent: true);
        PlaylistChanged?.Invoke(this, EventArgs.Empty);
        return added;
    }

    public void RemoveAt(int index)
    {
        if (index < 0 || index >= _items.Count)
        {
            return;
        }

        _items.RemoveAt(index);

        if (_items.Count == 0)
        {
            _currentIndex = -1;
            _shuffleOrder.Clear();
            _shuffleCursor = -1;
        }
        else if (index < _currentIndex)
        {
            _currentIndex--;
            RebuildShuffleOrder(anchorCurrent: true);
        }
        else if (index == _currentIndex)
        {
            _currentIndex = Math.Min(_currentIndex, _items.Count - 1);
            RebuildShuffleOrder(anchorCurrent: true);
        }
        else
        {
            RebuildShuffleOrder(anchorCurrent: true);
        }

        PlaylistChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        if (_items.Count == 0 && _currentIndex == -1)
        {
            return;
        }

        _items.Clear();
        _shuffleOrder.Clear();
        _currentIndex = -1;
        _shuffleCursor = -1;
        PlaylistChanged?.Invoke(this, EventArgs.Empty);
    }

    public PlaylistItem? SelectIndex(int index)
    {
        if (index < 0 || index >= _items.Count)
        {
            return null;
        }

        _currentIndex = index;
        SyncShuffleCursorToCurrent();
        PlaylistChanged?.Invoke(this, EventArgs.Empty);
        return CurrentItem;
    }

    public PlaylistItem? MoveNext(bool isAutoAdvance = false)
    {
        if (_items.Count == 0)
        {
            return null;
        }

        if (isAutoAdvance && _repeatMode == RepeatMode.RepeatOne && CurrentItem is not null)
        {
            return CurrentItem;
        }

        if (_isShuffleEnabled)
        {
            if (_shuffleOrder.Count != _items.Count)
            {
                RebuildShuffleOrder(anchorCurrent: true);
            }

            if (_shuffleCursor + 1 < _shuffleOrder.Count)
            {
                _shuffleCursor++;
                _currentIndex = _shuffleOrder[_shuffleCursor];
                PlaylistChanged?.Invoke(this, EventArgs.Empty);
                return CurrentItem;
            }

            if (_repeatMode == RepeatMode.RepeatAll)
            {
                RebuildShuffleOrder(anchorCurrent: false);
                _shuffleCursor = 0;
                _currentIndex = _shuffleOrder[0];
                PlaylistChanged?.Invoke(this, EventArgs.Empty);
                return CurrentItem;
            }

            return null;
        }

        if (_currentIndex + 1 < _items.Count)
        {
            _currentIndex++;
            PlaylistChanged?.Invoke(this, EventArgs.Empty);
            return CurrentItem;
        }

        if (_repeatMode == RepeatMode.RepeatAll)
        {
            _currentIndex = 0;
            PlaylistChanged?.Invoke(this, EventArgs.Empty);
            return CurrentItem;
        }

        return null;
    }

    public PlaylistItem? MovePrevious()
    {
        if (_items.Count == 0)
        {
            return null;
        }

        if (_isShuffleEnabled)
        {
            if (_shuffleOrder.Count != _items.Count)
            {
                RebuildShuffleOrder(anchorCurrent: true);
            }

            if (_shuffleCursor > 0)
            {
                _shuffleCursor--;
                _currentIndex = _shuffleOrder[_shuffleCursor];
                PlaylistChanged?.Invoke(this, EventArgs.Empty);
                return CurrentItem;
            }

            if (_repeatMode == RepeatMode.RepeatAll)
            {
                _shuffleCursor = _shuffleOrder.Count - 1;
                _currentIndex = _shuffleOrder[_shuffleCursor];
                PlaylistChanged?.Invoke(this, EventArgs.Empty);
                return CurrentItem;
            }

            return null;
        }

        if (_currentIndex > 0)
        {
            _currentIndex--;
            PlaylistChanged?.Invoke(this, EventArgs.Empty);
            return CurrentItem;
        }

        if (_repeatMode == RepeatMode.RepeatAll)
        {
            _currentIndex = _items.Count - 1;
            PlaylistChanged?.Invoke(this, EventArgs.Empty);
            return CurrentItem;
        }

        return null;
    }

    public void ToggleShuffle()
    {
        _isShuffleEnabled = !_isShuffleEnabled;
        if (_isShuffleEnabled)
        {
            RebuildShuffleOrder(anchorCurrent: true);
        }
        else
        {
            _shuffleOrder.Clear();
            _shuffleCursor = -1;
        }

        PlaylistChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CycleRepeatMode()
    {
        _repeatMode = _repeatMode switch
        {
            RepeatMode.Off => RepeatMode.RepeatAll,
            RepeatMode.RepeatAll => RepeatMode.RepeatOne,
            _ => RepeatMode.Off
        };

        PlaylistChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildShuffleOrder(bool anchorCurrent)
    {
        _shuffleOrder.Clear();
        if (!_isShuffleEnabled || _items.Count == 0)
        {
            _shuffleCursor = -1;
            return;
        }

        List<int> pool = new(_items.Count);
        for (int i = 0; i < _items.Count; i++)
        {
            if (anchorCurrent && i == _currentIndex)
            {
                continue;
            }

            pool.Add(i);
        }

        // Fisher-Yates shuffle
        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }

        if (anchorCurrent && _currentIndex >= 0 && _currentIndex < _items.Count)
        {
            _shuffleOrder.Add(_currentIndex);
            _shuffleOrder.AddRange(pool);
            _shuffleCursor = 0;
        }
        else
        {
            _shuffleOrder.AddRange(pool);
            _shuffleCursor = 0;
        }
    }

    private void SyncShuffleCursorToCurrent()
    {
        if (!_isShuffleEnabled)
        {
            return;
        }

        int existingIdx = _shuffleOrder.IndexOf(_currentIndex);
        if (existingIdx >= 0)
        {
            _shuffleCursor = existingIdx;
        }
        else
        {
            RebuildShuffleOrder(anchorCurrent: true);
        }
    }
}
