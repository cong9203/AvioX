using Avalonia;
using Avalonia.Controls;

namespace AvioX.App.DesignSystem.Controls;

/// <summary>
/// Attached scroll-isolation behavior for overlay-hosted popups (such as <see cref="ComboBox"/> dropdowns).
/// Stops <see cref="Control.RequestBringIntoViewEvent"/> from bubbling out of an overlay popup's logical tree
/// into ancestor <see cref="ScrollViewer"/> instances after the popup's own internal <see cref="ScrollViewer"/>
/// has already had a chance to handle it.
/// </summary>
public static class AvioScrollIsolation
{
    public static readonly AttachedProperty<bool> IsolateBringIntoViewProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>(
            "IsolateBringIntoView",
            typeof(AvioScrollIsolation));

    static AvioScrollIsolation()
    {
        IsolateBringIntoViewProperty.Changed.AddClassHandler<Control>(OnIsolateBringIntoViewChanged);
    }

    public static bool GetIsolateBringIntoView(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(IsolateBringIntoViewProperty);
    }

    public static void SetIsolateBringIntoView(Control control, bool value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(IsolateBringIntoViewProperty, value);
    }

    private static void OnIsolateBringIntoViewChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        control.RemoveHandler(Control.RequestBringIntoViewEvent, OnRequestBringIntoView);

        if (e.NewValue is true)
        {
            control.AddHandler(Control.RequestBringIntoViewEvent, OnRequestBringIntoView);
        }
    }

    private static void OnRequestBringIntoView(object? sender, RequestBringIntoViewEventArgs e)
    {
        e.Handled = true;
    }
}
