namespace AvioX.App.Controls;

/// <summary>
/// Dedicated offscreen framebuffer + color texture that isolates libmpv rendering from Avalonia's
/// shared swapchain FBO, preventing redundant libmpv/libass re-renders on UI repaints.
/// </summary>
internal sealed class OffscreenVideoFbo
{
    private readonly GlRenderStateHelper _gl;

    private uint _fboId;
    private uint _textureId;
    private int _width;
    private int _height;

    private uint _quadProgram;
    private int _quadSamplerLocation = -1;
    private uint _quadVbo;
    private bool _quadInitAttempted;
    private bool _disposed;

    public OffscreenVideoFbo(GlRenderStateHelper gl)
    {
        ArgumentNullException.ThrowIfNull(gl);
        _gl = gl;
    }

    public int FramebufferId => unchecked((int)_fboId);

    /// <summary>
    /// Ensures the offscreen FBO and color texture match the requested physical viewport dimensions.
    /// Recreates resources only on initial allocation or resize.
    /// </summary>
    public bool EnsureSize(int width, int height, out bool recreated)
    {
        recreated = false;

        if (_disposed || width <= 0 || height <= 0 || !_gl.CanCreateOffscreenFbo)
        {
            return false;
        }

        if (_fboId != 0 && _textureId != 0 && _width == width && _height == height)
        {
            return true;
        }

        ReleaseFboResources();
        _gl.ClearErrors();
        _gl.ResetPixelUnpackState();

        uint texture = _gl.GenTexture();
        uint fbo = _gl.GenFramebuffer();
        if (texture == 0 || fbo == 0)
        {
            _gl.DeleteTexture(texture);
            _gl.DeleteFramebuffer(fbo);
            return false;
        }

        int internalFormat = _gl.Capabilities.IsOpenGlEs && !_gl.Capabilities.SupportsUnpackRowAndSkip
            ? GlRenderStateHelper.GlRgba
            : GlRenderStateHelper.GlRgba8;

        _gl.ActiveTexture(GlRenderStateHelper.GlTexture0);
        _gl.BindTexture(GlRenderStateHelper.GlTexture2D, texture);
        _gl.TexParameteri(GlRenderStateHelper.GlTexture2D, GlRenderStateHelper.GlTextureMinFilter, GlRenderStateHelper.GlNearest);
        _gl.TexParameteri(GlRenderStateHelper.GlTexture2D, GlRenderStateHelper.GlTextureMagFilter, GlRenderStateHelper.GlNearest);
        _gl.TexParameteri(GlRenderStateHelper.GlTexture2D, GlRenderStateHelper.GlTextureWrapS, GlRenderStateHelper.GlClampToEdge);
        _gl.TexParameteri(GlRenderStateHelper.GlTexture2D, GlRenderStateHelper.GlTextureWrapT, GlRenderStateHelper.GlClampToEdge);
        _gl.TexImage2DNull(
            GlRenderStateHelper.GlTexture2D,
            level: 0,
            internalFormat,
            width,
            height,
            GlRenderStateHelper.GlRgba,
            GlRenderStateHelper.GlUnsignedByte);
        _gl.BindTexture(GlRenderStateHelper.GlTexture2D, 0);

        _gl.BindFramebuffer(GlRenderStateHelper.GlFramebuffer, fbo);
        _gl.FramebufferTexture2D(
            GlRenderStateHelper.GlFramebuffer,
            GlRenderStateHelper.GlColorAttachment0,
            GlRenderStateHelper.GlTexture2D,
            texture,
            level: 0);

        int status = _gl.CheckFramebufferStatus(GlRenderStateHelper.GlFramebuffer);
        _gl.BindFramebuffer(GlRenderStateHelper.GlFramebuffer, 0);

        if (status != GlRenderStateHelper.GlFramebufferComplete)
        {
            _gl.DeleteFramebuffer(fbo);
            _gl.DeleteTexture(texture);
            return false;
        }

        _fboId = fbo;
        _textureId = texture;
        _width = width;
        _height = height;
        recreated = true;
        return true;
    }

    public void BindForRender(int width, int height)
    {
        if (_fboId == 0)
        {
            return;
        }

        _gl.BindFramebuffer(GlRenderStateHelper.GlFramebuffer, _fboId);
        _gl.Viewport(0, 0, width, height);
    }

    public void BlitTo(int targetFramebufferId, int width, int height)
    {
        if (_fboId == 0 || _textureId == 0 || width <= 0 || height <= 0)
        {
            return;
        }

        uint targetFb = unchecked((uint)targetFramebufferId);

        if (_gl.CanBlitFramebuffer)
        {
            _gl.BindFramebuffer(GlRenderStateHelper.GlReadFramebuffer, _fboId);
            _gl.BindFramebuffer(GlRenderStateHelper.GlDrawFramebuffer, targetFb);
            _gl.BlitFramebuffer(
                0,
                0,
                width,
                height,
                0,
                0,
                width,
                height,
                GlRenderStateHelper.GlColorBufferBit,
                GlRenderStateHelper.GlNearest);
            _gl.BindFramebuffer(GlRenderStateHelper.GlFramebuffer, targetFb);
            _gl.Viewport(0, 0, width, height);
            return;
        }

        if (EnsureQuadFallback())
        {
            _gl.BindFramebuffer(GlRenderStateHelper.GlFramebuffer, targetFb);
            _gl.Viewport(0, 0, width, height);
            _gl.DrawTexturedQuad(_quadProgram, _quadSamplerLocation, _quadVbo, _textureId);
            return;
        }

        _gl.BindFramebuffer(GlRenderStateHelper.GlFramebuffer, targetFb);
        _gl.Viewport(0, 0, width, height);
    }

    /// <summary>
    /// Releases all OpenGL framebuffer, texture, shader, and buffer objects on the active GL thread.
    /// </summary>
    public void Release()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseFboResources();
        ReleaseQuadResources();
    }

    private bool EnsureQuadFallback()
    {
        if (_quadProgram != 0 && _quadVbo != 0)
        {
            return true;
        }

        if (_quadInitAttempted || !_gl.CanDrawTexturedQuad)
        {
            return false;
        }

        _quadInitAttempted = true;

        string vertexSource = _gl.Capabilities.IsOpenGlEs
            ? "#version 100\nattribute vec2 aPos;\nattribute vec2 aUv;\nvarying vec2 vUv;\nvoid main(){ vUv = aUv; gl_Position = vec4(aPos, 0.0, 1.0); }\n"
            : "#version 120\nattribute vec2 aPos;\nattribute vec2 aUv;\nvarying vec2 vUv;\nvoid main(){ vUv = aUv; gl_Position = vec4(aPos, 0.0, 1.0); }\n";

        string fragmentSource = _gl.Capabilities.IsOpenGlEs
            ? "#version 100\nprecision mediump float;\nvarying vec2 vUv;\nuniform sampler2D uTex;\nvoid main(){ gl_FragColor = texture2D(uTex, vUv); }\n"
            : "#version 120\nvarying vec2 vUv;\nuniform sampler2D uTex;\nvoid main(){ gl_FragColor = texture2D(uTex, vUv); }\n";

        uint vs = _gl.CompileShader(GlRenderStateHelper.GlVertexShader, vertexSource);
        uint fs = _gl.CompileShader(GlRenderStateHelper.GlFragmentShader, fragmentSource);
        if (vs == 0 || fs == 0)
        {
            _gl.DeleteShader(vs);
            _gl.DeleteShader(fs);
            return false;
        }

        uint program = _gl.LinkQuadProgram(vs, fs);
        _gl.DeleteShader(vs);
        _gl.DeleteShader(fs);
        if (program == 0)
        {
            return false;
        }

        ReadOnlySpan<float> quadVertices =
        [
            -1.0f, -1.0f, 0.0f, 0.0f,
             1.0f, -1.0f, 1.0f, 0.0f,
            -1.0f,  1.0f, 0.0f, 1.0f,
             1.0f,  1.0f, 1.0f, 1.0f
        ];

        uint vbo = _gl.CreateStaticFloatBuffer(quadVertices);
        if (vbo == 0)
        {
            _gl.DeleteProgram(program);
            return false;
        }

        _quadProgram = program;
        _quadSamplerLocation = _gl.GetUniformLocation(program, "uTex\0"u8);
        _quadVbo = vbo;
        return true;
    }

    private void ReleaseFboResources()
    {
        if (_fboId != 0)
        {
            _gl.DeleteFramebuffer(_fboId);
            _fboId = 0;
        }

        if (_textureId != 0)
        {
            _gl.DeleteTexture(_textureId);
            _textureId = 0;
        }

        _width = 0;
        _height = 0;
    }

    private void ReleaseQuadResources()
    {
        if (_quadProgram != 0)
        {
            _gl.DeleteProgram(_quadProgram);
            _quadProgram = 0;
        }

        if (_quadVbo != 0)
        {
            _gl.DeleteBuffer(_quadVbo);
            _quadVbo = 0;
        }

        _quadSamplerLocation = -1;
    }
}
