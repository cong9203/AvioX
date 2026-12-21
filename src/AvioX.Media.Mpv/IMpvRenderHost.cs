namespace AvioX.Media.Mpv;

/// <summary>
/// Contract for the OpenGL libmpv render host consumed by Avalonia's OpenGlControlBase.
/// </summary>
public interface IMpvRenderHost : IAsyncDisposable
{
    bool IsInitialized { get; }

    event EventHandler? FrameReady;

    void Initialize(Func<string, nint> getProcAddress);

    void Render(int framebufferId, int width, int height);

    void RequestRedraw();

    void BeginShutdown();

    void Deinitialize();
}
