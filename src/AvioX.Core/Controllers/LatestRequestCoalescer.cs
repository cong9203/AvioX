namespace AvioX.Core.Controllers;

public sealed class LatestRequestCoalescer<TRequest> : IDisposable
{
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _signal = new(0, 1);

    private bool _hasPending;
    private TRequest _pending = default!;
    private long _epoch;
    private long _requestVersion;
    private bool _disposed;

    public long CurrentEpoch
    {
        get
        {
            lock (_gate)
            {
                return _epoch;
            }
        }
    }

    public long CurrentRequestVersion
    {
        get
        {
            lock (_gate)
            {
                return _requestVersion;
            }
        }
    }

    public long Enqueue(TRequest request)
    {
        long version;
        lock (_gate)
        {
            if (_disposed)
            {
                return _requestVersion;
            }

            _pending = request;
            _hasPending = true;
            version = ++_requestVersion;
        }

        ReleaseSignalIfAvailable();
        return version;
    }

    public long Reset()
    {
        long nextEpoch;
        lock (_gate)
        {
            _hasPending = false;
            _pending = default!;
            _requestVersion++;
            nextEpoch = ++_epoch;
        }

        ReleaseSignalIfAvailable();
        return nextEpoch;
    }

    public bool IsStale(long epoch, long requestVersion)
    {
        lock (_gate)
        {
            return _disposed || _epoch != epoch || _requestVersion != requestVersion;
        }
    }

    public bool TryTakeLatest(out TRequest request, out long epoch, out long requestVersion)
    {
        lock (_gate)
        {
            if (_disposed || !_hasPending)
            {
                request = default!;
                epoch = _epoch;
                requestVersion = _requestVersion;
                return false;
            }

            request = _pending;
            _pending = default!;
            _hasPending = false;
            epoch = _epoch;
            requestVersion = _requestVersion;
            return true;
        }
    }

    public bool WaitForSignal(int timeoutMilliseconds, CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return false;
        }

        try
        {
            return _signal.Wait(timeoutMilliseconds, cancellationToken);
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _hasPending = false;
            _pending = default!;
            _epoch++;
            _requestVersion++;
        }

        ReleaseSignalIfAvailable();
        _signal.Dispose();
    }

    private void ReleaseSignalIfAvailable()
    {
        try
        {
            if (_signal.CurrentCount == 0)
            {
                _signal.Release();
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (SemaphoreFullException)
        {
        }
    }
}
