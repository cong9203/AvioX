using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace AvioX.App.DesignSystem.Controls;

/// <summary>
/// Lightweight, zero-reflection open animation for overlay-hosted <see cref="Popup"/> controls
/// (such as the monochrome <see cref="ComboBox"/> dropdown). Animates opacity, subtle scale, and
/// directional vertical slide anchored to the opening edge via VSync <see cref="TopLevel.RequestAnimationFrame"/>,
/// and resets cleanly on synchronous popup close without delaying teardown.
/// </summary>
public static class AvioPopupAnimation
{
    internal const double OpenDurationMs = 150.0;
    internal const double ClosedScale = 0.96;
    internal const double OpenOffsetY = 4.0;

    private static readonly ConditionalWeakTable<Popup, PopupAnimationState> s_states = new();

    public static readonly AttachedProperty<bool> AnimateOpenProperty =
        AvaloniaProperty.RegisterAttached<Popup, bool>(
            "AnimateOpen",
            typeof(AvioPopupAnimation));

    static AvioPopupAnimation()
    {
        AnimateOpenProperty.Changed.AddClassHandler<Popup>(OnAnimateOpenChanged);
    }

    public static bool GetAnimateOpen(Popup popup)
    {
        ArgumentNullException.ThrowIfNull(popup);
        return popup.GetValue(AnimateOpenProperty);
    }

    public static void SetAnimateOpen(Popup popup, bool value)
    {
        ArgumentNullException.ThrowIfNull(popup);
        popup.SetValue(AnimateOpenProperty, value);
    }

    internal static (RelativePoint Origin, double StartOffsetY) ComputeOpenGeometry(bool openedUpward)
    {
        return openedUpward
            ? (new RelativePoint(0.5, 1.0, RelativeUnit.Relative), OpenOffsetY)
            : (new RelativePoint(0.5, 0.0, RelativeUnit.Relative), -OpenOffsetY);
    }

    internal static double EvaluateCubicEaseOut(double progress)
    {
        double clamped = Math.Clamp(progress, 0.0, 1.0);
        double inverse = 1.0 - clamped;
        return 1.0 - (inverse * inverse * inverse);
    }

    private static void OnAnimateOpenChanged(Popup popup, AvaloniaPropertyChangedEventArgs e)
    {
        popup.Opened -= OnPopupOpened;
        popup.Closed -= OnPopupClosed;

        if (e.NewValue is true)
        {
            popup.Opened += OnPopupOpened;
            popup.Closed += OnPopupClosed;
        }
        else if (s_states.TryGetValue(popup, out PopupAnimationState? state))
        {
            state.Generation++;
            ResetVisual(popup.Child, state);
        }
    }

    private static void OnPopupOpened(object? sender, EventArgs e)
    {
        if (sender is not Popup popup || popup.Child is not Control child)
        {
            return;
        }

        PopupAnimationState state = s_states.GetOrCreateValue(popup);
        int generation = ++state.Generation;

        if (!ReferenceEquals(child.RenderTransform, state.TransformGroup))
        {
            child.RenderTransform = state.TransformGroup;
        }

        TopLevel? topLevel = TopLevel.GetTopLevel(child) ?? TopLevel.GetTopLevel(popup.PlacementTarget ?? popup);
        bool openedUpward = DetectOpenedUpward(popup, child, topLevel);
        (RelativePoint origin, double startOffsetY) = ComputeOpenGeometry(openedUpward);

        child.RenderTransformOrigin = origin;

        if (topLevel is null)
        {
            ResetVisual(child, state);
            return;
        }

        child.Opacity = 0.0;
        state.Scale.ScaleX = ClosedScale;
        state.Scale.ScaleY = ClosedScale;
        state.Translate.Y = startOffsetY;

        long startTimestamp = 0;

        void OnFrame(TimeSpan _)
        {
            if (state.Generation != generation || !popup.IsOpen)
            {
                return;
            }

            long now = Stopwatch.GetTimestamp();
            if (startTimestamp == 0)
            {
                startTimestamp = now;
            }

            double elapsedMs = Stopwatch.GetElapsedTime(startTimestamp, now).TotalMilliseconds;
            double progress = OpenDurationMs > 0.0 ? Math.Clamp(elapsedMs / OpenDurationMs, 0.0, 1.0) : 1.0;
            double eased = EvaluateCubicEaseOut(progress);

            child.Opacity = eased;
            double scale = ClosedScale + ((1.0 - ClosedScale) * eased);
            state.Scale.ScaleX = scale;
            state.Scale.ScaleY = scale;
            state.Translate.Y = startOffsetY * (1.0 - eased);

            if (progress < 1.0)
            {
                topLevel.RequestAnimationFrame(OnFrame);
            }
            else
            {
                ResetVisual(child, state);
            }
        }

        topLevel.RequestAnimationFrame(OnFrame);
    }

    private static void OnPopupClosed(object? sender, EventArgs e)
    {
        if (sender is not Popup popup)
        {
            return;
        }

        if (s_states.TryGetValue(popup, out PopupAnimationState? state))
        {
            state.Generation++;
            ResetVisual(popup.Child, state);
        }
    }

    private static bool DetectOpenedUpward(Popup popup, Control child, TopLevel? topLevel)
    {
        if (topLevel is null)
        {
            return false;
        }

        Visual? target = popup.PlacementTarget ?? popup;
        if (target is null)
        {
            return false;
        }

        Point? popupOrigin = child.TranslatePoint(default, topLevel);
        Point? targetOrigin = target.TranslatePoint(default, topLevel);
        return popupOrigin.HasValue && targetOrigin.HasValue && popupOrigin.Value.Y < targetOrigin.Value.Y;
    }

    private static void ResetVisual(Control? child, PopupAnimationState state)
    {
        state.Scale.ScaleX = 1.0;
        state.Scale.ScaleY = 1.0;
        state.Translate.Y = 0.0;

        if (child is not null)
        {
            child.Opacity = 1.0;
        }
    }

    private sealed class PopupAnimationState
    {
        public int Generation;
        public ScaleTransform Scale { get; } = new(1.0, 1.0);
        public TranslateTransform Translate { get; } = new(0.0, 0.0);
        public TransformGroup TransformGroup { get; }

        public PopupAnimationState()
        {
            TransformGroup = new TransformGroup();
            TransformGroup.Children.Add(Scale);
            TransformGroup.Children.Add(Translate);
        }
    }
}
