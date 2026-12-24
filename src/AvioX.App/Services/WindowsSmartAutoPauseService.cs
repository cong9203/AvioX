using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using AvioX.Core.Controllers;

namespace AvioX.App.Services;

/// <summary>
/// Monitors Windows 11 session lock (<c>Win+L</c> via <c>WTSRegisterSessionNotification</c>)
/// and Core Audio output endpoint removal/disconnect (<c>IMMDeviceEnumerator</c> + <c>IMMNotificationClient</c>)
/// to trigger Smart Auto-Pause cleanly without deadlocks or false pauses on device plug-in.
/// </summary>
public sealed unsafe partial class WindowsSmartAutoPauseService : IDisposable
{
    private const int SOk = 0;
    private const int ENoInterface = unchecked((int)0x80004002);
    private const uint ClsCtxAll = 0x17;

    private const uint NotifyForThisSession = 0;
    private const uint WmWtsSessionChange = 0x02B1;
    private const nint WtsSessionLock = 0x7;

    private const int EDataFlowRender = 0;
    private const int ERoleConsole = 0;
    private const int ERoleMultimedia = 1;
    private const uint DeviceStateActive = 0x00000001;

    // Verified against Windows SDK 10.0.26100.0 (mmdeviceapi.h, objidlbase.h)
    private static readonly Guid IidIUnknown = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid IidIAgileObject = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");
    private static readonly Guid ClsidMMDeviceEnumerator = new("bcde0395-e52f-467c-8e3d-c4579291692e");
    private static readonly Guid IidIMMDeviceEnumerator = new("a95664d2-9614-4f35-a746-de8db63617e6");
    private static readonly Guid IidIMMNotificationClient = new("7991eec9-7e89-4d85-8390-6c703cec60c0");

    private static readonly nint* ClientVtbl = AllocateClientVtbl();

    private readonly AudioDeviceDisconnectDetector _detector;
    private readonly Lock _lifecycleGate = new();
    private Window? _attachedWindow;
    private nint _hwnd;
    private bool _wtsRegistered;
    private nint _deviceEnumerator;
    private nint _notificationClientPtr;
    private bool _endpointCallbackRegistered;
    private CallbackBox? _callbackBox;
    private bool _disposed;

    public WindowsSmartAutoPauseService(TimeProvider? timeProvider = null)
    {
        _detector = new AudioDeviceDisconnectDetector(timeProvider);
    }

    public event EventHandler? PauseRequested;

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Fmtid;
        public uint Pid;
    }

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSRegisterSessionNotification(nint hWnd, uint dwFlags);

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSUnRegisterSessionNotification(nint hWnd);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        Guid* rclsid,
        nint pUnkOuter,
        uint dwClsContext,
        Guid* riid,
        out nint ppv);

    [LibraryImport("ole32.dll")]
    private static partial void CoTaskMemFree(nint pv);

    public void HookWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (_lifecycleGate)
        {
            if (_disposed || _attachedWindow is not null)
            {
                return;
            }

            _attachedWindow = window;
            Win32Properties.AddWndProcHookCallback(window, OnWndProc);
        }
    }

    public void InitializeForWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            if (_attachedWindow is null)
            {
                _attachedWindow = window;
                Win32Properties.AddWndProcHookCallback(window, OnWndProc);
            }

            IPlatformHandle? handle = window.TryGetPlatformHandle();
            if (handle is not null && handle.Handle != nint.Zero && !_wtsRegistered)
            {
                _hwnd = handle.Handle;
                try
                {
                    _wtsRegistered = WTSRegisterSessionNotification(_hwnd, NotifyForThisSession);
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
                {
                    Trace.WriteLine($"[AvioX.AutoPause] WTSRegisterSessionNotification unavailable: {ex.Message}");
                }
            }

            if (_deviceEnumerator == nint.Zero)
            {
                TryStartCoreAudioMonitorLocked();
            }
        }
    }

    public void Dispose()
    {
        Window? windowToUnhook;
        nint hwndToUnregister;
        bool shouldUnregisterWts;
        nint enumerator;
        nint clientPtr;
        bool shouldUnregisterCallback;

        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            // Atomically detach managed callback target BEFORE unregistering COM client so any
            // concurrent Core Audio notification thread exits immediately with zero lock contention.
            _callbackBox?.Detach();
            _callbackBox = null;

            windowToUnhook = _attachedWindow;
            _attachedWindow = null;

            hwndToUnregister = _hwnd;
            _hwnd = nint.Zero;
            shouldUnregisterWts = _wtsRegistered;
            _wtsRegistered = false;

            enumerator = _deviceEnumerator;
            _deviceEnumerator = nint.Zero;
            clientPtr = _notificationClientPtr;
            _notificationClientPtr = nint.Zero;
            shouldUnregisterCallback = _endpointCallbackRegistered;
            _endpointCallbackRegistered = false;
        }

        if (enumerator != nint.Zero && clientPtr != nint.Zero && shouldUnregisterCallback)
        {
            _ = CallEnumeratorUnregisterCallback(enumerator, clientPtr);
        }

        ComRelease(ref clientPtr);
        ComRelease(ref enumerator);

        if (shouldUnregisterWts && hwndToUnregister != nint.Zero)
        {
            try
            {
                _ = WTSUnRegisterSessionNotification(hwndToUnregister);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // Ignore during shutdown.
            }
        }

        if (windowToUnhook is not null)
        {
            Win32Properties.RemoveWndProcHookCallback(windowToUnhook, OnWndProc);
        }
    }

    private nint OnWndProc(nint hWnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        if (!_disposed && msg == WmWtsSessionChange && wParam == WtsSessionLock)
        {
            PauseRequested?.Invoke(this, EventArgs.Empty);
        }

        return nint.Zero;
    }

    private void TryStartCoreAudioMonitorLocked()
    {
        try
        {
            Guid clsid = ClsidMMDeviceEnumerator;
            Guid iid = IidIMMDeviceEnumerator;
            int hr = CoCreateInstance(&clsid, nint.Zero, ClsCtxAll, &iid, out nint enumerator);
            if (hr < 0 || enumerator == nint.Zero)
            {
                Trace.WriteLine($"[AvioX.AutoPause] CoCreateInstance(IMMDeviceEnumerator) failed: 0x{hr:X8}");
                return;
            }

            _deviceEnumerator = enumerator;

            string? initialDeviceId = QueryDefaultRenderDeviceId(enumerator);
            _detector.InitializeActiveDevice(initialDeviceId);

            _callbackBox = new CallbackBox(this);
            _notificationClientPtr = AllocateClientObject(_callbackBox);

            hr = CallEnumeratorRegisterCallback(enumerator, _notificationClientPtr);
            if (hr >= 0)
            {
                _endpointCallbackRegistered = true;
            }
            else
            {
                Trace.WriteLine($"[AvioX.AutoPause] RegisterEndpointNotificationCallback failed: 0x{hr:X8}");
                _callbackBox.Detach();
                _callbackBox = null;
                ComRelease(ref _notificationClientPtr);
                ComRelease(ref _deviceEnumerator);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Trace.WriteLine($"[AvioX.AutoPause] Core Audio unavailable: {ex.Message}");
        }
    }

    private static string? QueryDefaultRenderDeviceId(nint enumerator)
    {
        nint device = nint.Zero;
        try
        {
            int hr = CallEnumeratorGetDefaultEndpoint(enumerator, EDataFlowRender, ERoleMultimedia, &device);
            if (hr < 0 || device == nint.Zero)
            {
                hr = CallEnumeratorGetDefaultEndpoint(enumerator, EDataFlowRender, ERoleConsole, &device);
            }

            if (hr < 0 || device == nint.Zero)
            {
                return null;
            }

            nint idPtr = nint.Zero;
            hr = CallDeviceGetId(device, &idPtr);
            if (hr < 0 || idPtr == nint.Zero)
            {
                return null;
            }

            try
            {
                return Marshal.PtrToStringUni(idPtr);
            }
            finally
            {
                CoTaskMemFree(idPtr);
            }
        }
        finally
        {
            ComRelease(ref device);
        }
    }

    private void HandleDeviceStateChanged(string? deviceId, uint newState)
    {
        if (_detector.OnDeviceStateChanged(deviceId, isActive: newState == DeviceStateActive))
        {
            PauseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void HandleDeviceRemoved(string? deviceId)
    {
        if (_detector.OnDeviceRemoved(deviceId))
        {
            PauseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void HandleDefaultDeviceChanged(int flow, int role, string? newDefaultDeviceId)
    {
        bool isRender = flow == EDataFlowRender;
        bool isRelevantRole = role is ERoleMultimedia or ERoleConsole;
        if (_detector.OnDefaultDeviceChanged(isRender, isRelevantRole, newDefaultDeviceId))
        {
            PauseRequested?.Invoke(this, EventArgs.Empty);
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

    private static int CallEnumeratorGetDefaultEndpoint(nint enumerator, int dataFlow, int role, nint* outDevice)
    {
        nint* vtbl = *(nint**)enumerator;
        return ((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)vtbl[4])(enumerator, dataFlow, role, outDevice);
    }

    private static int CallEnumeratorRegisterCallback(nint enumerator, nint client)
    {
        nint* vtbl = *(nint**)enumerator;
        return ((delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[6])(enumerator, client);
    }

    private static int CallEnumeratorUnregisterCallback(nint enumerator, nint client)
    {
        nint* vtbl = *(nint**)enumerator;
        return ((delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[7])(enumerator, client);
    }

    private static int CallDeviceGetId(nint device, nint* outId)
    {
        nint* vtbl = *(nint**)device;
        return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[5])(device, outId);
    }

    private sealed class CallbackBox(WindowsSmartAutoPauseService owner)
    {
        private WindowsSmartAutoPauseService? _owner = owner;

        public WindowsSmartAutoPauseService? Owner => Volatile.Read(ref _owner);

        public void Detach() => Interlocked.Exchange(ref _owner, null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotificationClientComObject
    {
        public nint* Vtbl;
        public int RefCount;
        public nint BoxHandle;
    }

    private static nint* AllocateClientVtbl()
    {
        nint* vtbl = (nint*)NativeMemory.Alloc(8, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&ClientQueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ClientAddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ClientRelease;
        vtbl[3] = (nint)(delegate* unmanaged[Stdcall]<nint, char*, uint, int>)&ClientOnDeviceStateChanged;
        vtbl[4] = (nint)(delegate* unmanaged[Stdcall]<nint, char*, int>)&ClientOnDeviceAdded;
        vtbl[5] = (nint)(delegate* unmanaged[Stdcall]<nint, char*, int>)&ClientOnDeviceRemoved;
        vtbl[6] = (nint)(delegate* unmanaged[Stdcall]<nint, int, int, char*, int>)&ClientOnDefaultDeviceChanged;
        vtbl[7] = (nint)(delegate* unmanaged[Stdcall]<nint, char*, PropertyKey, int>)&ClientOnPropertyValueChanged;
        return vtbl;
    }

    private static nint AllocateClientObject(CallbackBox box)
    {
        NotificationClientComObject* obj = (NotificationClientComObject*)NativeMemory.AllocZeroed(
            (nuint)sizeof(NotificationClientComObject));
        obj->Vtbl = ClientVtbl;
        obj->RefCount = 1;
        obj->BoxHandle = GCHandle.ToIntPtr(GCHandle.Alloc(box));
        return (nint)obj;
    }

    private static WindowsSmartAutoPauseService? TryGetOwner(nint thisPtr)
    {
        if (thisPtr == nint.Zero)
        {
            return null;
        }

        NotificationClientComObject* obj = (NotificationClientComObject*)thisPtr;
        nint handlePtr = Volatile.Read(ref obj->BoxHandle);
        if (handlePtr == nint.Zero)
        {
            return null;
        }

        return GCHandle.FromIntPtr(handlePtr).Target is CallbackBox box
            ? box.Owner
            : null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ClientQueryInterface(nint thisPtr, Guid* riid, nint* ppvObject)
    {
        if (ppvObject == null)
        {
            return unchecked((int)0x80004003); // E_POINTER
        }

        if (riid != null &&
            (*riid == IidIUnknown || *riid == IidIAgileObject || *riid == IidIMMNotificationClient))
        {
            NotificationClientComObject* obj = (NotificationClientComObject*)thisPtr;
            _ = Interlocked.Increment(ref obj->RefCount);
            *ppvObject = thisPtr;
            return SOk;
        }

        *ppvObject = nint.Zero;
        return ENoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ClientAddRef(nint thisPtr)
    {
        NotificationClientComObject* obj = (NotificationClientComObject*)thisPtr;
        return (uint)Interlocked.Increment(ref obj->RefCount);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ClientRelease(nint thisPtr)
    {
        NotificationClientComObject* obj = (NotificationClientComObject*)thisPtr;
        int remaining = Interlocked.Decrement(ref obj->RefCount);
        if (remaining == 0)
        {
            nint handlePtr = Interlocked.Exchange(ref obj->BoxHandle, nint.Zero);
            if (handlePtr != nint.Zero)
            {
                GCHandle.FromIntPtr(handlePtr).Free();
            }

            NativeMemory.Free(obj);
            return 0;
        }

        return remaining > 0 ? (uint)remaining : 0u;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ClientOnDeviceStateChanged(nint thisPtr, char* pwstrDeviceId, uint dwNewState)
    {
        try
        {
            WindowsSmartAutoPauseService? owner = TryGetOwner(thisPtr);
            if (owner is not null)
            {
                string? id = pwstrDeviceId != null ? new string(pwstrDeviceId) : null;
                owner.HandleDeviceStateChanged(id, dwNewState);
            }
        }
        catch
        {
            // Never propagate managed exceptions across COM boundaries.
        }

        return SOk;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ClientOnDeviceAdded(nint thisPtr, char* pwstrDeviceId)
    {
        return SOk;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ClientOnDeviceRemoved(nint thisPtr, char* pwstrDeviceId)
    {
        try
        {
            WindowsSmartAutoPauseService? owner = TryGetOwner(thisPtr);
            if (owner is not null)
            {
                string? id = pwstrDeviceId != null ? new string(pwstrDeviceId) : null;
                owner.HandleDeviceRemoved(id);
            }
        }
        catch
        {
            // Never propagate managed exceptions across COM boundaries.
        }

        return SOk;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ClientOnDefaultDeviceChanged(nint thisPtr, int flow, int role, char* pwstrDefaultDeviceId)
    {
        try
        {
            WindowsSmartAutoPauseService? owner = TryGetOwner(thisPtr);
            if (owner is not null)
            {
                string? id = pwstrDefaultDeviceId != null ? new string(pwstrDefaultDeviceId) : null;
                owner.HandleDefaultDeviceChanged(flow, role, id);
            }
        }
        catch
        {
            // Never propagate managed exceptions across COM boundaries.
        }

        return SOk;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ClientOnPropertyValueChanged(nint thisPtr, char* pwstrDeviceId, PropertyKey key)
    {
        return SOk;
    }
}
