using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

namespace AvioX.App.Services;

internal static partial class Win32WindowHelper
{
    private const int DwmwaTransitionsForceDisabled = 3;
    private const int DwmwaCloak = 13;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;

    private const int DwmwcpDoNotRound = 1;
    private const int DwmwcpRound = 2;

    private const uint WmSysCommand = 0x0112;
    public const nint ScMinimize = 0xF020;
    public const nint ScMaximize = 0xF030;
    public const nint ScRestore = 0xF120;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    /// <summary>
    /// Initializes Window.Background to the active theme's opaque surface brush before first paint
    /// while keeping Window.Opacity at 1.0, preventing Win32 white flashes on Dark mode open.
    /// </summary>
    public static void ApplyInitialThemeBackground(Window window)
    {
        ThemeVariant theme = Application.Current?.ActualThemeVariant ?? window.ActualThemeVariant;
        if (window.TryFindResource("CanvasBackgroundBrush", theme, out object? resource) &&
            resource is IBrush brush)
        {
            window.Background = brush;
        }
        else
        {
            window.Background = new SolidColorBrush(theme == ThemeVariant.Light
                ? Color.FromRgb(0xF4, 0xF4, 0xF5)
                : Color.FromRgb(0x0B, 0x0B, 0x0C));
        }
    }

    /// <summary>
    /// Applies Windows 11 DWMWA_USE_IMMERSIVE_DARK_MODE to the native HWND so the frame and initial
    /// non-client surface match the active theme without flashing white.
    /// </summary>
    public static void ApplyImmersiveDarkMode(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        IPlatformHandle? handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == nint.Zero)
        {
            return;
        }

        ThemeVariant theme = window.ActualThemeVariant;
        int useDark = theme == ThemeVariant.Light ? 0 : 1;
        try
        {
            _ = DwmSetWindowAttribute(handle.Handle, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // Ignore on platforms without dwmapi.dll.
        }
        catch (EntryPointNotFoundException)
        {
            // Ignore on legacy Windows builds without DWMWA_USE_IMMERSIVE_DARK_MODE.
        }
    }

    /// <summary>
    /// Explicitly sets Windows 11 DWMWA_WINDOW_CORNER_PREFERENCE: rounded in Normal state (or when forced),
    /// and flush square edges in Maximized or FullScreen state.
    /// </summary>
    public static void ApplyWindowCornerPreference(Window window, bool forceRounded = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        IPlatformHandle? handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == nint.Zero)
        {
            return;
        }

        bool shouldRound = forceRounded || window.WindowState == WindowState.Normal;
        int preference = shouldRound ? DwmwcpRound : DwmwcpDoNotRound;
        try
        {
            _ = DwmSetWindowAttribute(handle.Handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // Ignore on platforms without dwmapi.dll.
        }
        catch (EntryPointNotFoundException)
        {
            // Ignore on legacy Windows builds without DWMWA_WINDOW_CORNER_PREFERENCE.
        }
    }

    /// <summary>
    /// Temporarily cloaks or uncloaks the native HWND via DWMWA_CLOAK so the window stays invisible
    /// to the user before frame 1 renders or during atomic close teardown.
    /// </summary>
    public static void SetCloaked(Window window, bool cloaked)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        IPlatformHandle? handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == nint.Zero)
        {
            return;
        }

        int value = cloaked ? 1 : 0;
        try
        {
            _ = DwmSetWindowAttribute(handle.Handle, DwmwaCloak, ref value, sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // Ignore on platforms without dwmapi.dll.
        }
        catch (EntryPointNotFoundException)
        {
            // Ignore on legacy Windows builds without DWMWA_CLOAK.
        }
    }

    /// <summary>
    /// Temporarily disables or re-enables Windows DWM transitions (DWMWA_TRANSITIONS_FORCEDISABLED)
    /// so fullscreen enter/exit style and bounds changes complete without flashing an intermediate frame.
    /// </summary>
    public static void SetTransitionsDisabled(Window window, bool disabled)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
        {
            return;
        }

        IPlatformHandle? handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == nint.Zero)
        {
            return;
        }

        int forceDisabled = disabled ? 1 : 0;
        try
        {
            _ = DwmSetWindowAttribute(handle.Handle, DwmwaTransitionsForceDisabled, ref forceDisabled, sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // Ignore on platforms without dwmapi.dll.
        }
        catch (EntryPointNotFoundException)
        {
            // Ignore on legacy Windows builds.
        }
    }

    /// <summary>
    /// Ensures Windows 11 DWM minimize/maximize/restore transitions remain enabled and updates
    /// corner preference without mutating GWL_STYLE (preserving Avalonia's extended client area
    /// with zero white non-client border).
    /// </summary>
    public static void EnableNativeWindowAnimations(Window window)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess || window.WindowState == WindowState.FullScreen)
        {
            return;
        }

        SetTransitionsDisabled(window, disabled: false);
        ApplyWindowCornerPreference(window);
    }

    /// <summary>
    /// Dispatches a native WM_SYSCOMMAND (SC_MINIMIZE / SC_MAXIMIZE / SC_RESTORE) to the HWND
    /// after asserting native animation frame flags so Windows 11 DWM plays native zoom animations.
    /// </summary>
    public static bool TrySendSystemCommand(Window window, nint sysCommand)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
        {
            return false;
        }

        IPlatformHandle? handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == nint.Zero)
        {
            return false;
        }

        try
        {
            EnableNativeWindowAnimations(window);
            return PostMessage(handle.Handle, WmSysCommand, sysCommand, nint.Zero);
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }
}
