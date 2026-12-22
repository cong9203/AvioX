using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using AvioX.Media.Mpv;

namespace AvioX.App.Controls;

public sealed class MpvVideoView : OpenGlControlBase
{
    private readonly Action _requestNextFrameAction;
    private IMpvRenderHost? _renderHost;
    private TopLevel? _attachedTopLevel;
    private GlRenderStateHelper? _glState;
    private OffscreenVideoFbo? _offscreenFbo;
    private double _cachedRenderScaling = 1.0;
    private int _frameRequested;
    private int _forceNextMpvRender;
    private volatile bool _isDeinitialized;

    public MpvVideoView()
    {
        _requestNextFrameAction = RequestNextFrameIfActive;
    }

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

    /// <summary>
    /// Synchronizes cached DPI scaling and requests an immediate + next-render-pass frame so
    /// fullscreen/bounds transitions never display a stale cropped or stretched video frame.
    /// </summary>
    public void RequestImmediateRedraw()
    {
        if (_isDeinitialized || _renderHost?.IsInitialized != true)
        {
            return;
        }

        if (_attachedTopLevel is not null && _attachedTopLevel.RenderScaling > 0.0)
        {
            _cachedRenderScaling = _attachedTopLevel.RenderScaling;
        }

        Interlocked.Exchange(ref _forceNextMpvRender, 1);
        RequestNextFrameRendering();
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isDeinitialized && _renderHost?.IsInitialized == true)
            {
                RequestNextFrameRendering();
            }
        }, DispatcherPriority.Render);
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        base.OnOpenGlInit(gl);

        _isDeinitialized = false;
        Interlocked.Exchange(ref _frameRequested, 0);
        Interlocked.Exchange(ref _forceNextMpvRender, 1);

        _offscreenFbo?.Release();
        _glState = new GlRenderStateHelper(gl);
        _offscreenFbo = new OffscreenVideoFbo(_glState);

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
            Dispatcher.UIThread.Post(_requestNextFrameAction, DispatcherPriority.Render);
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

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachTopLevelScaling();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachTopLevelScaling();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        Interlocked.Exchange(ref _frameRequested, 0);

        IMpvRenderHost? host = _renderHost;
        if (host is null || !host.IsInitialized)
        {
            return;
        }

        if (_attachedTopLevel is not null && _attachedTopLevel.RenderScaling > 0.0)
        {
            _cachedRenderScaling = _attachedTopLevel.RenderScaling;
        }

        double scaling = _cachedRenderScaling > 0.0 ? _cachedRenderScaling : 1.0;
        int pixelWidth = (int)Math.Round(Bounds.Width * scaling);
        int pixelHeight = (int)Math.Round(Bounds.Height * scaling);

        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            return;
        }

        bool mpvHasUpdate = host.ShouldRenderFrame();
        bool forceRedraw = Interlocked.Exchange(ref _forceNextMpvRender, 0) != 0;

        GlRenderStateHelper? glState = _glState;
        OffscreenVideoFbo? offscreenFbo = _offscreenFbo;

        if (glState is not null &&
            offscreenFbo is not null &&
            offscreenFbo.EnsureSize(pixelWidth, pixelHeight, out bool fboRecreated))
        {
            if (MpvRenderDecision.ShouldInvokeMpvRender(mpvHasUpdate, fboRecreated, forceRedraw))
            {
                glState.ResetStateForMpv();
                offscreenFbo.BindForRender(pixelWidth, pixelHeight);
                host.Render(offscreenFbo.FramebufferId, pixelWidth, pixelHeight);
            }

            glState.ResetStateForBlit();
            offscreenFbo.BlitTo(fb, pixelWidth, pixelHeight);
            return;
        }

        // Defensive fallback if offscreen FBO allocation failed.
        glState?.ResetStateForMpv();
        glState?.BindFramebuffer(GlRenderStateHelper.GlFramebuffer, unchecked((uint)fb));
        gl.Viewport(0, 0, pixelWidth, pixelHeight);
        host.Render(fb, pixelWidth, pixelHeight);
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _isDeinitialized = true;
        Interlocked.Exchange(ref _frameRequested, 0);
        Interlocked.Exchange(ref _forceNextMpvRender, 0);

        _offscreenFbo?.Release();
        _offscreenFbo = null;
        _glState = null;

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
        if (_isDeinitialized)
        {
            return;
        }

        if (Interlocked.Exchange(ref _frameRequested, 1) == 0)
        {
            Dispatcher.UIThread.Post(_requestNextFrameAction, DispatcherPriority.Render);
        }
    }

    private void RequestNextFrameIfActive()
    {
        if (_isDeinitialized || _renderHost?.IsInitialized != true)
        {
            Interlocked.Exchange(ref _frameRequested, 0);
            return;
        }

        RequestNextFrameRendering();
    }

    private void AttachTopLevelScaling()
    {
        DetachTopLevelScaling();
        _attachedTopLevel = TopLevel.GetTopLevel(this);
        if (_attachedTopLevel is not null)
        {
            _cachedRenderScaling = _attachedTopLevel.RenderScaling;
            _attachedTopLevel.ScalingChanged += OnTopLevelScalingChanged;
        }
    }

    private void DetachTopLevelScaling()
    {
        if (_attachedTopLevel is not null)
        {
            _attachedTopLevel.ScalingChanged -= OnTopLevelScalingChanged;
            _attachedTopLevel = null;
        }
    }

    private void OnTopLevelScalingChanged(object? sender, EventArgs e)
    {
        if (_attachedTopLevel is not null)
        {
            _cachedRenderScaling = _attachedTopLevel.RenderScaling;
            RequestImmediateRedraw();
        }
    }
}
