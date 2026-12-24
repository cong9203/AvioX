using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AvioX.Core.Abstractions;

namespace AvioX.App.Services;

/// <summary>
/// Zero-dependency Windows 11 System Media Transport Controls (SMTC) integration via
/// <c>RoGetActivationFactory</c> and <c>ISystemMediaTransportControlsInterop</c> bound to MainWindow's HWND.
/// </summary>
internal sealed unsafe partial class WindowsSmtcService : ISystemMediaTransportService
{
    private const int SOk = 0;
    private const int ENoInterface = unchecked((int)0x80004002);

    private const string RuntimeClassName = "Windows.Media.SystemMediaTransportControls";

    // Verified against Windows SDK 10.0.26100.0 (systemmediatransportcontrolsinterop.h, windows.media.h, objidlbase.h)
    private static readonly Guid IidIUnknown = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid IidIAgileObject = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");
    private static readonly Guid IidSmtcInterop = new("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a");
    private static readonly Guid IidSmtc = new("99fa3ff4-1742-42a6-902e-087d41f965ec");
    private static readonly Guid IidButtonPressedHandler = new("0557e996-7b23-5bae-aa81-ea0d671143a4");

    // ABI::Windows::Media::MediaPlaybackStatus
    private const int MediaPlaybackStatusClosed = 0;
    private const int MediaPlaybackStatusStopped = 2;
    private const int MediaPlaybackStatusPlaying = 3;
    private const int MediaPlaybackStatusPaused = 4;

    // ABI::Windows::Media::MediaPlaybackType
    private const int MediaPlaybackTypeVideo = 2;

    // ABI::Windows::Media::SystemMediaTransportControlsButton
    private const int ButtonPlay = 0;
    private const int ButtonPause = 1;
    private const int ButtonStop = 2;
    private const int ButtonNext = 6;
    private const int ButtonPrevious = 7;

    private static readonly nint* HandlerVtbl = AllocateHandlerVtbl();

    private readonly Lock _gate = new();
    private nint _smtc;
    private nint _displayUpdater;
    private nint _handlerPtr;
    private CallbackBox? _callbackBox;
    private long _buttonPressedToken;
    private bool _hasButtonPressedToken;
    private SystemMediaTransportState _latestState = SystemMediaTransportState.Inactive;
    private SystemMediaTransportState? _appliedState;
    private bool _disposed;

    public event EventHandler<SystemMediaCommand>? CommandReceived;

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint activatableClassId, Guid* iid, out nint factory);

    [LibraryImport("combase.dll")]
    private static partial int WindowsCreateString(char* sourceString, uint length, out nint hstring);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint hstring);

    public void Attach(nint windowHandle)
    {
        if (!OperatingSystem.IsWindows() || windowHandle == nint.Zero)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed || _smtc != nint.Zero)
            {
                return;
            }

            if (!TryInitializeComObjects(windowHandle))
            {
                CleanupComObjectsLocked();
                return;
            }

            ApplyStateLocked(_latestState, forceMetadataUpdate: true);
        }
    }

    public void UpdateState(SystemMediaTransportState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (_gate)
        {
            _latestState = state;
            if (_disposed || _smtc == nint.Zero)
            {
                return;
            }

            if (Equals(_appliedState, state))
            {
                return;
            }

            ApplyStateLocked(state, forceMetadataUpdate: false);
        }
    }

    public void Clear()
    {
        UpdateState(SystemMediaTransportState.Inactive);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            // Atomically detach managed callback BEFORE unregistering COM event handler so any
            // in-flight WinRT threadpool callback becomes a safe no-op.
            _callbackBox?.Detach();
            _callbackBox = null;

            if (_smtc != nint.Zero)
            {
                ApplyStateLocked(SystemMediaTransportState.Inactive, forceMetadataUpdate: false);
            }

            CleanupComObjectsLocked();
        }
    }

    private bool TryInitializeComObjects(nint hwnd)
    {
        nint classNameHstring = nint.Zero;
        nint interopPtr = nint.Zero;

        try
        {
            int hr = CreateHString(RuntimeClassName, out classNameHstring);
            if (hr < 0 || classNameHstring == nint.Zero)
            {
                Trace.WriteLine($"[AvioX.SMTC] WindowsCreateString failed: 0x{hr:X8}");
                return false;
            }

            Guid interopIid = IidSmtcInterop;
            hr = RoGetActivationFactory(classNameHstring, &interopIid, out interopPtr);
            if (hr < 0 || interopPtr == nint.Zero)
            {
                Trace.WriteLine($"[AvioX.SMTC] RoGetActivationFactory failed: 0x{hr:X8}");
                return false;
            }

            Guid smtcIid = IidSmtc;
            nint smtcPtr = nint.Zero;
            hr = CallInteropGetForWindow(interopPtr, hwnd, &smtcIid, &smtcPtr);
            if (hr < 0 || smtcPtr == nint.Zero)
            {
                Trace.WriteLine($"[AvioX.SMTC] ISystemMediaTransportControlsInterop::GetForWindow failed: 0x{hr:X8}");
                return false;
            }

            _smtc = smtcPtr;

            nint updaterPtr = nint.Zero;
            hr = CallSmtcGetDisplayUpdater(_smtc, &updaterPtr);
            if (hr >= 0 && updaterPtr != nint.Zero)
            {
                _displayUpdater = updaterPtr;
            }

            _callbackBox = new CallbackBox(OnButtonCommand);
            _handlerPtr = AllocateHandlerObject(_callbackBox);

            long token = 0;
            hr = CallSmtcAddButtonPressed(_smtc, _handlerPtr, &token);
            if (hr >= 0)
            {
                _buttonPressedToken = token;
                _hasButtonPressedToken = true;
            }
            else
            {
                Trace.WriteLine($"[AvioX.SMTC] add_ButtonPressed failed: 0x{hr:X8}");
            }

            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Trace.WriteLine($"[AvioX.SMTC] WinRT unavailable: {ex.Message}");
            return false;
        }
        finally
        {
            ComRelease(ref interopPtr);
            if (classNameHstring != nint.Zero)
            {
                _ = WindowsDeleteString(classNameHstring);
            }
        }
    }

    private void ApplyStateLocked(SystemMediaTransportState state, bool forceMetadataUpdate)
    {
        if (_smtc == nint.Zero)
        {
            return;
        }

        SystemMediaTransportState? previous = _appliedState;
        _appliedState = state;

        if (!state.IsActive)
        {
            _ = CallSmtcPutBool(_smtc, vtblIndex: 13, value: false); // IsPlayEnabled
            _ = CallSmtcPutBool(_smtc, vtblIndex: 17, value: false); // IsPauseEnabled
            _ = CallSmtcPutBool(_smtc, vtblIndex: 15, value: false); // IsStopEnabled
            _ = CallSmtcPutBool(_smtc, vtblIndex: 25, value: false); // IsPreviousEnabled
            _ = CallSmtcPutBool(_smtc, vtblIndex: 27, value: false); // IsNextEnabled
            _ = CallSmtcPutPlaybackStatus(_smtc, MediaPlaybackStatusClosed);
            _ = CallSmtcPutBool(_smtc, vtblIndex: 11, value: false); // IsEnabled

            if (_displayUpdater != nint.Zero)
            {
                _ = CallNoArg(_displayUpdater, vtblIndex: 16); // ClearAll
                _ = CallNoArg(_displayUpdater, vtblIndex: 17); // Update
            }

            return;
        }

        _ = CallSmtcPutBool(_smtc, vtblIndex: 11, value: true); // IsEnabled
        _ = CallSmtcPutBool(_smtc, vtblIndex: 13, value: state.CanPlay); // IsPlayEnabled
        _ = CallSmtcPutBool(_smtc, vtblIndex: 17, value: state.CanPause); // IsPauseEnabled
        _ = CallSmtcPutBool(_smtc, vtblIndex: 15, value: false); // IsStopEnabled
        _ = CallSmtcPutBool(_smtc, vtblIndex: 25, value: state.CanPrevious); // IsPreviousEnabled
        _ = CallSmtcPutBool(_smtc, vtblIndex: 27, value: state.CanNext); // IsNextEnabled

        int nativeStatus = state.Status switch
        {
            SystemMediaPlaybackStatus.Playing => MediaPlaybackStatusPlaying,
            SystemMediaPlaybackStatus.Paused => MediaPlaybackStatusPaused,
            SystemMediaPlaybackStatus.Stopped => MediaPlaybackStatusStopped,
            _ => MediaPlaybackStatusClosed
        };
        _ = CallSmtcPutPlaybackStatus(_smtc, nativeStatus);

        bool shouldUpdateMetadata = forceMetadataUpdate ||
                                    previous is null ||
                                    !previous.IsActive ||
                                    !string.Equals(previous.Title, state.Title, StringComparison.Ordinal);

        if (shouldUpdateMetadata && _displayUpdater != nint.Zero)
        {
            UpdateDisplayMetadataLocked(state.Title);
        }
    }

    private void UpdateDisplayMetadataLocked(string title)
    {
        nint videoProps = nint.Zero;
        nint titleHstring = nint.Zero;
        nint emptyHstring = nint.Zero;

        try
        {
            if (CallDisplayUpdaterPutType(_displayUpdater, MediaPlaybackTypeVideo) < 0)
            {
                return;
            }

            if (CallDisplayUpdaterGetVideoProperties(_displayUpdater, &videoProps) < 0 || videoProps == nint.Zero)
            {
                return;
            }

            if (CreateHString(title, out titleHstring) >= 0)
            {
                _ = CallVideoPropsPutHString(videoProps, vtblIndex: 7, titleHstring); // put_Title
            }

            if (CreateHString(string.Empty, out emptyHstring) >= 0)
            {
                _ = CallVideoPropsPutHString(videoProps, vtblIndex: 9, emptyHstring); // put_Subtitle
            }

            _ = CallNoArg(_displayUpdater, vtblIndex: 17); // Update
        }
        finally
        {
            if (emptyHstring != nint.Zero)
            {
                _ = WindowsDeleteString(emptyHstring);
            }

            if (titleHstring != nint.Zero)
            {
                _ = WindowsDeleteString(titleHstring);
            }

            ComRelease(ref videoProps);
        }
    }

    private void CleanupComObjectsLocked()
    {
        if (_smtc != nint.Zero && _hasButtonPressedToken)
        {
            _ = CallSmtcRemoveButtonPressed(_smtc, _buttonPressedToken);
            _hasButtonPressedToken = false;
            _buttonPressedToken = 0;
        }

        // Release our reference to the handler; NativeMemory & GCHandle are freed inside
        // HandlerRelease only when the COM refcount hits 0.
        ComRelease(ref _handlerPtr);
        ComRelease(ref _displayUpdater);
        ComRelease(ref _smtc);
        _appliedState = null;
    }

    private void OnButtonCommand(SystemMediaCommand command)
    {
        CommandReceived?.Invoke(this, command);
    }

    private static int CreateHString(string value, out nint hstring)
    {
        if (string.IsNullOrEmpty(value))
        {
            return WindowsCreateString(null, 0, out hstring);
        }

        fixed (char* ptr = value)
        {
            return WindowsCreateString(ptr, (uint)value.Length, out hstring);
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

    private static int CallInteropGetForWindow(nint interop, nint hwnd, Guid* riid, nint* outSmtc)
    {
        nint* vtbl = *(nint**)interop;
        return ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)vtbl[6])(interop, hwnd, riid, outSmtc);
    }

    private static int CallSmtcPutPlaybackStatus(nint smtc, int status)
    {
        nint* vtbl = *(nint**)smtc;
        return ((delegate* unmanaged[Stdcall]<nint, int, int>)vtbl[7])(smtc, status);
    }

    private static int CallSmtcGetDisplayUpdater(nint smtc, nint* outUpdater)
    {
        nint* vtbl = *(nint**)smtc;
        return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[8])(smtc, outUpdater);
    }

    private static int CallSmtcPutBool(nint smtc, int vtblIndex, bool value)
    {
        nint* vtbl = *(nint**)smtc;
        return ((delegate* unmanaged[Stdcall]<nint, byte, int>)vtbl[vtblIndex])(smtc, value ? (byte)1 : (byte)0);
    }

    private static int CallSmtcAddButtonPressed(nint smtc, nint handler, long* token)
    {
        nint* vtbl = *(nint**)smtc;
        return ((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)vtbl[32])(smtc, handler, token);
    }

    private static int CallSmtcRemoveButtonPressed(nint smtc, long token)
    {
        nint* vtbl = *(nint**)smtc;
        return ((delegate* unmanaged[Stdcall]<nint, long, int>)vtbl[33])(smtc, token);
    }

    private static int CallDisplayUpdaterPutType(nint updater, int mediaType)
    {
        nint* vtbl = *(nint**)updater;
        return ((delegate* unmanaged[Stdcall]<nint, int, int>)vtbl[7])(updater, mediaType);
    }

    private static int CallDisplayUpdaterGetVideoProperties(nint updater, nint* outProps)
    {
        nint* vtbl = *(nint**)updater;
        return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)vtbl[13])(updater, outProps);
    }

    private static int CallVideoPropsPutHString(nint props, int vtblIndex, nint hstring)
    {
        nint* vtbl = *(nint**)props;
        return ((delegate* unmanaged[Stdcall]<nint, nint, int>)vtbl[vtblIndex])(props, hstring);
    }

    private static int CallNoArg(nint comObj, int vtblIndex)
    {
        nint* vtbl = *(nint**)comObj;
        return ((delegate* unmanaged[Stdcall]<nint, int>)vtbl[vtblIndex])(comObj);
    }

    private static int CallButtonPressedArgsGetButton(nint args, int* outButton)
    {
        nint* vtbl = *(nint**)args;
        return ((delegate* unmanaged[Stdcall]<nint, int*, int>)vtbl[6])(args, outButton);
    }

    private sealed class CallbackBox(Action<SystemMediaCommand> callback)
    {
        private Action<SystemMediaCommand>? _callback = callback;

        public Action<SystemMediaCommand>? Current => Volatile.Read(ref _callback);

        public void Detach() => Interlocked.Exchange(ref _callback, null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ButtonPressedHandlerComObject
    {
        public nint* Vtbl;
        public int RefCount;
        public nint BoxHandle;
    }

    private static nint* AllocateHandlerVtbl()
    {
        nint* vtbl = (nint*)NativeMemory.Alloc(4, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&HandlerQueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&HandlerAddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&HandlerRelease;
        vtbl[3] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&HandlerInvoke;
        return vtbl;
    }

    private static nint AllocateHandlerObject(CallbackBox box)
    {
        ButtonPressedHandlerComObject* obj = (ButtonPressedHandlerComObject*)NativeMemory.AllocZeroed(
            (nuint)sizeof(ButtonPressedHandlerComObject));
        obj->Vtbl = HandlerVtbl;
        obj->RefCount = 1;
        obj->BoxHandle = GCHandle.ToIntPtr(GCHandle.Alloc(box));
        return (nint)obj;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int HandlerQueryInterface(nint thisPtr, Guid* riid, nint* ppvObject)
    {
        if (ppvObject == null)
        {
            return unchecked((int)0x80004003); // E_POINTER
        }

        if (riid != null &&
            (*riid == IidIUnknown || *riid == IidIAgileObject || *riid == IidButtonPressedHandler))
        {
            ButtonPressedHandlerComObject* obj = (ButtonPressedHandlerComObject*)thisPtr;
            _ = Interlocked.Increment(ref obj->RefCount);
            *ppvObject = thisPtr;
            return SOk;
        }

        *ppvObject = nint.Zero;
        return ENoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint HandlerAddRef(nint thisPtr)
    {
        ButtonPressedHandlerComObject* obj = (ButtonPressedHandlerComObject*)thisPtr;
        return (uint)Interlocked.Increment(ref obj->RefCount);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint HandlerRelease(nint thisPtr)
    {
        ButtonPressedHandlerComObject* obj = (ButtonPressedHandlerComObject*)thisPtr;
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
    private static int HandlerInvoke(nint thisPtr, nint sender, nint args)
    {
        try
        {
            if (thisPtr == nint.Zero || args == nint.Zero)
            {
                return SOk;
            }

            ButtonPressedHandlerComObject* obj = (ButtonPressedHandlerComObject*)thisPtr;
            nint handlePtr = Volatile.Read(ref obj->BoxHandle);
            if (handlePtr == nint.Zero)
            {
                return SOk;
            }

            if (GCHandle.FromIntPtr(handlePtr).Target is not CallbackBox box ||
                box.Current is not { } callback)
            {
                return SOk;
            }

            int button = -1;
            if (CallButtonPressedArgsGetButton(args, &button) < 0)
            {
                return SOk;
            }

            SystemMediaCommand? mapped = button switch
            {
                ButtonPlay => SystemMediaCommand.Play,
                ButtonPause => SystemMediaCommand.Pause,
                ButtonStop => SystemMediaCommand.Stop,
                ButtonNext => SystemMediaCommand.Next,
                ButtonPrevious => SystemMediaCommand.Previous,
                _ => null
            };

            if (mapped.HasValue)
            {
                callback(mapped.Value);
            }
        }
        catch
        {
            // Never propagate managed exceptions across WinRT COM boundaries.
        }

        return SOk;
    }
}
