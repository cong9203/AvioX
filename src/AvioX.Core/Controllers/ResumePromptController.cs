using System.Globalization;
using AvioX.Core.Models;
using AvioX.Core.Storage;

namespace AvioX.Core.Controllers;

public enum ResumeLoadAction
{
    StartFromBeginning = 0,
    PromptUser = 1,
    AutoSeek = 2
}

public readonly record struct ResumeLoadDecision(ResumeLoadAction Action, TimeSpan? TargetPosition)
{
    public static ResumeLoadDecision StartFromBeginning { get; } = new(ResumeLoadAction.StartFromBeginning, null);

    public static ResumeLoadDecision PromptUser(TimeSpan position) => new(ResumeLoadAction.PromptUser, position);

    public static ResumeLoadDecision AutoSeek(TimeSpan position) => new(ResumeLoadAction.AutoSeek, position);
}

public sealed class ResumePromptController
{
    public static readonly TimeSpan DefaultAutoHideDuration = TimeSpan.FromSeconds(7);

    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _autoHideDuration;
    private DateTimeOffset _countdownStartedUtc;
    private TimeSpan _remainingDuration;
    private TimeSpan? _targetPosition;
    private bool _isVisible;
    private bool _isPointerHovered;

    public ResumePromptController(TimeProvider? timeProvider = null, TimeSpan? autoHideDuration = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _autoHideDuration = autoHideDuration is { } d && d > TimeSpan.Zero
            ? d
            : DefaultAutoHideDuration;
    }

    public bool IsVisible => _isVisible;

    public bool IsPointerHovered => _isPointerHovered;

    public TimeSpan? TargetPosition => _targetPosition;

    public string FormattedTargetTime => _targetPosition.HasValue
        ? FormatResumeTimestamp(_targetPosition.Value)
        : "00:00";

    public string PromptMessage => _targetPosition.HasValue
        ? $"Resume from {FormattedTargetTime}?"
        : string.Empty;

    public TimeSpan RemainingDuration
    {
        get
        {
            if (!_isVisible)
            {
                return TimeSpan.Zero;
            }

            if (_isPointerHovered)
            {
                return _remainingDuration;
            }

            TimeSpan elapsed = _timeProvider.GetUtcNow() - _countdownStartedUtc;
            TimeSpan remaining = _remainingDuration - (elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero);
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    public event EventHandler? StateChanged;

    public ResumeLoadDecision EvaluateOnMediaLoad(
        ResumePlaybackMode mode,
        TimeSpan? savedPosition,
        TimeSpan duration,
        bool respectResume = true)
    {
        Dismiss();

        if (!respectResume ||
            mode == ResumePlaybackMode.Off ||
            !savedPosition.HasValue ||
            !JsonPlaybackResumeStore.ShouldPersistPosition(savedPosition.Value, duration))
        {
            return ResumeLoadDecision.StartFromBeginning;
        }

        TimeSpan position = savedPosition.Value;
        if (mode == ResumePlaybackMode.Auto)
        {
            return ResumeLoadDecision.AutoSeek(position);
        }

        _targetPosition = position;
        _isVisible = true;
        _isPointerHovered = false;
        _remainingDuration = _autoHideDuration;
        _countdownStartedUtc = _timeProvider.GetUtcNow();
        StateChanged?.Invoke(this, EventArgs.Empty);
        return ResumeLoadDecision.PromptUser(position);
    }

    public TimeSpan? AcceptResume()
    {
        if (!_isVisible || !_targetPosition.HasValue)
        {
            return null;
        }

        TimeSpan target = _targetPosition.Value;
        ClearStateAndNotify();
        return target;
    }

    public void Dismiss()
    {
        if (!_isVisible && !_targetPosition.HasValue)
        {
            return;
        }

        ClearStateAndNotify();
    }

    public void NotifyManualSeek() => Dismiss();

    public void NotifyMediaChanged() => Dismiss();

    public void SetPointerHovered(bool isHovered)
    {
        if (!_isVisible || _isPointerHovered == isHovered)
        {
            _isPointerHovered = _isVisible && isHovered;
            return;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (isHovered)
        {
            TimeSpan elapsed = now - _countdownStartedUtc;
            if (elapsed > TimeSpan.Zero)
            {
                _remainingDuration = _remainingDuration > elapsed
                    ? _remainingDuration - elapsed
                    : TimeSpan.Zero;
            }

            _isPointerHovered = true;
        }
        else
        {
            _isPointerHovered = false;
            _countdownStartedUtc = now;
        }
    }

    public bool Tick()
    {
        if (!_isVisible || _isPointerHovered)
        {
            return false;
        }

        TimeSpan elapsed = _timeProvider.GetUtcNow() - _countdownStartedUtc;
        if (elapsed >= _remainingDuration)
        {
            ClearStateAndNotify();
            return true;
        }

        return false;
    }

    public static string FormatResumeTimestamp(TimeSpan position)
    {
        if (position < TimeSpan.Zero)
        {
            position = TimeSpan.Zero;
        }

        int totalSeconds = (int)Math.Floor(position.TotalSeconds);
        int hours = totalSeconds / 3600;
        int minutes = (totalSeconds % 3600) / 60;
        int seconds = totalSeconds % 60;

        if (hours > 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{hours}:{minutes:D2}:{seconds:D2}");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{minutes:D2}:{seconds:D2}");
    }

    private void ClearStateAndNotify()
    {
        _isVisible = false;
        _isPointerHovered = false;
        _targetPosition = null;
        _remainingDuration = TimeSpan.Zero;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
