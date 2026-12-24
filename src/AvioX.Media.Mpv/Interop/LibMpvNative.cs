using System.Runtime.InteropServices;

namespace AvioX.Media.Mpv.Interop;

internal static unsafe partial class LibMpvNative
{
    private const string LibraryName = "libmpv-2";

    public const string OpenGlApiType = "opengl";

    public const string D3D11ApiType = "d3d11";

    public const string SwApiType = "sw";

    public const ulong MinimumD3D11ClientApiVersion = (2UL << 16) | 6UL;

    [LibraryImport(LibraryName, EntryPoint = "mpv_client_api_version")]
    public static partial ulong ClientApiVersion();

    [LibraryImport(LibraryName, EntryPoint = "mpv_create")]
    public static partial nint Create();

    [LibraryImport(LibraryName, EntryPoint = "mpv_initialize")]
    public static partial int Initialize(nint ctx);

    [LibraryImport(LibraryName, EntryPoint = "mpv_terminate_destroy")]
    public static partial void TerminateDestroy(nint ctx);

    [LibraryImport(LibraryName, EntryPoint = "mpv_wakeup")]
    public static partial void Wakeup(nint ctx);

    [LibraryImport(LibraryName, EntryPoint = "mpv_error_string")]
    public static partial nint ErrorStringPtr(int error);

    [LibraryImport(LibraryName, EntryPoint = "mpv_free")]
    public static partial void Free(nint data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_free_node_contents")]
    public static partial void FreeNodeContents(ref MpvNode node);

    [LibraryImport(LibraryName, EntryPoint = "mpv_set_option_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetOptionString(nint ctx, string name, string data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_set_property_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetPropertyString(nint ctx, string name, string data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_get_property_string", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint GetPropertyStringRaw(nint ctx, string name);

    [LibraryImport(LibraryName, EntryPoint = "mpv_set_property_async", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int SetPropertyAsync(nint ctx, ulong replyUserData, string name, MpvFormat format, nint data);

    [LibraryImport(LibraryName, EntryPoint = "mpv_observe_property", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int ObserveProperty(nint ctx, ulong replyUserData, string name, MpvFormat format);

    [LibraryImport(LibraryName, EntryPoint = "mpv_command_async")]
    public static partial int CommandAsyncRaw(nint ctx, ulong replyUserData, nint* args);

    [LibraryImport(LibraryName, EntryPoint = "mpv_wait_event")]
    public static partial nint WaitEvent(nint ctx, double timeoutSeconds);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_create")]
    public static partial int RenderContextCreate(out nint res, nint mpv, MpvRenderParam* parameters);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_set_update_callback")]
    public static partial void RenderContextSetUpdateCallback(nint ctx, nint callback, nint callbackCtx);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_update")]
    public static partial ulong RenderContextUpdate(nint ctx);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_render")]
    public static partial int RenderContextRender(nint ctx, MpvRenderParam* parameters);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_report_swap")]
    public static partial void RenderContextReportSwap(nint ctx);

    [LibraryImport(LibraryName, EntryPoint = "mpv_render_context_free")]
    public static partial void RenderContextFree(nint ctx);

    public static string? GetPropertyString(nint ctx, string name)
    {
        nint ptr = GetPropertyStringRaw(ctx, name);
        if (ptr == nint.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(ptr);
        }
        finally
        {
            Free(ptr);
        }
    }

    public static string GetErrorString(int error)
    {
        nint ptr = ErrorStringPtr(error);
        return ptr != nint.Zero
            ? Marshal.PtrToStringUTF8(ptr) ?? $"libmpv error {error}"
            : $"libmpv error {error}";
    }

    /// <summary>
    /// Invokes mpv_command_async strictly via a UTF-8 argv array (never string-formatted commands).
    /// </summary>
    public static int CommandAsync(nint ctx, ulong replyUserData, ReadOnlySpan<string> args)
    {
        nint[] nativeArgs = new nint[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                nativeArgs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            }

            nativeArgs[args.Length] = nint.Zero;

            fixed (nint* ptr = nativeArgs)
            {
                return CommandAsyncRaw(ctx, replyUserData, ptr);
            }
        }
        finally
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (nativeArgs[i] != nint.Zero)
                {
                    Marshal.ZeroFreeCoTaskMemUTF8(nativeArgs[i]);
                }
            }
        }
    }
}
