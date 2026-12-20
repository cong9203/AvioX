namespace AvioX.Media.Mpv;

public sealed class MpvLibraryNotFoundException : Exception
{
    public const string DefaultLibraryFileName = "libmpv-2.dll";

    public MpvLibraryNotFoundException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public static MpvLibraryNotFoundException CreateDefault(Exception? innerException = null)
    {
        return new MpvLibraryNotFoundException(
            $"Native media engine library '{DefaultLibraryFileName}' could not be loaded. " +
            "Place libmpv-2.dll in 'native/win-x64/libmpv-2.dll' (for development) or next to AvioX.App.exe.",
            innerException);
    }
}
