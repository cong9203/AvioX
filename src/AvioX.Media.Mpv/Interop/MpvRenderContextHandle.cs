using Microsoft.Win32.SafeHandles;

namespace AvioX.Media.Mpv.Interop;

internal sealed class MpvRenderContextHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public MpvRenderContextHandle()
        : base(ownsHandle: true)
    {
    }

    public MpvRenderContextHandle(nint existingHandle)
        : base(ownsHandle: true)
    {
        SetHandle(existingHandle);
    }

    protected override bool ReleaseHandle()
    {
        LibMpvNative.RenderContextSetUpdateCallback(handle, nint.Zero, nint.Zero);
        LibMpvNative.RenderContextFree(handle);
        return true;
    }
}
