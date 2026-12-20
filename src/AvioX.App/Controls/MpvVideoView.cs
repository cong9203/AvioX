using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using AvioX.Media.Mpv;

namespace AvioX.App.Controls;

public sealed class MpvVideoView : OpenGlControlBase
{
    private IMpvRenderHost? _renderHost;
    private int _frameRequested;

    public IMpvRenderHost? RenderHost
    {
        get => _renderHost;
        set
        {
            if (ReferenceEquals(_renderHost, value))
            {
                return;
            }

            if (_renderHost is not null)
            {
                _renderHost.FrameReady -= OnFrameReady;
            }

            _renderHost = value;
        }
    }

    public event EventHandler<MpvLibraryNotFoundException>? NativeLibraryMissing;

    public event EventHandler<string>? RenderInitializationFailed;

    protected override void OnOpenGlInit(GlInterface gl)
    {
        base.OnOpenGlInit(gl);

        IMpvRenderHost? host = _renderHost;
        if (host is null)
        {
            return;
        }

        host.FrameReady -= OnFrameReady;
        host.FrameReady += OnFrameReady;

        try
        {
            host.Initialize(gl.GetProcAddress);
        }
        catch (MpvLibraryNotFoundException ex)
        {
            host.FrameReady -= OnFrameReady;
            Dispatcher.UIThread.Post(() => NativeLibraryMissing?.Invoke(this, ex));
        }
        catch (Exception ex)
        {
            host.FrameReady -= OnFrameReady;
            string message = ex.Message;
            Dispatcher.UIThread.Post(() => RenderInitializationFailed?.Invoke(this, message));
        }
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        Interlocked.Exchange(ref _frameRequested, 0);

        IMpvRenderHost? host = _renderHost;
        if (host is null || !host.IsInitialized)
        {
            return;
        }

        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        int pixelWidth = (int)Math.Round(Bounds.Width * scaling);
        int pixelHeight = (int)Math.Round(Bounds.Height * scaling);

        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            return;
        }

        host.Render(fb, pixelWidth, pixelHeight);
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        IMpvRenderHost? host = _renderHost;
        if (host is not null)
        {
            host.FrameReady -= OnFrameReady;
            host.Deinitialize();
        }

        base.OnOpenGlDeinit(gl);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BoundsProperty && _renderHost?.IsInitialized == true)
        {
            RequestNextFrameRendering();
        }
    }

    private void OnFrameReady(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _frameRequested, 1) == 0)
        {
            Dispatcher.UIThread.Post(RequestNextFrameRendering, DispatcherPriority.Render);
        }
    }
}
