using AvioX.Core.Models;

namespace AvioX.Core.Controllers;

public sealed class AutoHideController
{
    private readonly Func<DateTimeOffset> _clock;
    private DateTimeOffset _lastActivityUtc;
    private PlaybackState _playbackState = PlaybackState.Idle;
    private double _autoHideDelaySeconds = 2.5;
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

    public PlaybackState PlaybackState
    {
        get => _playbackState;
        set
        {
            if (_playbackState == value)
            {
                return;
            }

            _playbackState = value;
            if (value == PlaybackState.Playing)
            {
                _lastActivityUtc = _clock();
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
                _lastActivityUtc = _clock();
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
                _lastActivityUtc = _clock();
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
                _lastActivityUtc = _clock();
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
                _lastActivityUtc = _clock();
            }

            Evaluate();
        }
    }

    public event EventHandler? VisibilityChanged;

    public void NotifyUserActivity()
    {
        _lastActivityUtc = _clock();
        SetVisibility(controlsVisible: true, cursorHidden: false);
    }

    public void Evaluate()
    {
        bool shouldHoldVisible =
            _playbackState != PlaybackState.Playing ||
            _autoHideDelaySeconds <= 0 ||
            _isPointerOverControls ||
            _isDraggingSlider ||
            _isPopupOpen ||
            _isDrawerOpen;

        if (shouldHoldVisible)
        {
            SetVisibility(controlsVisible: true, cursorHidden: false);
            return;
        }

        double elapsedSeconds = (_clock() - _lastActivityUtc).TotalSeconds;
        if (elapsedSeconds >= _autoHideDelaySeconds)
        {
            SetVisibility(controlsVisible: false, cursorHidden: true);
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
