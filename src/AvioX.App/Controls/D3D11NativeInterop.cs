using System.Runtime.InteropServices;

namespace AvioX.App.Controls;

/// <summary>
/// Zero-dependency source-generated P/Invoke and minimal COM vtable interop for D3D11/DXGI
/// shared texture creation, adapter LUID matching, and cross-device keyed-mutex synchronization.
/// </summary>
internal static unsafe partial class D3D11NativeInterop
{
    public const int SOk = 0;
    public const int WaitAbandoned = 0x00000080;
    public const int WaitTimeout = 0x00000102;
    public const int DxgiErrorNotFound = unchecked((int)0x887A0002);

    public const uint D3D11SdkVersion = 7;
    public const int D3DDriverTypeUnknown = 0;
    public const int D3DDriverTypeHardware = 1;

    public const uint D3D11CreateDeviceBgraSupport = 0x20;
    public const uint D3D11CreateDeviceVideoSupport = 0x800;

    public const uint DxgiFormatR8G8B8A8Unorm = 28;
    public const uint D3D11UsageDefault = 0;
    public const uint D3D11BindShaderResource = 0x08;
    public const uint D3D11BindRenderTarget = 0x20;
    public const uint D3D11ResourceMiscSharedKeyedMutex = 0x100;
    public const uint D3D11ResourceMiscSharedNtHandle = 0x800;

    public const uint DxgiSharedResourceRead = 0x80000000u;
    public const uint DxgiSharedResourceWrite = 1u;

    private static readonly Guid IidDxgiFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IidDxgiResource = new("035f3ab4-482e-4e50-b41f-8a7f8bd8960b");
    private static readonly Guid IidDxgiResource1 = new("30961379-4609-4a41-998e-54fe567ee0c1");
    private static readonly Guid IidDxgiKeyedMutex = new("9d8e1289-d7b3-465f-8126-250e349af85d");

    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11Texture2DDesc
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public uint SampleCount;
        public uint SampleQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CpuAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiAdapterDesc1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint AdapterLuidLowPart;
        public int AdapterLuidHighPart;
        public uint Flags;
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(
        nint pAdapter,
        int driverType,
        nint software,
        uint flags,
        int* pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out nint ppDevice,
        out int pFeatureLevel,
        out nint ppImmediateContext);

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(Guid* riid, out nint ppFactory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint hObject);

    public static D3D11Texture2DDesc CreateSharedTextureDesc(int width, int height, bool useNtHandle)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Texture width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "Texture height must be positive.");
        }

        uint miscFlags = D3D11ResourceMiscSharedKeyedMutex;
        if (useNtHandle)
        {
            miscFlags |= D3D11ResourceMiscSharedNtHandle;
        }

        return new D3D11Texture2DDesc
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = DxgiFormatR8G8B8A8Unorm,
            SampleCount = 1,
            SampleQuality = 0,
            Usage = D3D11UsageDefault,
            BindFlags = D3D11BindRenderTarget | D3D11BindShaderResource,
            CpuAccessFlags = 0,
            MiscFlags = miscFlags
        };
    }

    /// <summary>
    /// Strict HRESULT check for IDXGIKeyedMutex::AcquireSync.
    /// WAIT_TIMEOUT (0x102) and WAIT_ABANDONED (0x80) are positive values and must NOT be treated as success.
    /// </summary>
    public static bool IsAcquireSyncSuccess(int hr) => hr == SOk;

    public static bool TryCreateDeviceForLuid(
        byte[]? adapterLuid,
        out nint device,
        out nint immediateContext,
        out string? error)
    {
        device = nint.Zero;
        immediateContext = nint.Zero;
        error = null;

        nint matchedAdapter = nint.Zero;
        try
        {
            if (adapterLuid is { Length: 8 })
            {
                matchedAdapter = TryFindAdapterByLuid(adapterLuid);
            }

            int driverType = matchedAdapter != nint.Zero
                ? D3DDriverTypeUnknown
                : D3DDriverTypeHardware;

            // Never pass D3D11_CREATE_DEVICE_SINGLETHREADED: libmpv enables ID3D10Multithread for zero-copy d3d11va.
            int hr = D3D11CreateDevice(
                matchedAdapter,
                driverType,
                nint.Zero,
                D3D11CreateDeviceBgraSupport | D3D11CreateDeviceVideoSupport,
                null,
                0,
                D3D11SdkVersion,
                out device,
                out _,
                out immediateContext);

            if (hr < 0 || device == nint.Zero || immediateContext == nint.Zero)
            {
                SafeReleaseCom(ref immediateContext);
                SafeReleaseCom(ref device);

                hr = D3D11CreateDevice(
                    matchedAdapter,
                    driverType,
                    nint.Zero,
                    D3D11CreateDeviceBgraSupport,
                    null,
                    0,
                    D3D11SdkVersion,
                    out device,
                    out _,
                    out immediateContext);
            }

            if (hr < 0 || device == nint.Zero || immediateContext == nint.Zero)
            {
                SafeReleaseCom(ref immediateContext);
                SafeReleaseCom(ref device);
                error = $"D3D11CreateDevice failed with HRESULT 0x{hr:X8}.";
                return false;
            }

            return true;
        }
        finally
        {
            SafeReleaseCom(ref matchedAdapter);
        }
    }

    public static bool TryCreateSharedTexture2D(
        nint device,
        int width,
        int height,
        bool useNtHandle,
        out nint texture,
        out nint keyedMutex,
        out nint sharedHandle,
        out string? error)
    {
        texture = nint.Zero;
        keyedMutex = nint.Zero;
        sharedHandle = nint.Zero;
        error = null;

        if (device == nint.Zero || width <= 0 || height <= 0)
        {
            error = "Invalid D3D11 device or texture dimensions.";
            return false;
        }

        D3D11Texture2DDesc desc = CreateSharedTextureDesc(width, height, useNtHandle);

        // ID3D11Device::CreateTexture2D is vtable slot 5.
        nint* deviceVtbl = *(nint**)device;
        var createTexture2D = (delegate* unmanaged[Stdcall]<nint, D3D11Texture2DDesc*, nint, nint*, int>)deviceVtbl[5];

        nint createdTexture = nint.Zero;
        int hr = createTexture2D(device, &desc, nint.Zero, &createdTexture);
        if (hr < 0 || createdTexture == nint.Zero)
        {
            error = $"ID3D11Device::CreateTexture2D({width}x{height}, nt={useNtHandle}) failed with HRESULT 0x{hr:X8}.";
            return false;
        }

        nint createdMutex = nint.Zero;
        nint resourcePtr = nint.Zero;
        nint exportedHandle = nint.Zero;
        try
        {
            hr = QueryInterface(createdTexture, IidDxgiKeyedMutex, out createdMutex);
            if (hr < 0 || createdMutex == nint.Zero)
            {
                error = $"QueryInterface(IDXGIKeyedMutex) failed with HRESULT 0x{hr:X8}.";
                return false;
            }

            if (useNtHandle)
            {
                hr = QueryInterface(createdTexture, IidDxgiResource1, out resourcePtr);
                if (hr < 0 || resourcePtr == nint.Zero)
                {
                    error = $"QueryInterface(IDXGIResource1) failed with HRESULT 0x{hr:X8}.";
                    return false;
                }

                // IDXGIResource1::CreateSharedHandle is vtable slot 13.
                nint* res1Vtbl = *(nint**)resourcePtr;
                var createSharedHandle = (delegate* unmanaged[Stdcall]<nint, nint, uint, char*, nint*, int>)res1Vtbl[13];
                hr = createSharedHandle(
                    resourcePtr,
                    nint.Zero,
                    DxgiSharedResourceRead | DxgiSharedResourceWrite,
                    null,
                    &exportedHandle);
                if (hr < 0 || exportedHandle == nint.Zero)
                {
                    error = $"IDXGIResource1::CreateSharedHandle failed with HRESULT 0x{hr:X8}.";
                    return false;
                }
            }
            else
            {
                hr = QueryInterface(createdTexture, IidDxgiResource, out resourcePtr);
                if (hr < 0 || resourcePtr == nint.Zero)
                {
                    error = $"QueryInterface(IDXGIResource) failed with HRESULT 0x{hr:X8}.";
                    return false;
                }

                // IDXGIResource::GetSharedHandle is vtable slot 8.
                nint* resVtbl = *(nint**)resourcePtr;
                var getSharedHandle = (delegate* unmanaged[Stdcall]<nint, nint*, int>)resVtbl[8];
                hr = getSharedHandle(resourcePtr, &exportedHandle);
                if (hr < 0 || exportedHandle == nint.Zero)
                {
                    error = $"IDXGIResource::GetSharedHandle failed with HRESULT 0x{hr:X8}.";
                    return false;
                }
            }

            texture = createdTexture;
            keyedMutex = createdMutex;
            sharedHandle = exportedHandle;

            createdTexture = nint.Zero;
            createdMutex = nint.Zero;
            exportedHandle = nint.Zero;
            return true;
        }
        finally
        {
            SafeReleaseCom(ref resourcePtr);
            if (useNtHandle && exportedHandle != nint.Zero)
            {
                SafeCloseHandle(ref exportedHandle);
            }

            SafeReleaseCom(ref createdMutex);
            SafeReleaseCom(ref createdTexture);
        }
    }

    public static int AcquireKeyedMutex(nint keyedMutex, ulong key, uint timeoutMs)
    {
        if (keyedMutex == nint.Zero)
        {
            return unchecked((int)0x80070057); // E_INVALIDARG
        }

        // IDXGIKeyedMutex::AcquireSync is vtable slot 8.
        nint* vtbl = *(nint**)keyedMutex;
        var acquireSync = (delegate* unmanaged[Stdcall]<nint, ulong, uint, int>)vtbl[8];
        return acquireSync(keyedMutex, key, timeoutMs);
    }

    public static int ReleaseKeyedMutex(nint keyedMutex, ulong key)
    {
        if (keyedMutex == nint.Zero)
        {
            return unchecked((int)0x80070057); // E_INVALIDARG
        }

        // IDXGIKeyedMutex::ReleaseSync is vtable slot 9.
        nint* vtbl = *(nint**)keyedMutex;
        var releaseSync = (delegate* unmanaged[Stdcall]<nint, ulong, int>)vtbl[9];
        return releaseSync(keyedMutex, key);
    }

    public static void SafeReleaseCom(ref nint ptr)
    {
        nint value = Interlocked.Exchange(ref ptr, nint.Zero);
        if (value == nint.Zero)
        {
            return;
        }

        // IUnknown::Release is vtable slot 2.
        nint* vtbl = *(nint**)value;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
        _ = release(value);
    }

    public static void SafeCloseHandle(ref nint handle)
    {
        nint value = Interlocked.Exchange(ref handle, nint.Zero);
        if (value != nint.Zero && value != new nint(-1))
        {
            _ = CloseHandle(value);
        }
    }

    private static nint TryFindAdapterByLuid(byte[] luidBytes)
    {
        uint targetLow = BitConverter.ToUInt32(luidBytes, 0);
        int targetHigh = BitConverter.ToInt32(luidBytes, 4);

        Guid factoryIid = IidDxgiFactory1;
        nint factory = nint.Zero;
        try
        {
            int hr = CreateDXGIFactory1(&factoryIid, out factory);
            if (hr < 0 || factory == nint.Zero)
            {
                return nint.Zero;
            }

            // IDXGIFactory1::EnumAdapters1 is vtable slot 12.
            nint* factoryVtbl = *(nint**)factory;
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)factoryVtbl[12];

            for (uint index = 0; index < 32; index++)
            {
                nint adapter = nint.Zero;
                hr = enumAdapters1(factory, index, &adapter);
                if (hr == DxgiErrorNotFound || hr < 0 || adapter == nint.Zero)
                {
                    break;
                }

                // IDXGIAdapter1::GetDesc1 is vtable slot 10.
                nint* adapterVtbl = *(nint**)adapter;
                var getDesc1 = (delegate* unmanaged[Stdcall]<nint, DxgiAdapterDesc1*, int>)adapterVtbl[10];

                DxgiAdapterDesc1 desc;
                if (getDesc1(adapter, &desc) >= 0 &&
                    desc.AdapterLuidLowPart == targetLow &&
                    desc.AdapterLuidHighPart == targetHigh)
                {
                    return adapter;
                }

                SafeReleaseCom(ref adapter);
            }

            return nint.Zero;
        }
        finally
        {
            SafeReleaseCom(ref factory);
        }
    }

    private static int QueryInterface(nint unk, Guid iid, out nint result)
    {
        result = nint.Zero;
        if (unk == nint.Zero)
        {
            return unchecked((int)0x80070057);
        }

        // IUnknown::QueryInterface is vtable slot 0.
        nint* vtbl = *(nint**)unk;
        var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtbl[0];

        nint queried = nint.Zero;
        int hr = qi(unk, &iid, &queried);
        if (hr >= 0)
        {
            result = queried;
        }

        return hr;
    }
}
