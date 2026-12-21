using Avalonia;

namespace AvioX.App.DesignSystem.Controls;

/// <summary>
/// Attached tooltip text rendered by MainWindow's in-window monochrome tooltip overlay
/// (avoiding native Win32 ToolTip HWNDs that flicker over OpenGL or overflow window bounds).
/// </summary>
public sealed class AvioTooltip : AvaloniaObject
{
    public static readonly AttachedProperty<string?> TextProperty =
        AvaloniaProperty.RegisterAttached<AvioTooltip, AvaloniaObject, string?>("Text");

    public static string? GetText(AvaloniaObject element)
    {
        return element.GetValue(TextProperty);
    }

    public static void SetText(AvaloniaObject element, string? value)
    {
        element.SetValue(TextProperty, value);
    }
}
