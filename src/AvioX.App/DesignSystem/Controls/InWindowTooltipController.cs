using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AvioX.App.DesignSystem.Controls;

/// <summary>
/// Manages a lightweight, clamped, in-window monochrome tooltip overlay for any Window,
/// replacing native Win32 ToolTip HWNDs (which cause corner artifacts and OpenGL flicker).
/// </summary>
internal sealed class InWindowTooltipController : IDisposable
{
    private readonly Window _window;
    private readonly Control _rootHost;
    private readonly Border _tooltipBorder;
    private readonly TextBlock _tooltipText;
    private readonly DispatcherTimer _timer;
    private Control? _pendingHost;
    private bool _disposed;

    public InWindowTooltipController(
        Window window,
        Control rootHost,
        Border tooltipBorder,
        TextBlock tooltipText)
    {
        _window = window;
        _rootHost = rootHost;
        _tooltipBorder = tooltipBorder;
        _tooltipText = tooltipText;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(350)
        };
        _timer.Tick += OnTimerTick;

        _window.Deactivated += OnWindowDeactivated;
        _window.PointerExited += OnRootPointerExited;
        _window.AddHandler(InputElement.PointerMovedEvent, OnRootPointerMoved, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        _window.AddHandler(InputElement.PointerPressedEvent, OnRootPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    public void Hide()
    {
        _timer.Stop();
        _pendingHost = null;
        if (_tooltipBorder.IsVisible || _tooltipBorder.Opacity > 0.0)
        {
            _tooltipBorder.Opacity = 0.0;
            _tooltipBorder.IsVisible = false;
        }

        if (_tooltipBorder.Parent is Control parentHost && parentHost.IsVisible)
        {
            parentHost.IsVisible = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Hide();
        _timer.Tick -= OnTimerTick;
        _window.Deactivated -= OnWindowDeactivated;
        _window.PointerExited -= OnRootPointerExited;
        _window.RemoveHandler(InputElement.PointerMovedEvent, OnRootPointerMoved);
        _window.RemoveHandler(InputElement.PointerPressedEvent, OnRootPointerPressed);
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        Hide();
    }

    private void OnRootPointerExited(object? sender, PointerEventArgs e)
    {
        Hide();
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Hide();
    }

    private void OnRootPointerMoved(object? sender, PointerEventArgs e)
    {
        Control? host = FindTooltipHost(e.Source as Visual);
        if (ReferenceEquals(host, _pendingHost))
        {
            return;
        }

        Hide();
        _pendingHost = host;
        if (host is not null)
        {
            _timer.Start();
        }
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        _timer.Stop();

        Control? host = _pendingHost;
        if (host is null || !host.IsVisible || !host.IsAttachedToVisualTree())
        {
            return;
        }

        string? text = AvioTooltip.GetText(host);
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _tooltipText.Text = text;
        if (_tooltipBorder.Parent is Control parentHost && !parentHost.IsVisible)
        {
            parentHost.IsVisible = true;
        }

        _tooltipBorder.IsVisible = true;
        _tooltipBorder.Measure(Size.Infinity);

        double tipWidth = _tooltipBorder.DesiredSize.Width;
        double tipHeight = _tooltipBorder.DesiredSize.Height;
        double rootWidth = _rootHost.Bounds.Width;
        double rootHeight = _rootHost.Bounds.Height;

        Point? hostTopLeft = host.TranslatePoint(new Point(0, 0), _rootHost);
        if (!hostTopLeft.HasValue)
        {
            Hide();
            return;
        }

        double anchorCenterX = hostTopLeft.Value.X + (host.Bounds.Width / 2.0);
        double left = Math.Clamp(anchorCenterX - (tipWidth / 2.0), 8.0, Math.Max(8.0, rootWidth - tipWidth - 8.0));

        // Flip below when hovering top header/titlebar controls; otherwise anchor above the hovered control.
        double desiredTop = hostTopLeft.Value.Y < 48.0
            ? hostTopLeft.Value.Y + host.Bounds.Height + 8.0
            : hostTopLeft.Value.Y - tipHeight - 8.0;
        double top = Math.Clamp(desiredTop, 8.0, Math.Max(8.0, rootHeight - tipHeight - 8.0));

        Canvas.SetLeft(_tooltipBorder, left);
        Canvas.SetTop(_tooltipBorder, top);
        _tooltipBorder.Opacity = 1.0;
    }

    private static Control? FindTooltipHost(Visual? source)
    {
        Visual? current = source;
        while (current is not null)
        {
            if (current is Control control && !string.IsNullOrWhiteSpace(AvioTooltip.GetText(control)))
            {
                return control;
            }

            current = current.GetVisualParent();
        }

        return null;
    }
}
