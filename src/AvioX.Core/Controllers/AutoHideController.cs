using AvioX.Core.Models;

namespace AvioX.Core.Controllers;

public sealed class AutoHideController
{
    public const double DefaultPointerExitDelayMs = 150.0;
    public const double FullscreenTopHotZoneHeight = 90.0;
    public const double FullscreenBottomHotZoneHeight = 130.0;

    private readonly Func<DateTimeOffset> _clock;
    private DateTimeOffset _lastActivityUtc;
    private DateTimeOffset _lastCursorActivityUtc;
    private DateTimeOffset _pointerExitedUtc;
    private PlaybackState _playbackState = PlaybackState.Idle;
    private double _autoHideDelaySeconds = 2.5;
    private double _pointerExitDelayMilliseconds = DefaultPointerExitDelayMs;
    private bool _isFullscreen;
    private bool _isPointerInWindow = true;
    private bool _isPointerOverControls;
    private bool _isDraggingSlider;
    private bool _isPopupOpen;
    private bool _isDrawerOpen;
    private bool _areControlsVisible = true;
    private bool _isCursorHidden;

    public AutoHideController(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _lastActivityUtc = _clock();
        _lastCursorActivityUtc = _lastActivityUtc;
    }

    public bool AreControlsVisible => _areControlsVisible;

    public bool IsCursorHidden => _isCursorHidden;

    public double AutoHideDelaySeconds
    {
        get => _autoHideDelaySeconds;
        set
        {
            _autoHideDelaySeconds = double.IsNaN(value) || double.IsInfinity(value) || value < 0
                ? 0
                : value;
            Evaluate();
        }
    }

    public double PointerExitDelayMilliseconds
    {
        get => _pointerExitDelayMilliseconds;
        set
        {
            _pointerExitDelayMilliseconds = double.IsNaN(value) || double.IsInfinity(value) || value < 0
                ? 0
                : value;
            Evaluate();
        }
    }

    public bool IsPointerInWindow => _isPointerInWindow;

    public bool IsFullscreen
    {
        get => _isFullscreen;
        set
        {
            if (_isFullscreen == value)
            {
                return;
            }

            _isFullscreen = value;
            Evaluate();
        }
    }

    public static bool IsInFullscreenHotZone(double pointerY, double viewportHeight)
    {
        if (double.IsNaN(pointerY) || double.IsInfinity(pointerY) ||
            double.IsNaN(viewportHeight) || double.IsInfinity(viewportHeight) ||
            viewportHeight <= 0)
        {
            return false;
        }

        return pointerY <= FullscreenTopHotZoneHeight ||
               pointerY >= viewportHeight - FullscreenBottomHotZoneHeight;
    }

    public PlaybackState PlaybackState
    {
        get => _playbackState;
        set
        {
            if (_playbackState == value)
            {
                return;
            }

            PlaybackState previous = _playbackState;
            _playbackState = value;
            if (value == PlaybackState.Playing && previous != PlaybackState.Buffering)
            {
                DateTimeOffset now = _clock();
                _lastActivityUtc = now;
                _lastCursorActivityUtc = now;
            }

            Evaluate();
        }
    }

    public bool IsPointerOverControls
    {
        get => _isPointerOverControls;
        set
        {
            if (_isPointerOverControls == value)
            {
                return;
            }

            _isPointerOverControls = value;
            if (!value)
            {
                DateTimeOffset now = _clock();
                _lastActivityUtc = now;
                _lastCursorActivityUtc = now;
            }

            Evaluate();
        }
    }

    public bool IsDraggingSlider
    {
        get => _isDraggingSlider;
        set
        {
            if (_isDraggingSlider == value)
            {
                return;
            }

            _isDraggingSlider = value;
            if (!value)
            {
                DateTimeOffset now = _clock();
                _lastActivityUtc = now;
                _lastCursorActivityUtc = now;
            }

            Evaluate();
        }
    }

    public bool IsPopupOpen
    {
        get => _isPopupOpen;
        set
        {
            if (_isPopupOpen == value)
            {
                return;
            }

            _isPopupOpen = value;
            if (!value)
            {
                DateTimeOffset now = _clock();
                _lastActivityUtc = now;
                _lastCursorActivityUtc = now;
            }

            Evaluate();
        }
    }

    public bool IsDrawerOpen
    {
        get => _isDrawerOpen;
        set
        {
            if (_isDrawerOpen == value)
            {
                return;
            }

            _isDrawerOpen = value;
            if (!value)
            {
                DateTimeOffset now = _clock();
                _lastActivityUtc = now;
                _lastCursorActivityUtc = now;
            }

            Evaluate();
        }
    }

    public event EventHandler? VisibilityChanged;

    public void NotifyUserActivity()
    {
        _isPointerInWindow = true;
        DateTimeOffset now = _clock();
        _lastActivityUtc = now;
        _lastCursorActivityUtc = now;
        SetVisibility(controlsVisible: true, cursorHidden: false);
    }

    public void NotifyPointerEntered()
    {
        _isPointerInWindow = true;
        DateTimeOffset now = _clock();
        _lastActivityUtc = now;
        _lastCursorActivityUtc = now;
        SetVisibility(controlsVisible: true, cursorHidden: false);
    }

    public void NotifyPointerEntered(double pointerY, double viewportHeight)
    {
        _isPointerInWindow = true;
        DateTimeOffset now = _clock();
        _lastCursorActivityUtc = now;
        if (_isFullscreen && !_areControlsVisible && !IsInFullscreenHotZone(pointerY, viewportHeight))
        {
            SetVisibility(controlsVisible: false, cursorHidden: false);
            return;
        }

        _lastActivityUtc = now;
        SetVisibility(controlsVisible: true, cursorHidden: false);
    }

    public void NotifyPointerMoved(double pointerY, double viewportHeight)
    {
        _isPointerInWindow = true;
        DateTimeOffset now = _clock();
        _lastCursorActivityUtc = now;
        if (_isFullscreen && !_areControlsVisible && !IsInFullscreenHotZone(pointerY, viewportHeight))
        {
            SetVisibility(controlsVisible: false, cursorHidden: false);
            return;
        }

        _lastActivityUtc = now;
        SetVisibility(controlsVisible: true, cursorHidden: false);
    }

    public void NotifyPointerExited()
    {
        if (!_isPointerInWindow)
        {
            return;
        }

        _isPointerInWindow = false;
        _isPointerOverControls = false;
        _pointerExitedUtc = _clock();
        Evaluate();
    }

    public void Evaluate()
    {
        if (_playbackState == PlaybackState.Idle ||
            _isDraggingSlider ||
            _isPopupOpen ||
            _isDrawerOpen)
        {
            SetVisibility(controlsVisible: true, cursorHidden: false);
            return;
        }

        if (!_isPointerInWindow)
        {
            double exitElapsedMs = (_clock() - _pointerExitedUtc).TotalMilliseconds;
            if (exitElapsedMs >= _pointerExitDelayMilliseconds)
            {
                SetVisibility(controlsVisible: false, cursorHidden: false);
            }

            return;
        }

        bool shouldHoldVisible =
            (_playbackState != PlaybackState.Playing && _playbackState != PlaybackState.Buffering) ||
            _autoHideDelaySeconds <= 0 ||
            _isPointerOverControls;

        if (shouldHoldVisible)
        {
            SetVisibility(controlsVisible: true, cursorHidden: false);
            return;
        }

        DateTimeOffset now = _clock();
        double elapsedSeconds = (now - _lastActivityUtc).TotalSeconds;
        double cursorElapsedSeconds = (now - _lastCursorActivityUtc).TotalSeconds;

        if (_areControlsVisible)
        {
            if (elapsedSeconds >= _autoHideDelaySeconds)
            {
                SetVisibility(
                    controlsVisible: false,
                    cursorHidden: cursorElapsedSeconds >= _autoHideDelaySeconds);
            }
        }
        else
        {
            SetVisibility(
                controlsVisible: false,
                cursorHidden: cursorElapsedSeconds >= _autoHideDelaySeconds);
        }
    }

    private void SetVisibility(bool controlsVisible, bool cursorHidden)
    {
        if (_areControlsVisible == controlsVisible && _isCursorHidden == cursorHidden)
        {
            return;
        }

        _areControlsVisible = controlsVisible;
        _isCursorHidden = cursorHidden;
        VisibilityChanged?.Invoke(this, EventArgs.Empty);
    }
}
