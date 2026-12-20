using Microsoft.Win32.SafeHandles;

namespace AvioX.Media.Mpv.Interop;

internal sealed class MpvHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public MpvHandle()
        : base(ownsHandle: true)
    {
    }

    public MpvHandle(nint existingHandle)
        : base(ownsHandle: true)
    {
        SetHandle(existingHandle);
    }

    protected override bool ReleaseHandle()
    {
        LibMpvNative.TerminateDestroy(handle);
        return true;
    }
}
