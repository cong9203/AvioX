namespace AvioX.App.Services;

/// <summary>
/// Defers startup and early IPC media-open requests until the OpenGL libmpv render context
/// has finished initializing, preventing cold-start black screens when launched from Explorer.
/// </summary>
public sealed class DeferredMediaOpener
{
    private readonly Func<bool> _isRenderHostReady;
    private readonly Action<IReadOnlyList<string>> _dispatchOpen;
    private readonly Lock _gate = new();

    private IReadOnlyList<string>? _pendingPaths;
    private bool _isReady;

    public DeferredMediaOpener(
        Func<bool> isRenderHostReady,
        Action<IReadOnlyList<string>> dispatchOpen)
    {
        ArgumentNullException.ThrowIfNull(isRenderHostReady);
        ArgumentNullException.ThrowIfNull(dispatchOpen);

        _isRenderHostReady = isRenderHostReady;
        _dispatchOpen = dispatchOpen;
    }

    public bool HasPendingPaths
    {
        get
        {
            lock (_gate)
            {
                return _pendingPaths is { Count: > 0 };
            }
        }
    }

    public void EnqueueOrOpen(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            return;
        }

        string[] snapshot = [.. paths];
        bool openImmediately;
        lock (_gate)
        {
            if (_isReady || _isRenderHostReady())
            {
                _isReady = true;
                _pendingPaths = null;
                openImmediately = true;
            }
            else
            {
                _pendingPaths = snapshot;
                openImmediately = false;
            }
        }

        if (openImmediately)
        {
            _dispatchOpen(snapshot);
        }
    }

    public void MarkReady()
    {
        IReadOnlyList<string>? pending;
        lock (_gate)
        {
            _isReady = true;
            pending = _pendingPaths;
            _pendingPaths = null;
        }

        if (pending is { Count: > 0 })
        {
            _dispatchOpen(pending);
        }
    }
}
