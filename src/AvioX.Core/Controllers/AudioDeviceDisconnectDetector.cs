namespace AvioX.Core.Controllers;

/// <summary>
/// Tracks the active audio render endpoint and determines when an endpoint disconnect/removal
/// should trigger Smart Auto-Pause without causing spurious pauses when plugging in a new device
/// or switching between two active output devices.
/// </summary>
public sealed class AudioDeviceDisconnectDetector
{
    public static readonly TimeSpan DefaultCorrelationWindow = TimeSpan.FromSeconds(2);

    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _correlationWindow;
    private readonly Lock _gate = new();

    private string? _activeRenderDeviceId;
    private string? _recentlyReplacedDeviceId;
    private DateTimeOffset _recentlyReplacedAtUtc = DateTimeOffset.MinValue;

    public AudioDeviceDisconnectDetector(
        TimeProvider? timeProvider = null,
        TimeSpan? correlationWindow = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _correlationWindow = correlationWindow is { } w && w > TimeSpan.Zero
            ? w
            : DefaultCorrelationWindow;
    }

    public string? ActiveRenderDeviceId
    {
        get
        {
            lock (_gate)
            {
                return _activeRenderDeviceId;
            }
        }
    }

    public void InitializeActiveDevice(string? deviceId)
    {
        lock (_gate)
        {
            _activeRenderDeviceId = NormalizeId(deviceId);
            _recentlyReplacedDeviceId = null;
            _recentlyReplacedAtUtc = DateTimeOffset.MinValue;
        }
    }

    /// <summary>
    /// Processes an <c>IMMNotificationClient::OnDeviceStateChanged</c> notification.
    /// Returns <see langword="true"/> when the active render endpoint transitioned to a non-active state.
    /// </summary>
    public bool OnDeviceStateChanged(string? deviceId, bool isActive)
    {
        if (isActive)
        {
            return false;
        }

        return HandleDeviceLost(deviceId);
    }

    /// <summary>
    /// Processes an <c>IMMNotificationClient::OnDeviceRemoved</c> notification.
    /// Returns <see langword="true"/> when the active render endpoint was removed.
    /// </summary>
    public bool OnDeviceRemoved(string? deviceId)
    {
        return HandleDeviceLost(deviceId);
    }

    /// <summary>
    /// Processes an <c>IMMNotificationClient::OnDefaultDeviceChanged</c> notification.
    /// Never pauses when a new active device takes over as default; pauses immediately only when
    /// no default render endpoint remains (<paramref name="newDefaultDeviceId"/> is null/empty).
    /// </summary>
    public bool OnDefaultDeviceChanged(bool isRender, bool isRelevantRole, string? newDefaultDeviceId)
    {
        if (!isRender || !isRelevantRole)
        {
            return false;
        }

        string? normalizedNewId = NormalizeId(newDefaultDeviceId);

        lock (_gate)
        {
            if (normalizedNewId is null)
            {
                bool hadActive = _activeRenderDeviceId is not null;
                _activeRenderDeviceId = null;
                _recentlyReplacedDeviceId = null;
                _recentlyReplacedAtUtc = DateTimeOffset.MinValue;
                return hadActive;
            }

            if (string.Equals(_activeRenderDeviceId, normalizedNewId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (_activeRenderDeviceId is not null)
            {
                _recentlyReplacedDeviceId = _activeRenderDeviceId;
                _recentlyReplacedAtUtc = _timeProvider.GetUtcNow();
            }

            _activeRenderDeviceId = normalizedNewId;
            return false;
        }
    }

    private bool HandleDeviceLost(string? deviceId)
    {
        string? normalizedId = NormalizeId(deviceId);
        if (normalizedId is null)
        {
            return false;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        lock (_gate)
        {
            if (_activeRenderDeviceId is not null &&
                string.Equals(_activeRenderDeviceId, normalizedId, StringComparison.OrdinalIgnoreCase))
            {
                _activeRenderDeviceId = null;
                _recentlyReplacedDeviceId = null;
                _recentlyReplacedAtUtc = DateTimeOffset.MinValue;
                return true;
            }

            if (_recentlyReplacedDeviceId is not null &&
                string.Equals(_recentlyReplacedDeviceId, normalizedId, StringComparison.OrdinalIgnoreCase) &&
                (now - _recentlyReplacedAtUtc) <= _correlationWindow)
            {
                _recentlyReplacedDeviceId = null;
                _recentlyReplacedAtUtc = DateTimeOffset.MinValue;
                return true;
            }

            return false;
        }
    }

    private static string? NormalizeId(string? deviceId)
    {
        return string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim();
    }
}
