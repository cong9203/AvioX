using System.Text;
using Avalonia.OpenGL;

namespace AvioX.App.Controls;

/// <summary>
/// OpenGL / OpenGL ES feature flags derived from the active Avalonia GL context version.
/// </summary>
public readonly record struct GlRenderCapabilities(
    bool IsOpenGlEs,
    bool SupportsPixelUnpackBuffer,
    bool SupportsUnpackRowAndSkip,
    bool SupportsBlitFramebuffer)
{
    public static GlRenderCapabilities FromVersion(GlVersion version)
    {
        bool isEs = version.Type == GlProfileType.OpenGLES;
        bool isDesktopGl = version.Type == GlProfileType.OpenGL;
        bool isEs3OrHigher = isEs && version.Major >= 3;

        bool supportsPbo = (isDesktopGl && (version.Major > 2 || (version.Major == 2 && version.Minor >= 1))) ||
            isEs3OrHigher;
        bool supportsUnpackRowAndSkip = isDesktopGl || isEs3OrHigher;
        bool supportsBlit = (isDesktopGl && version.Major >= 3) || isEs3OrHigher;

        return new GlRenderCapabilities(
            IsOpenGlEs: isEs,
            SupportsPixelUnpackBuffer: supportsPbo,
            SupportsUnpackRowAndSkip: supportsUnpackRowAndSkip,
            SupportsBlitFramebuffer: supportsBlit);
    }
}

/// <summary>
/// Pure decision helper determining whether libmpv needs to render a new frame into the offscreen FBO.
/// </summary>
public static class MpvRenderDecision
{
    public static bool ShouldInvokeMpvRender(
        bool mpvHasFrameUpdate,
        bool offscreenFboRecreated,
        bool explicitRedrawRequested)
    {
        return mpvHasFrameUpdate || offscreenFboRecreated || explicitRedrawRequested;
    }
}

/// <summary>
/// Safe cross-backend (ANGLE OpenGL ES &amp; WGL Desktop GL) wrapper for resetting dirty Skia GL state
/// and managing offscreen FBO / blit operations via resolved GL function pointers.
/// </summary>
internal sealed unsafe class GlRenderStateHelper
{
    public const int GlScissorTest = 0x0C11;
    public const int GlStencilTest = 0x0B90;
    public const int GlDepthTest = 0x0B71;
    public const int GlCullFace = 0x0B44;
    public const int GlDither = 0x0BD0;
    public const int GlBlend = 0x0BE2;

    public const int GlPixelUnpackBuffer = 0x88EC;
    public const int GlUnpackRowLength = 0x0CF2;
    public const int GlUnpackSkipRows = 0x0CF3;
    public const int GlUnpackSkipPixels = 0x0CF4;
    public const int GlUnpackAlignment = 0x0CF5;

    public const int GlFramebuffer = 0x8D40;
    public const int GlReadFramebuffer = 0x8CA8;
    public const int GlDrawFramebuffer = 0x8CA9;
    public const int GlColorAttachment0 = 0x8CE0;
    public const int GlFramebufferComplete = 0x8CD5;

    public const int GlTexture2D = 0x0DE1;
    public const int GlTexture0 = 0x84C0;
    public const int GlRgba = 0x1908;
    public const int GlRgba8 = 0x8058;
    public const int GlUnsignedByte = 0x1401;
    public const int GlTextureMinFilter = 0x2801;
    public const int GlTextureMagFilter = 0x2800;
    public const int GlTextureWrapS = 0x2802;
    public const int GlTextureWrapT = 0x2803;
    public const int GlNearest = 0x2600;
    public const int GlClampToEdge = 0x812F;
    public const uint GlColorBufferBit = 0x00004000;

    public const int GlArrayBuffer = 0x8892;
    public const int GlStaticDraw = 0x88E4;
    public const int GlFloat = 0x1406;
    public const int GlTriangleStrip = 0x0005;
    public const int GlVertexShader = 0x8B31;
    public const int GlFragmentShader = 0x8B30;
    public const int GlCompileStatus = 0x8B81;
    public const int GlLinkStatus = 0x8B82;

    private readonly delegate* unmanaged[Stdcall]<int, void> _glDisable;
    private readonly delegate* unmanaged[Stdcall]<byte, byte, byte, byte, void> _glColorMask;
    private readonly delegate* unmanaged[Stdcall]<int, int, void> _glPixelStorei;
    private readonly delegate* unmanaged[Stdcall]<int, uint, void> _glBindBuffer;
    private readonly delegate* unmanaged[Stdcall]<int, int, int, int, void> _glViewport;
    private readonly delegate* unmanaged[Stdcall]<uint> _glGetError;

    private readonly delegate* unmanaged[Stdcall]<int, uint*, void> _glGenFramebuffers;
    private readonly delegate* unmanaged[Stdcall]<int, uint, void> _glBindFramebuffer;
    private readonly delegate* unmanaged[Stdcall]<int, uint*, void> _glDeleteFramebuffers;
    private readonly delegate* unmanaged[Stdcall]<int, int, int, uint, int, void> _glFramebufferTexture2D;
    private readonly delegate* unmanaged[Stdcall]<int, int> _glCheckFramebufferStatus;
    private readonly delegate* unmanaged[Stdcall]<int, int, int, int, int, int, int, int, uint, int, void> _glBlitFramebuffer;

    private readonly delegate* unmanaged[Stdcall]<int, uint*, void> _glGenTextures;
    private readonly delegate* unmanaged[Stdcall]<int, uint, void> _glBindTexture;
    private readonly delegate* unmanaged[Stdcall]<int, uint*, void> _glDeleteTextures;
    private readonly delegate* unmanaged[Stdcall]<int, void> _glActiveTexture;
    private readonly delegate* unmanaged[Stdcall]<int, int, int, int, int, int, int, int, void*, void> _glTexImage2D;
    private readonly delegate* unmanaged[Stdcall]<int, int, int, void> _glTexParameteri;

    private readonly delegate* unmanaged[Stdcall]<int, uint> _glCreateShader;
    private readonly delegate* unmanaged[Stdcall]<uint, int, byte**, int*, void> _glShaderSource;
    private readonly delegate* unmanaged[Stdcall]<uint, void> _glCompileShader;
    private readonly delegate* unmanaged[Stdcall]<uint, int, int*, void> _glGetShaderiv;
    private readonly delegate* unmanaged[Stdcall]<uint, void> _glDeleteShader;
    private readonly delegate* unmanaged[Stdcall]<uint> _glCreateProgram;
    private readonly delegate* unmanaged[Stdcall]<uint, uint, void> _glAttachShader;
    private readonly delegate* unmanaged[Stdcall]<uint, uint, byte*, void> _glBindAttribLocation;
    private readonly delegate* unmanaged[Stdcall]<uint, void> _glLinkProgram;
    private readonly delegate* unmanaged[Stdcall]<uint, int, int*, void> _glGetProgramiv;
    private readonly delegate* unmanaged[Stdcall]<uint, void> _glDeleteProgram;
    private readonly delegate* unmanaged[Stdcall]<uint, void> _glUseProgram;
    private readonly delegate* unmanaged[Stdcall]<uint, byte*, int> _glGetUniformLocation;
    private readonly delegate* unmanaged[Stdcall]<int, int, void> _glUniform1i;
    private readonly delegate* unmanaged[Stdcall]<int, uint*, void> _glGenBuffers;
    private readonly delegate* unmanaged[Stdcall]<int, nint, void*, int, void> _glBufferData;
    private readonly delegate* unmanaged[Stdcall]<int, uint*, void> _glDeleteBuffers;
    private readonly delegate* unmanaged[Stdcall]<uint, void> _glEnableVertexAttribArray;
    private readonly delegate* unmanaged[Stdcall]<uint, void> _glDisableVertexAttribArray;
    private readonly delegate* unmanaged[Stdcall]<uint, int, int, byte, int, void*, void> _glVertexAttribPointer;
    private readonly delegate* unmanaged[Stdcall]<int, int, int, void> _glDrawArrays;

    public GlRenderStateHelper(GlInterface gl)
    {
        ArgumentNullException.ThrowIfNull(gl);

        Capabilities = GlRenderCapabilities.FromVersion(gl.ContextInfo.Version);

        _glDisable = (delegate* unmanaged[Stdcall]<int, void>)Resolve(gl, "glDisable");
        _glColorMask = (delegate* unmanaged[Stdcall]<byte, byte, byte, byte, void>)Resolve(gl, "glColorMask");
        _glPixelStorei = (delegate* unmanaged[Stdcall]<int, int, void>)Resolve(gl, "glPixelStorei");
        _glBindBuffer = (delegate* unmanaged[Stdcall]<int, uint, void>)Resolve(gl, "glBindBuffer");
        _glViewport = (delegate* unmanaged[Stdcall]<int, int, int, int, void>)Resolve(gl, "glViewport");
        _glGetError = (delegate* unmanaged[Stdcall]<uint>)Resolve(gl, "glGetError");

        _glGenFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Resolve(gl, "glGenFramebuffers");
        _glBindFramebuffer = (delegate* unmanaged[Stdcall]<int, uint, void>)Resolve(gl, "glBindFramebuffer");
        _glDeleteFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Resolve(gl, "glDeleteFramebuffers");
        _glFramebufferTexture2D = (delegate* unmanaged[Stdcall]<int, int, int, uint, int, void>)Resolve(gl, "glFramebufferTexture2D");
        _glCheckFramebufferStatus = (delegate* unmanaged[Stdcall]<int, int>)Resolve(gl, "glCheckFramebufferStatus");
        _glBlitFramebuffer = (delegate* unmanaged[Stdcall]<int, int, int, int, int, int, int, int, uint, int, void>)Resolve(gl, "glBlitFramebuffer");

        _glGenTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)Resolve(gl, "glGenTextures");
        _glBindTexture = (delegate* unmanaged[Stdcall]<int, uint, void>)Resolve(gl, "glBindTexture");
        _glDeleteTextures = (delegate* unmanaged[Stdcall]<int, uint*, void>)Resolve(gl, "glDeleteTextures");
        _glActiveTexture = (delegate* unmanaged[Stdcall]<int, void>)Resolve(gl, "glActiveTexture");
        _glTexImage2D = (delegate* unmanaged[Stdcall]<int, int, int, int, int, int, int, int, void*, void>)Resolve(gl, "glTexImage2D");
        _glTexParameteri = (delegate* unmanaged[Stdcall]<int, int, int, void>)Resolve(gl, "glTexParameteri");

        _glCreateShader = (delegate* unmanaged[Stdcall]<int, uint>)Resolve(gl, "glCreateShader");
        _glShaderSource = (delegate* unmanaged[Stdcall]<uint, int, byte**, int*, void>)Resolve(gl, "glShaderSource");
        _glCompileShader = (delegate* unmanaged[Stdcall]<uint, void>)Resolve(gl, "glCompileShader");
        _glGetShaderiv = (delegate* unmanaged[Stdcall]<uint, int, int*, void>)Resolve(gl, "glGetShaderiv");
        _glDeleteShader = (delegate* unmanaged[Stdcall]<uint, void>)Resolve(gl, "glDeleteShader");
        _glCreateProgram = (delegate* unmanaged[Stdcall]<uint>)Resolve(gl, "glCreateProgram");
        _glAttachShader = (delegate* unmanaged[Stdcall]<uint, uint, void>)Resolve(gl, "glAttachShader");
        _glBindAttribLocation = (delegate* unmanaged[Stdcall]<uint, uint, byte*, void>)Resolve(gl, "glBindAttribLocation");
        _glLinkProgram = (delegate* unmanaged[Stdcall]<uint, void>)Resolve(gl, "glLinkProgram");
        _glGetProgramiv = (delegate* unmanaged[Stdcall]<uint, int, int*, void>)Resolve(gl, "glGetProgramiv");
        _glDeleteProgram = (delegate* unmanaged[Stdcall]<uint, void>)Resolve(gl, "glDeleteProgram");
        _glUseProgram = (delegate* unmanaged[Stdcall]<uint, void>)Resolve(gl, "glUseProgram");
        _glGetUniformLocation = (delegate* unmanaged[Stdcall]<uint, byte*, int>)Resolve(gl, "glGetUniformLocation");
        _glUniform1i = (delegate* unmanaged[Stdcall]<int, int, void>)Resolve(gl, "glUniform1i");
        _glGenBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Resolve(gl, "glGenBuffers");
        _glBufferData = (delegate* unmanaged[Stdcall]<int, nint, void*, int, void>)Resolve(gl, "glBufferData");
        _glDeleteBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Resolve(gl, "glDeleteBuffers");
        _glEnableVertexAttribArray = (delegate* unmanaged[Stdcall]<uint, void>)Resolve(gl, "glEnableVertexAttribArray");
        _glDisableVertexAttribArray = (delegate* unmanaged[Stdcall]<uint, void>)Resolve(gl, "glDisableVertexAttribArray");
        _glVertexAttribPointer = (delegate* unmanaged[Stdcall]<uint, int, int, byte, int, void*, void>)Resolve(gl, "glVertexAttribPointer");
        _glDrawArrays = (delegate* unmanaged[Stdcall]<int, int, int, void>)Resolve(gl, "glDrawArrays");
    }

    public GlRenderCapabilities Capabilities { get; }

    public bool CanCreateOffscreenFbo =>
        _glGenFramebuffers != null &&
        _glBindFramebuffer != null &&
        _glDeleteFramebuffers != null &&
        _glFramebufferTexture2D != null &&
        _glCheckFramebufferStatus != null &&
        _glGenTextures != null &&
        _glBindTexture != null &&
        _glDeleteTextures != null &&
        _glTexImage2D != null &&
        _glTexParameteri != null;

    public bool CanBlitFramebuffer =>
        Capabilities.SupportsBlitFramebuffer &&
        _glBindFramebuffer != null &&
        _glBlitFramebuffer != null;

    public bool CanDrawTexturedQuad =>
        _glCreateShader != null &&
        _glShaderSource != null &&
        _glCompileShader != null &&
        _glGetShaderiv != null &&
        _glDeleteShader != null &&
        _glCreateProgram != null &&
        _glAttachShader != null &&
        _glBindAttribLocation != null &&
        _glLinkProgram != null &&
        _glGetProgramiv != null &&
        _glDeleteProgram != null &&
        _glUseProgram != null &&
        _glGetUniformLocation != null &&
        _glUniform1i != null &&
        _glGenBuffers != null &&
        _glBindBuffer != null &&
        _glBufferData != null &&
        _glDeleteBuffers != null &&
        _glEnableVertexAttribArray != null &&
        _glDisableVertexAttribArray != null &&
        _glVertexAttribPointer != null &&
        _glDrawArrays != null &&
        _glBindTexture != null;

    /// <summary>
    /// Resets OpenGL/GLES states that Avalonia's Skia backend can leave dirty on the shared context
    /// right before invoking libmpv (including pixel unpack state critical for libass OSD uploads).
    /// </summary>
    public void ResetStateForMpv()
    {
        ResetRasterAndBlendState();
        ResetPixelUnpackState();
    }

    /// <summary>
    /// Resets raster, mask, and blend states right before blitting the offscreen FBO into Avalonia's FBO.
    /// </summary>
    public void ResetStateForBlit()
    {
        ResetRasterAndBlendState();
    }

    public void ResetPixelUnpackState()
    {
        if (Capabilities.SupportsPixelUnpackBuffer && _glBindBuffer != null)
        {
            _glBindBuffer(GlPixelUnpackBuffer, 0);
        }

        if (_glPixelStorei != null)
        {
            _glPixelStorei(GlUnpackAlignment, 4);

            if (Capabilities.SupportsUnpackRowAndSkip)
            {
                _glPixelStorei(GlUnpackRowLength, 0);
                _glPixelStorei(GlUnpackSkipRows, 0);
                _glPixelStorei(GlUnpackSkipPixels, 0);
            }
        }
    }

    public void ClearErrors()
    {
        if (_glGetError == null)
        {
            return;
        }

        for (int i = 0; i < 8; i++)
        {
            if (_glGetError() == 0)
            {
                break;
            }
        }
    }

    public void Viewport(int x, int y, int width, int height)
    {
        if (_glViewport != null)
        {
            _glViewport(x, y, width, height);
        }
    }

    public uint GenFramebuffer()
    {
        uint id = 0;
        if (_glGenFramebuffers != null)
        {
            _glGenFramebuffers(1, &id);
        }

        return id;
    }

    public void BindFramebuffer(int target, uint framebufferId)
    {
        if (_glBindFramebuffer != null)
        {
            _glBindFramebuffer(target, framebufferId);
        }
    }

    public void DeleteFramebuffer(uint framebufferId)
    {
        if (framebufferId != 0 && _glDeleteFramebuffers != null)
        {
            _glDeleteFramebuffers(1, &framebufferId);
        }
    }

    public void FramebufferTexture2D(int target, int attachment, int textarget, uint texture, int level)
    {
        if (_glFramebufferTexture2D != null)
        {
            _glFramebufferTexture2D(target, attachment, textarget, texture, level);
        }
    }

    public int CheckFramebufferStatus(int target)
    {
        return _glCheckFramebufferStatus != null ? _glCheckFramebufferStatus(target) : 0;
    }

    public void BlitFramebuffer(
        int srcX0,
        int srcY0,
        int srcX1,
        int srcY1,
        int dstX0,
        int dstY0,
        int dstX1,
        int dstY1,
        uint mask,
        int filter)
    {
        if (_glBlitFramebuffer != null)
        {
            _glBlitFramebuffer(srcX0, srcY0, srcX1, srcY1, dstX0, dstY0, dstX1, dstY1, mask, filter);
        }
    }

    public uint GenTexture()
    {
        uint id = 0;
        if (_glGenTextures != null)
        {
            _glGenTextures(1, &id);
        }

        return id;
    }

    public void ActiveTexture(int textureUnit)
    {
        if (_glActiveTexture != null)
        {
            _glActiveTexture(textureUnit);
        }
    }

    public void BindTexture(int target, uint textureId)
    {
        if (_glBindTexture != null)
        {
            _glBindTexture(target, textureId);
        }
    }

    public void DeleteTexture(uint textureId)
    {
        if (textureId != 0 && _glDeleteTextures != null)
        {
            _glDeleteTextures(1, &textureId);
        }
    }

    public void TexImage2DNull(int target, int level, int internalFormat, int width, int height, int format, int type)
    {
        if (_glTexImage2D != null)
        {
            _glTexImage2D(target, level, internalFormat, width, height, 0, format, type, null);
        }
    }

    public void TexParameteri(int target, int pname, int param)
    {
        if (_glTexParameteri != null)
        {
            _glTexParameteri(target, pname, param);
        }
    }

    public uint CompileShader(int shaderType, string source)
    {
        if (_glCreateShader == null || _glShaderSource == null || _glCompileShader == null || _glGetShaderiv == null)
        {
            return 0;
        }

        uint shader = _glCreateShader(shaderType);
        if (shader == 0)
        {
            return 0;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(source);
        int length = utf8.Length;
        fixed (byte* srcPtr = utf8)
        {
            byte* ptr = srcPtr;
            _glShaderSource(shader, 1, &ptr, &length);
        }

        _glCompileShader(shader);

        int compiled = 0;
        _glGetShaderiv(shader, GlCompileStatus, &compiled);
        if (compiled == 0)
        {
            DeleteShader(shader);
            return 0;
        }

        return shader;
    }

    public void DeleteShader(uint shader)
    {
        if (shader != 0 && _glDeleteShader != null)
        {
            _glDeleteShader(shader);
        }
    }

    public uint LinkQuadProgram(uint vertexShader, uint fragmentShader)
    {
        if (_glCreateProgram == null || _glAttachShader == null || _glBindAttribLocation == null ||
            _glLinkProgram == null || _glGetProgramiv == null)
        {
            return 0;
        }

        uint program = _glCreateProgram();
        if (program == 0)
        {
            return 0;
        }

        _glAttachShader(program, vertexShader);
        _glAttachShader(program, fragmentShader);

        ReadOnlySpan<byte> posName = "aPos\0"u8;
        ReadOnlySpan<byte> uvName = "aUv\0"u8;
        fixed (byte* posPtr = posName)
        fixed (byte* uvPtr = uvName)
        {
            _glBindAttribLocation(program, 0, posPtr);
            _glBindAttribLocation(program, 1, uvPtr);
        }

        _glLinkProgram(program);

        int linked = 0;
        _glGetProgramiv(program, GlLinkStatus, &linked);
        if (linked == 0)
        {
            DeleteProgram(program);
            return 0;
        }

        return program;
    }

    public void DeleteProgram(uint program)
    {
        if (program != 0 && _glDeleteProgram != null)
        {
            _glDeleteProgram(program);
        }
    }

    public void UseProgram(uint program)
    {
        if (_glUseProgram != null)
        {
            _glUseProgram(program);
        }
    }

    public int GetUniformLocation(uint program, ReadOnlySpan<byte> nullTerminatedName)
    {
        if (_glGetUniformLocation == null)
        {
            return -1;
        }

        fixed (byte* ptr = nullTerminatedName)
        {
            return _glGetUniformLocation(program, ptr);
        }
    }

    public void Uniform1i(int location, int value)
    {
        if (location >= 0 && _glUniform1i != null)
        {
            _glUniform1i(location, value);
        }
    }

    public uint CreateStaticFloatBuffer(ReadOnlySpan<float> data)
    {
        if (_glGenBuffers == null || _glBindBuffer == null || _glBufferData == null)
        {
            return 0;
        }

        uint buffer = 0;
        _glGenBuffers(1, &buffer);
        if (buffer == 0)
        {
            return 0;
        }

        _glBindBuffer(GlArrayBuffer, buffer);
        fixed (float* ptr = data)
        {
            _glBufferData(GlArrayBuffer, data.Length * sizeof(float), ptr, GlStaticDraw);
        }

        _glBindBuffer(GlArrayBuffer, 0);
        return buffer;
    }

    public void BindArrayBuffer(uint buffer)
    {
        if (_glBindBuffer != null)
        {
            _glBindBuffer(GlArrayBuffer, buffer);
        }
    }

    public void DeleteBuffer(uint buffer)
    {
        if (buffer != 0 && _glDeleteBuffers != null)
        {
            _glDeleteBuffers(1, &buffer);
        }
    }

    public void DrawTexturedQuad(uint program, int samplerUniform, uint vbo, uint textureId)
    {
        if (_glUseProgram == null || _glBindBuffer == null || _glEnableVertexAttribArray == null ||
            _glDisableVertexAttribArray == null || _glVertexAttribPointer == null || _glDrawArrays == null)
        {
            return;
        }

        _glUseProgram(program);
        ActiveTexture(GlTexture0);
        BindTexture(GlTexture2D, textureId);
        Uniform1i(samplerUniform, 0);

        _glBindBuffer(GlArrayBuffer, vbo);
        const int stride = 4 * sizeof(float);
        _glEnableVertexAttribArray(0);
        _glVertexAttribPointer(0, 2, GlFloat, 0, stride, null);
        _glEnableVertexAttribArray(1);
        _glVertexAttribPointer(1, 2, GlFloat, 0, stride, (void*)(2 * sizeof(float)));

        _glDrawArrays(GlTriangleStrip, 0, 4);

        _glDisableVertexAttribArray(1);
        _glDisableVertexAttribArray(0);
        _glBindBuffer(GlArrayBuffer, 0);
        BindTexture(GlTexture2D, 0);
        _glUseProgram(0);
    }

    private void ResetRasterAndBlendState()
    {
        if (_glDisable != null)
        {
            _glDisable(GlScissorTest);
            _glDisable(GlStencilTest);
            _glDisable(GlDepthTest);
            _glDisable(GlCullFace);
            _glDisable(GlDither);
            _glDisable(GlBlend);
        }

        if (_glColorMask != null)
        {
            _glColorMask(1, 1, 1, 1);
        }
    }

    private static nint Resolve(GlInterface gl, string name)
    {
        try
        {
            return gl.GetProcAddress(name);
        }
        catch
        {
            return nint.Zero;
        }
    }
}
