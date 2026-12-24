namespace AvioX.Core.Controllers;

public sealed class BoundedLruCache<TKey, TValue>
    where TKey : notnull
{
    private readonly Lock _gate = new();
    private readonly Dictionary<TKey, LinkedListNode<CacheEntry>> _map;
    private readonly LinkedList<CacheEntry> _lru = new();
    private readonly Action<TKey, TValue>? _onEvicted;

    public BoundedLruCache(int capacity, Action<TKey, TValue>? onEvicted = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
        _onEvicted = onEvicted;
        _map = new Dictionary<TKey, LinkedListNode<CacheEntry>>(capacity);
    }

    public int Capacity { get; }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _map.Count;
            }
        }
    }

    public bool TryGet(TKey key, out TValue value)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
            {
                if (node != _lru.First)
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                }

                value = node.Value.Value;
                return true;
            }
        }

        value = default!;
        return false;
    }

    public void Set(TKey key, TValue value)
    {
        List<CacheEntry>? evicted = null;

        lock (_gate)
        {
            if (_map.TryGetValue(key, out LinkedListNode<CacheEntry>? existing))
            {
                if (_onEvicted is not null)
                {
                    evicted ??= [];
                    evicted.Add(existing.Value);
                }

                existing.Value = new CacheEntry(key, value);
                if (existing != _lru.First)
                {
                    _lru.Remove(existing);
                    _lru.AddFirst(existing);
                }
            }
            else
            {
                LinkedListNode<CacheEntry> node = new(new CacheEntry(key, value));
                _lru.AddFirst(node);
                _map[key] = node;

                while (_map.Count > Capacity && _lru.Last is { } tail)
                {
                    _lru.RemoveLast();
                    _map.Remove(tail.Value.Key);
                    if (_onEvicted is not null)
                    {
                        evicted ??= [];
                        evicted.Add(tail.Value);
                    }
                }
            }
        }

        NotifyEvicted(evicted);
    }

    public bool TryFindNearest(Func<TKey, double> distanceSelector, out TKey nearestKey, out TValue nearestValue)
    {
        ArgumentNullException.ThrowIfNull(distanceSelector);

        lock (_gate)
        {
            if (_lru.First is null)
            {
                nearestKey = default!;
                nearestValue = default!;
                return false;
            }

            LinkedListNode<CacheEntry>? bestNode = null;
            double bestDistance = double.PositiveInfinity;

            for (LinkedListNode<CacheEntry>? node = _lru.First; node is not null; node = node.Next)
            {
                double distance = Math.Abs(distanceSelector(node.Value.Key));
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestNode = node;
                }
            }

            if (bestNode is not null)
            {
                nearestKey = bestNode.Value.Key;
                nearestValue = bestNode.Value.Value;
                return true;
            }
        }

        nearestKey = default!;
        nearestValue = default!;
        return false;
    }

    public void Clear()
    {
        List<CacheEntry>? evicted = null;

        lock (_gate)
        {
            if (_map.Count == 0)
            {
                return;
            }

            if (_onEvicted is not null)
            {
                evicted = new List<CacheEntry>(_map.Count);
                for (LinkedListNode<CacheEntry>? node = _lru.First; node is not null; node = node.Next)
                {
                    evicted.Add(node.Value);
                }
            }

            _map.Clear();
            _lru.Clear();
        }

        NotifyEvicted(evicted);
    }

    private void NotifyEvicted(List<CacheEntry>? evicted)
    {
        if (evicted is null || _onEvicted is null)
        {
            return;
        }

        for (int i = 0; i < evicted.Count; i++)
        {
            _onEvicted(evicted[i].Key, evicted[i].Value);
        }
    }

    private readonly record struct CacheEntry(TKey Key, TValue Value);
}
