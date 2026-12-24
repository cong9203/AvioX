namespace AvioX.Core.Controllers;

public readonly record struct HoldSpeedBoostActivation(
    bool ShouldActivate,
    double TargetSpeed,
    double PreviousSpeed);

public readonly record struct HoldSpeedBoostReleaseResult(
    bool WasBoostActive,
    bool ShouldAllowClickToPause,
    double? RestoreSpeed);

public readonly record struct HoldSpeedBoostCancelResult(
    bool WasBoostActive,
    double? RestoreSpeed);

/// <summary>
/// Pure timing and state machine for left-button Hold-to-2x playback speed boost
/// inside the video interaction safe zone.
/// </summary>
public sealed class HoldSpeedBoostController
{
    public static readonly TimeSpan HoldThreshold = TimeSpan.FromMilliseconds(300);
    public const double BoostSpeed = 2.0;
    public const double SpeedEpsilon = 0.001;

    private readonly TimeProvider _timeProvider;
    private long _pressStartTimestamp;
    private double _initialSpeed = 1.0;
    private bool _isPressActive;
    private bool _canBoost;
    private bool _boostActivated;
    private bool _suppressedByDoubleClick;

    public HoldSpeedBoostController(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool IsTrackingPress => _isPressActive;

    public bool IsBoostActive => _boostActivated;

    public double? PreviousSpeed { get; private set; }

    public void BeginPress(double currentSpeed, bool canBoost)
    {
        _pressStartTimestamp = _timeProvider.GetTimestamp();
        _initialSpeed = double.IsNaN(currentSpeed) || double.IsInfinity(currentSpeed) || currentSpeed <= 0.0
            ? 1.0
            : currentSpeed;
        _isPressActive = true;
        _boostActivated = false;
        _suppressedByDoubleClick = false;
        PreviousSpeed = null;
        _canBoost = canBoost && _initialSpeed < BoostSpeed - SpeedEpsilon;
    }

    public HoldSpeedBoostActivation EvaluateHold()
    {
        if (!_isPressActive || _boostActivated || _suppressedByDoubleClick)
        {
            return default;
        }

        if (_timeProvider.GetElapsedTime(_pressStartTimestamp) < HoldThreshold)
        {
            return default;
        }

        if (!_canBoost)
        {
            return default;
        }

        _boostActivated = true;
        PreviousSpeed = _initialSpeed;
        return new HoldSpeedBoostActivation(
            ShouldActivate: true,
            TargetSpeed: BoostSpeed,
            PreviousSpeed: _initialSpeed);
    }

    public HoldSpeedBoostReleaseResult EndPress()
    {
        if (!_isPressActive)
        {
            return new HoldSpeedBoostReleaseResult(
                WasBoostActive: false,
                ShouldAllowClickToPause: false,
                RestoreSpeed: null);
        }

        TimeSpan elapsed = _timeProvider.GetElapsedTime(_pressStartTimestamp);
        _isPressActive = false;

        if (_boostActivated)
        {
            double restore = PreviousSpeed ?? _initialSpeed;
            _boostActivated = false;
            PreviousSpeed = null;
            _canBoost = false;
            return new HoldSpeedBoostReleaseResult(
                WasBoostActive: true,
                ShouldAllowClickToPause: false,
                RestoreSpeed: restore);
        }

        _canBoost = false;
        if (_suppressedByDoubleClick || elapsed >= HoldThreshold)
        {
            return new HoldSpeedBoostReleaseResult(
                WasBoostActive: false,
                ShouldAllowClickToPause: false,
                RestoreSpeed: null);
        }

        return new HoldSpeedBoostReleaseResult(
            WasBoostActive: false,
            ShouldAllowClickToPause: true,
            RestoreSpeed: null);
    }

    public HoldSpeedBoostCancelResult Cancel()
    {
        _isPressActive = false;
        _canBoost = false;

        if (_boostActivated)
        {
            double restore = PreviousSpeed ?? _initialSpeed;
            _boostActivated = false;
            PreviousSpeed = null;
            return new HoldSpeedBoostCancelResult(WasBoostActive: true, RestoreSpeed: restore);
        }

        return new HoldSpeedBoostCancelResult(WasBoostActive: false, RestoreSpeed: null);
    }

    public HoldSpeedBoostCancelResult NotifyDoubleClick()
    {
        _suppressedByDoubleClick = true;
        return Cancel();
    }
}
