namespace AvioX.Media.Mpv;

/// <summary>
/// Placeholder contract for the OpenGL libmpv render host.
/// Full [LibraryImport] P/Invoke and Avalonia OpenGlControlBase integration is implemented in Brief #03.
/// </summary>
public interface IMpvRenderHost : IAsyncDisposable
{
    bool IsInitialized { get; }

    void Initialize(Func<string, nint> getProcAddress);

    void Render(int framebufferId, int width, int height);

    void RequestRedraw();

    void Deinitialize();
}
