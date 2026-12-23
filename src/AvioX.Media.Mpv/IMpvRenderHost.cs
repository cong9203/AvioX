using AvioX.Core.Models;

namespace AvioX.Media.Mpv;

/// <summary>
/// Contract for the libmpv render host consumed by Avalonia's OpenGL and native D3D11 video surfaces.
/// </summary>
public interface IMpvRenderHost : IAsyncDisposable
{
    bool IsInitialized { get; }

    RenderingBackend ActiveRenderingBackend { get; }

    event EventHandler? FrameReady;

    event EventHandler? RenderInitialized;

    void Initialize(Func<string, nint> getProcAddress);

    void InitializeD3D11(nint d3d11Device);

    bool ShouldRenderFrame();

    void Render(int framebufferId, int width, int height);

    void RenderD3D11(nint d3d11Texture2D);

    void NotifyBackendFallback(RenderingBackend fallbackBackend);

    void RequestRedraw();

    void BeginShutdown();

    void Deinitialize();
}
