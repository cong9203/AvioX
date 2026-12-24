using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using AvioX.App.DesignSystem.Controls;
using AvioX.Core.Abstractions;
using Microsoft.Win32;

namespace AvioX.App.Services;

/// <summary>
/// Windows 11 Taskbar Thumbnail Toolbar (<c>ITaskbarList3</c>) integration providing monochrome
/// Previous, Play/Pause, and Next hover-preview buttons rendered from official Phosphor Fill SVG paths
/// with HiDPI scaling and leak-free native <c>HICON</c> lifetime management.
/// </summary>
public sealed unsafe partial class WindowsTaskbarToolbarService : IDisposable
{
    internal const uint PreviousButtonId = 1001;
    internal const uint PlayPauseButtonId = 1002;
    internal const uint NextButtonId = 1003;

    private const uint ClsCtxInprocServer = 0x1;
    private const uint WmCommand = 0x0111;
    private const uint WmSettingChange = 0x001A;
    private const uint WmDpiChanged = 0x02E0;
    private const uint MsgfltAllow = 1;
    private const ushort ThbnClicked = 0x1800;

    private const uint ThbIcon = 0x2;
    private const uint ThbTooltip = 0x4;
    private const uint ThbFlags = 0x8;
    private const uint ThbfEnabled = 0x0;
    private const uint ThbfDisabled = 0x1;

    private const int SmCxSmIcon = 49;
    private const int SmCySmIcon = 50;
    private const uint DibRgbColors = 0;

    // Verified against Windows SDK 10.0.26100.0 (shobjidl_core.h)
    private static readonly Guid ClsidTaskbarList = new("56fdf344-fd6d-11d0-958a-006097c9a090");
    private static readonly Guid IidITaskbarList3 = new("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf");

    private static readonly Color DarkTaskbarGlyphColor = Color.FromRgb(0xFF, 0xFF, 0xFF);
    private static readonly Color LightTaskbarGlyphColor = Color.FromRgb(0x18, 0x18, 0x1B);

    private readonly uint _taskbarButtonCreatedMsg;
    private Window? _attachedWindow;
    private nint _hwnd;
    private nint _taskbarList3;
    private bool _buttonsAdded;
    private bool _disposed;

    private nint _prevIcon;
    private nint _playIcon;
    private nint _pauseIcon;
    private nint _nextIcon;
    private int _iconWidth;
    private int _iconHeight;
    private bool _isLightTaskbar;

    private SystemMediaTransportState _latestState = SystemMediaTransportState.Inactive;
    private SystemMediaTransportState? _appliedState;

    public WindowsTaskbarToolbarService()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                _taskbarButtonCreatedMsg = RegisterWindowMessage("TaskbarButtonCreated");
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                _taskbarButtonCreatedMsg = 0;
            }
        }
    }

    public event EventHandler<SystemMediaCommand>? CommandReceived;

    internal static int ThumbButtonStructSize => sizeof(ThumbButton);

    [StructLayout(LayoutKind.Sequential, Pack = 8, CharSet = CharSet.Unicode)]
    internal struct ThumbButton
    {
        public uint DwMask;
        public uint IId;
        public uint IBitmap;
        public nint HIcon;
        public fixed char SzTip[260];
        public uint DwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int FIcon;
        public uint XHotspot;
        public uint YHotspot;
        public nint HbmMask;
        public nint HbmColor;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        Guid* rclsid,
        nint pUnkOuter,
        uint dwClsContext,
        Guid* riid,
        out nint ppv);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string lpString);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeWindowMessageFilterEx(nint hWnd, uint message, uint action, nint pChangeFilterStruct);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetricsForDpi(int nIndex, uint dpi);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint CreateIconIndirect(IconInfo* pIconInfo);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint hIcon);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(
        nint hdc,
        BitmapInfoHeader* pbmi,
        uint usage,
        out nint ppvBits,
        nint hSection,
        uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, nint lpBits);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint ho);

    public void HookWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!OperatingSystem.IsWindows() || _disposed || _attachedWindow is not null)
        {
            return;
        }

        _attachedWindow = window;
        Win32Properties.AddWndProcHookCallback(window, OnWndProc);
    }

    public void InitializeForWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!OperatingSystem.IsWindows() || _disposed)
        {
            return;
        }

        if (_attachedWindow is null)
        {
            HookWindow(window);
        }

        IPlatformHandle? handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == nint.Zero)
        {
            return;
        }

        _hwnd = handle.Handle;

        if (_taskbarButtonCreatedMsg != 0)
        {
            try
            {
                _ = ChangeWindowMessageFilterEx(_hwnd, _taskbarButtonCreatedMsg, MsgfltAllow, nint.Zero);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // Ignore if unavailable.
            }
        }

        EnsureButtonsAdded();
    }

    public void UpdateState(SystemMediaTransportState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _latestState = state;

        if (!OperatingSystem.IsWindows() || _disposed || !_buttonsAdded || _taskbarList3 == nint.Zero || _hwnd == nint.Zero)
        {
            return;
        }

        if (_appliedState is not null &&
            _appliedState.IsActive == state.IsActive &&
            _appliedState.IsPlaying == state.IsPlaying &&
            _appliedState.CanPrevious == state.CanPrevious &&
            _appliedState.CanNext == state.CanNext)
        {
            return;
        }

        PushButtons(add: false, state);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_attachedWindow is not null)
        {
            Win32Properties.RemoveWndProcHookCallback(_attachedWindow, OnWndProc);
            _attachedWindow = null;
        }

        ComRelease(ref _taskbarList3);
        DestroyIconSet(_prevIcon, _playIcon, _pauseIcon, _nextIcon);
        _prevIcon = nint.Zero;
        _playIcon = nint.Zero;
        _pauseIcon = nint.Zero;
        _nextIcon = nint.Zero;
        _hwnd = nint.Zero;
        _buttonsAdded = false;
        _appliedState = null;
    }

    private nint OnWndProc(nint hWnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_disposed)
        {
            return nint.Zero;
        }

        if (_taskbarButtonCreatedMsg != 0 && msg == _taskbarButtonCreatedMsg)
        {
            _hwnd = hWnd;
            _buttonsAdded = false;
            _appliedState = null;
            EnsureButtonsAdded();
            return nint.Zero;
        }

        if (msg == WmCommand)
        {
            ushort notificationCode = (ushort)(((nuint)wParam >> 16) & 0xFFFF);
            if (notificationCode == ThbnClicked)
            {
                uint buttonId = (uint)((nuint)wParam & 0xFFFF);
                SystemMediaCommand? command = buttonId switch
                {
                    PreviousButtonId => SystemMediaCommand.Previous,
                    PlayPauseButtonId => SystemMediaCommand.TogglePlayPause,
                    NextButtonId => SystemMediaCommand.Next,
                    _ => null
                };

                if (command.HasValue)
                {
                    handled = true;
                    CommandReceived?.Invoke(this, command.Value);
                }
            }

            return nint.Zero;
        }

        if (msg is WmDpiChanged or WmSettingChange)
        {
            _hwnd = hWnd != nint.Zero ? hWnd : _hwnd;
            RefreshIconsIfNeeded();
        }

        return nint.Zero;
    }

    private void EnsureButtonsAdded()
    {
        if (_disposed || _hwnd == nint.Zero)
        {
            return;
        }

        if (!EnsureTaskbarListCreated())
        {
            return;
        }

        EnsureIconsCreated();
        if (_prevIcon == nint.Zero || _playIcon == nint.Zero || _pauseIcon == nint.Zero || _nextIcon == nint.Zero)
        {
            return;
        }

        if (!_buttonsAdded)
        {
            if (PushButtons(add: true, _latestState))
            {
                _buttonsAdded = true;
            }
        }
        else
        {
            PushButtons(add: false, _latestState);
        }
    }

    private bool EnsureTaskbarListCreated()
    {
        if (_taskbarList3 != nint.Zero)
        {
            return true;
        }

        try
        {
            Guid clsid = ClsidTaskbarList;
            Guid iid = IidITaskbarList3;
            int hr = CoCreateInstance(&clsid, nint.Zero, ClsCtxInprocServer, &iid, out nint ptr);
            if (hr < 0 || ptr == nint.Zero)
            {
                Trace.WriteLine($"[AvioX.Taskbar] CoCreateInstance(ITaskbarList3) failed: 0x{hr:X8}");
                return false;
            }

            hr = CallTaskbarHrInit(ptr);
            if (hr < 0)
            {
                Trace.WriteLine($"[AvioX.Taskbar] ITaskbarList::HrInit failed: 0x{hr:X8}");
                ComRelease(ref ptr);
                return false;
            }

            _taskbarList3 = ptr;
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Trace.WriteLine($"[AvioX.Taskbar] COM unavailable: {ex.Message}");
            return false;
        }
    }

    private bool PushButtons(bool add, SystemMediaTransportState state)
    {
        if (_taskbarList3 == nint.Zero || _hwnd == nint.Zero)
        {
            return false;
        }

        ThumbButton* buttons = stackalloc ThumbButton[3];
        BuildButton(
            ref buttons[0],
            PreviousButtonId,
            _prevIcon,
            "Previous",
            enabled: state.IsActive && state.CanPrevious);

        BuildButton(
            ref buttons[1],
            PlayPauseButtonId,
            state.IsPlaying ? _pauseIcon : _playIcon,
            state.IsPlaying ? "Pause" : "Play",
            enabled: state.IsActive);

        BuildButton(
            ref buttons[2],
            NextButtonId,
            _nextIcon,
            "Next",
            enabled: state.IsActive && state.CanNext);

        int hr = add
            ? CallThumbBarAddButtons(_taskbarList3, _hwnd, 3, buttons)
            : CallThumbBarUpdateButtons(_taskbarList3, _hwnd, 3, buttons);

        if (hr >= 0)
        {
            _appliedState = state;
            return true;
        }

        return false;
    }

    private static void BuildButton(
        ref ThumbButton button,
        uint id,
        nint hIcon,
        string tooltip,
        bool enabled)
    {
        button.DwMask = ThbIcon | ThbTooltip | ThbFlags;
        button.IId = id;
        button.IBitmap = 0;
        button.HIcon = hIcon;
        button.DwFlags = enabled ? ThbfEnabled : ThbfDisabled;

        int maxChars = Math.Min(tooltip.Length, 259);
        fixed (char* dst = button.SzTip)
        {
            for (int i = 0; i < maxChars; i++)
            {
                dst[i] = tooltip[i];
            }

            dst[maxChars] = '\0';
        }
    }

    private void EnsureIconsCreated()
    {
        (int width, int height) = QueryNativeIconSize(_hwnd);
        bool isLight = QuerySystemUsesLightTaskbar();

        if (_prevIcon != nint.Zero &&
            _iconWidth == width &&
            _iconHeight == height &&
            _isLightTaskbar == isLight)
        {
            return;
        }

        RefreshIcons(width, height, isLight);
    }

    private void RefreshIconsIfNeeded()
    {
        if (_disposed || _hwnd == nint.Zero)
        {
            return;
        }

        (int width, int height) = QueryNativeIconSize(_hwnd);
        bool isLight = QuerySystemUsesLightTaskbar();

        if (_prevIcon != nint.Zero &&
            _iconWidth == width &&
            _iconHeight == height &&
            _isLightTaskbar == isLight)
        {
            return;
        }

        RefreshIcons(width, height, isLight);
    }

    private void RefreshIcons(int width, int height, bool isLight)
    {
        Color glyphColor = isLight ? LightTaskbarGlyphColor : DarkTaskbarGlyphColor;

        nint newPrev = CreatePhosphorIcon(AvioIconKind.SkipBack, width, height, glyphColor);
        nint newPlay = CreatePhosphorIcon(AvioIconKind.Play, width, height, glyphColor);
        nint newPause = CreatePhosphorIcon(AvioIconKind.Pause, width, height, glyphColor);
        nint newNext = CreatePhosphorIcon(AvioIconKind.SkipForward, width, height, glyphColor);

        if (newPrev == nint.Zero || newPlay == nint.Zero || newPause == nint.Zero || newNext == nint.Zero)
        {
            DestroyIconSet(newPrev, newPlay, newPause, newNext);
            return;
        }

        nint oldPrev = _prevIcon;
        nint oldPlay = _playIcon;
        nint oldPause = _pauseIcon;
        nint oldNext = _nextIcon;

        _prevIcon = newPrev;
        _playIcon = newPlay;
        _pauseIcon = newPause;
        _nextIcon = newNext;
        _iconWidth = width;
        _iconHeight = height;
        _isLightTaskbar = isLight;

        if (_buttonsAdded && _taskbarList3 != nint.Zero && _hwnd != nint.Zero)
        {
            _ = PushButtons(add: false, _latestState);
        }

        DestroyIconSet(oldPrev, oldPlay, oldPause, oldNext);
    }

    private static (int Width, int Height) QueryNativeIconSize(nint hwnd)
    {
        int width = 0;
        int height = 0;

        try
        {
            uint dpi = hwnd != nint.Zero ? GetDpiForWindow(hwnd) : 96u;
            if (dpi == 0)
            {
                dpi = 96u;
            }

            width = GetSystemMetricsForDpi(SmCxSmIcon, dpi);
            height = GetSystemMetricsForDpi(SmCySmIcon, dpi);
        }
        catch (EntryPointNotFoundException)
        {
            width = GetSystemMetrics(SmCxSmIcon);
            height = GetSystemMetrics(SmCySmIcon);
        }
        catch (DllNotFoundException)
        {
            return (16, 16);
        }

        width = Math.Clamp(width > 0 ? width : 16, 16, 64);
        height = Math.Clamp(height > 0 ? height : 16, 16, 64);
        return (width, height);
    }

    private static bool QuerySystemUsesLightTaskbar()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                writable: false);
            if (key?.GetValue("SystemUsesLightTheme") is int value)
            {
                return value != 0;
            }
        }
        catch
        {
            // Fall back to dark taskbar (white glyphs) if registry access is restricted.
        }

        return false;
    }

    private static nint CreatePhosphorIcon(AvioIconKind kind, int width, int height, Color color)
    {
        nint colorBitmap = nint.Zero;
        nint maskBitmap = nint.Zero;

        try
        {
            using RenderTargetBitmap rtb = new(new PixelSize(width, height), new Vector(96, 96));
            using (DrawingContext ctx = rtb.CreateDrawingContext())
            {
                double insetX = width * 0.12;
                double insetY = height * 0.12;
                double drawWidth = Math.Max(1.0, width - (insetX * 2.0));
                double drawHeight = Math.Max(1.0, height - (insetY * 2.0));
                double scaleX = drawWidth / PhosphorIconPaths.ViewBoxSize;
                double scaleY = drawHeight / PhosphorIconPaths.ViewBoxSize;

                Matrix transform = Matrix.CreateScale(scaleX, scaleY) * Matrix.CreateTranslation(insetX, insetY);
                using (ctx.PushTransform(transform))
                {
                    ctx.DrawGeometry(new SolidColorBrush(color), null, PhosphorIconPaths.GetGeometry(kind));
                }
            }

            BitmapInfoHeader bmi = new()
            {
                BiSize = (uint)sizeof(BitmapInfoHeader),
                BiWidth = width,
                BiHeight = -height, // Top-down DIB matching Avalonia's top-left pixel origin
                BiPlanes = 1,
                BiBitCount = 32,
                BiCompression = 0 // BI_RGB
            };

            colorBitmap = CreateDIBSection(nint.Zero, &bmi, DibRgbColors, out nint dibBits, nint.Zero, 0);
            if (colorBitmap == nint.Zero || dibBits == nint.Zero)
            {
                return nint.Zero;
            }

            int stride = width * 4;
            rtb.CopyPixels(new PixelRect(0, 0, width, height), dibBits, stride * height, stride);

            maskBitmap = CreateBitmap(width, height, 1, 1, nint.Zero);
            if (maskBitmap == nint.Zero)
            {
                return nint.Zero;
            }

            IconInfo iconInfo = new()
            {
                FIcon = 1,
                HbmColor = colorBitmap,
                HbmMask = maskBitmap
            };

            return CreateIconIndirect(&iconInfo);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[AvioX.Taskbar] Failed to create taskbar HICON for {kind}: {ex.Message}");
            return nint.Zero;
        }
        finally
        {
            if (colorBitmap != nint.Zero)
            {
                _ = DeleteObject(colorBitmap);
            }

            if (maskBitmap != nint.Zero)
            {
                _ = DeleteObject(maskBitmap);
            }
        }
    }

    private static void DestroyIconSet(nint prev, nint play, nint pause, nint next)
    {
        DestroySingleIcon(prev);
        DestroySingleIcon(play);
        DestroySingleIcon(pause);
        DestroySingleIcon(next);
    }

    private static void DestroySingleIcon(nint hIcon)
    {
        if (hIcon != nint.Zero)
        {
            _ = DestroyIcon(hIcon);
        }
    }

    private static void ComRelease(ref nint ptr)
    {
        nint local = ptr;
        ptr = nint.Zero;
        if (local == nint.Zero)
        {
            return;
        }

        nint* vtbl = *(nint**)local;
        _ = ((delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2])(local);
    }

    private static int CallTaskbarHrInit(nint taskbarList)
    {
        nint* vtbl = *(nint**)taskbarList;
        return ((delegate* unmanaged[Stdcall]<nint, int>)vtbl[3])(taskbarList);
    }

    private static int CallThumbBarAddButtons(nint taskbarList, nint hwnd, uint count, ThumbButton* buttons)
    {
        nint* vtbl = *(nint**)taskbarList;
        return ((delegate* unmanaged[Stdcall]<nint, nint, uint, ThumbButton*, int>)vtbl[15])(taskbarList, hwnd, count, buttons);
    }

    private static int CallThumbBarUpdateButtons(nint taskbarList, nint hwnd, uint count, ThumbButton* buttons)
    {
        nint* vtbl = *(nint**)taskbarList;
        return ((delegate* unmanaged[Stdcall]<nint, nint, uint, ThumbButton*, int>)vtbl[16])(taskbarList, hwnd, count, buttons);
    }
}
