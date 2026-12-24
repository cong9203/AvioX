using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using AvioX.Core.Abstractions;
using AvioX.Core.Controllers;
using AvioX.Core.Formatting;
using AvioX.Core.Models;
using AvioX.Media.Mpv.Interop;

namespace AvioX.Media.Mpv;

public sealed unsafe class MpvMediaEngine : IMediaEngine, IMpvRenderHost
{
    private const double PositionEmitIntervalMs = 50.0;

    private readonly ISettingsStore _settingsStore;
    private int _activeRenderingBackend;
    private readonly Lock _lifecycleLock = new();
    private readonly Lock _renderLock = new();

    private MpvHandle? _mpvHandle;
    private MpvRenderContextHandle? _renderContext;
    private Thread? _eventThread;

    // Pinned delegate fields kept alive for the entire lifetime of MpvRenderContextHandle.
    private Func<string, nint>? _managedGetProcAddress;
    private MpvGetProcAddressDelegate? _nativeGetProcAddressDelegate;
    private MpvRenderUpdateCallbackDelegate? _nativeRenderUpdateDelegate;

    private volatile bool _isInitialized;
    private volatile bool _shuttingDown;
    private volatile bool _disposing;
    private volatile bool _disposed;
    private volatile bool _nativeLibraryMissing;

    private PlaybackState _state = PlaybackState.Idle;
    private IMediaSource? _currentSource;
    private TimeSpan _position = TimeSpan.Zero;
    private TimeSpan _duration = TimeSpan.Zero;
    private double _volume = 100.0;
    private bool _isMuted;
    private double _speed = 1.0;
    private (int Width, int Height) _videoSize = (0, 0);
    private (int Width, int Height) _videoDisplaySize = (0, 0);
    private int _videoRotation;
    private string? _videoGamma;
    private string? _videoPrimaries;
    private double _videoSigPeak;
    private bool _isHdrContent;
    private string? _mediaTitle;
    private string? _engineVersion;
    private bool _isHardwareDecodingActive;
    private string? _activeHardwareDecoder;
    private long _renderedFrameCount;
    private int _redrawRequested;
    private IReadOnlyList<MediaTrack> _tracks = Array.Empty<MediaTrack>();
    private IReadOnlyList<ChapterInfo> _chapters = Array.Empty<ChapterInfo>();

    private bool _mpvPaused;
    private bool _mpvCoreIdle = true;
    private bool _mpvEofReached;
    private bool _hasActiveFile;
    private bool _isLoadingFile;
    private bool _stableVolumeApplied;
    private volatile bool _isSubtitleVisible = true;
    private bool _horizontalFlipApplied;
    private string? _appliedHorizontalFlipShaderPath;
    private long _lastPositionEmitTimestamp;
    private double _lastEmittedPositionSeconds = double.NaN;

    public MpvMediaEngine(ISettingsStore settingsStore, RenderingBackend activeRenderingBackend = RenderingBackend.D3D11)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        _settingsStore = settingsStore;
        _activeRenderingBackend = (int)activeRenderingBackend;

        AppSettings initialSettings = _settingsStore.Current.Normalize();
        _volume = initialSettings.Volume;
        _isMuted = initialSettings.IsMuted;
    }

    public bool IsInitialized => _isInitialized;

    public RenderingBackend ActiveRenderingBackend => (RenderingBackend)Volatile.Read(ref _activeRenderingBackend);

    public PlaybackState State => _state;

    public IMediaSource? CurrentSource => _currentSource;

    public TimeSpan Position => _position;

    public TimeSpan Duration => _duration;

    public double Volume => _volume;

    public bool IsMuted => _isMuted;

    public double Speed => _speed;

    public (int Width, int Height) VideoSize => _videoSize;

    public (int Width, int Height) VideoDisplaySize
    {
        get
        {
            (int dw, int dh) = _videoDisplaySize;
            if (dw > 0 && dh > 0)
            {
                return (dw, dh);
            }

            (int w, int h) = _videoSize;
            return AvioX.Core.Controllers.ThumbnailLayoutCalculator.ApplyRotation(w, h, _videoRotation);
        }
    }

    public int VideoWidth => _videoSize.Width;

    public int VideoHeight => _videoSize.Height;

    public bool IsHdrContent => _isHdrContent;

    public string? MediaTitle => _mediaTitle;

    public bool IsHardwareDecodingActive => _isHardwareDecodingActive;

    public string? ActiveHardwareDecoder => _activeHardwareDecoder;

    public long RenderedFrameCount => Volatile.Read(ref _renderedFrameCount);

    public string? EngineVersion => _engineVersion;

    public bool IsSubtitleVisible => _isSubtitleVisible;

    public IReadOnlyList<MediaTrack> Tracks => _tracks;

    public IReadOnlyList<ChapterInfo> Chapters => _chapters;

    public event EventHandler? FrameReady;
    public event EventHandler? RenderInitialized;
    public event EventHandler<PlaybackState>? StateChanged;
    public event EventHandler<TimeSpan>? PositionChanged;
    public event EventHandler<TimeSpan>? DurationChanged;
    public event EventHandler<double>? VolumeChanged;
    public event EventHandler<bool>? MuteChanged;
    public event EventHandler<double>? SpeedChanged;
    public event EventHandler<IReadOnlyList<MediaTrack>>? TracksChanged;
    public event EventHandler<IReadOnlyList<ChapterInfo>>? ChaptersChanged;
    public event EventHandler<(int Width, int Height)>? VideoSizeChanged;
    public event EventHandler? VideoInfoChanged;
    public event EventHandler<string?>? MediaTitleChanged;
    public event EventHandler<bool>? HardwareDecodingChanged;
    public event EventHandler<bool>? SubtitleVisibilityChanged;
    public event EventHandler<string>? PlaybackError;

    public void Initialize(Func<string, nint> getProcAddress)
    {
        ArgumentNullException.ThrowIfNull(getProcAddress);

        if (_disposed || _disposing || _shuttingDown)
        {
            return;
        }

        EnsureEngineCreated();

        bool initializedNow = false;
        lock (_renderLock)
        {
            if (_isInitialized || _mpvHandle is null || _mpvHandle.IsInvalid)
            {
                return;
            }

            _managedGetProcAddress = getProcAddress;
            _nativeGetProcAddressDelegate = OnGetProcAddress;
            _nativeRenderUpdateDelegate = OnRenderUpdateCallback;

            nint apiTypePtr = Marshal.StringToCoTaskMemUTF8(LibMpvNative.OpenGlApiType);
            try
            {
                MpvOpenGlInitParams glInitParams = new()
                {
                    GetProcAddress = Marshal.GetFunctionPointerForDelegate(_nativeGetProcAddressDelegate),
                    GetProcAddressCtx = nint.Zero
                };

                MpvRenderParam* renderParams = stackalloc MpvRenderParam[3];
                renderParams[0] = new MpvRenderParam
                {
                    Type = MpvRenderParamType.ApiType,
                    Data = apiTypePtr
                };
                renderParams[1] = new MpvRenderParam
                {
                    Type = MpvRenderParamType.OpenGlInitParams,
                    Data = (nint)(&glInitParams)
                };
                renderParams[2] = new MpvRenderParam
                {
                    Type = MpvRenderParamType.Invalid,
                    Data = nint.Zero
                };

                int status = LibMpvNative.RenderContextCreate(
                    out nint renderCtxPtr,
                    _mpvHandle.DangerousGetHandle(),
                    renderParams);

                if (status < 0 || renderCtxPtr == nint.Zero)
                {
                    throw new InvalidOperationException(
                        $"Failed to create libmpv OpenGL render context: {LibMpvNative.GetErrorString(status)}");
                }

                _renderContext = new MpvRenderContextHandle(renderCtxPtr);

                nint updateCallbackPtr = Marshal.GetFunctionPointerForDelegate(_nativeRenderUpdateDelegate);
                LibMpvNative.RenderContextSetUpdateCallback(renderCtxPtr, updateCallbackPtr, nint.Zero);

                _isInitialized = true;
                initializedNow = true;
            }
            finally
            {
                Marshal.ZeroFreeCoTaskMemUTF8(apiTypePtr);
            }
        }

        if (initializedNow && !_disposing && !_shuttingDown)
        {
            RenderInitialized?.Invoke(this, EventArgs.Empty);
            RequestRedraw();
        }
    }

    public void InitializeD3D11(nint d3d11Device)
    {
        if (d3d11Device == nint.Zero)
        {
            throw new ArgumentException("D3D11 device pointer cannot be null.", nameof(d3d11Device));
        }

        if (_disposed || _disposing || _shuttingDown)
        {
            return;
        }

        EnsureEngineCreated();

        ulong apiVersion = LibMpvNative.ClientApiVersion();
        if (apiVersion < LibMpvNative.MinimumD3D11ClientApiVersion)
        {
            ulong major = apiVersion >> 16;
            ulong minor = apiVersion & 0xFFFF;
            throw new NotSupportedException(
                $"libmpv client API {major}.{minor} does not support MPV_RENDER_API_TYPE_D3D11 (requires 2.6+ / mpv 0.42.0+).");
        }

        bool initializedNow = false;
        lock (_renderLock)
        {
            if (_isInitialized || _mpvHandle is null || _mpvHandle.IsInvalid)
            {
                return;
            }

            _managedGetProcAddress = null;
            _nativeGetProcAddressDelegate = null;
            _nativeRenderUpdateDelegate = OnRenderUpdateCallback;

            nint apiTypePtr = Marshal.StringToCoTaskMemUTF8(LibMpvNative.D3D11ApiType);
            try
            {
                MpvD3D11InitParams d3d11InitParams = new()
                {
                    Device = d3d11Device
                };

                MpvRenderParam* renderParams = stackalloc MpvRenderParam[3];
                renderParams[0] = new MpvRenderParam
                {
                    Type = MpvRenderParamType.ApiType,
                    Data = apiTypePtr
                };
                renderParams[1] = new MpvRenderParam
                {
                    Type = MpvRenderParamType.D3D11InitParams,
                    Data = (nint)(&d3d11InitParams)
                };
                renderParams[2] = new MpvRenderParam
                {
                    Type = MpvRenderParamType.Invalid,
                    Data = nint.Zero
                };

                int status = LibMpvNative.RenderContextCreate(
                    out nint renderCtxPtr,
                    _mpvHandle.DangerousGetHandle(),
                    renderParams);

                if (status < 0 || renderCtxPtr == nint.Zero)
                {
                    _nativeRenderUpdateDelegate = null;
                    throw new InvalidOperationException(
                        $"Failed to create libmpv D3D11 render context: {LibMpvNative.GetErrorString(status)}");
                }

                _renderContext = new MpvRenderContextHandle(renderCtxPtr);

                nint updateCallbackPtr = Marshal.GetFunctionPointerForDelegate(_nativeRenderUpdateDelegate);
                LibMpvNative.RenderContextSetUpdateCallback(renderCtxPtr, updateCallbackPtr, nint.Zero);

                _isInitialized = true;
                initializedNow = true;
            }
            finally
            {
                Marshal.ZeroFreeCoTaskMemUTF8(apiTypePtr);
            }
        }

        if (initializedNow && !_disposing && !_shuttingDown)
        {
            RenderInitialized?.Invoke(this, EventArgs.Empty);
            RequestRedraw();
        }
    }

    public bool ShouldRenderFrame()
    {
        if (!_isInitialized || _disposing || _shuttingDown)
        {
            return false;
        }

        lock (_renderLock)
        {
            if (_renderContext is null || _renderContext.IsInvalid || _renderContext.IsClosed)
            {
                return false;
            }

            nint ctx = _renderContext.DangerousGetHandle();
            ulong updateFlags = LibMpvNative.RenderContextUpdate(ctx);
            bool hasFrameUpdate = (updateFlags & (ulong)MpvRenderUpdateFlag.Frame) != 0;
            if (hasFrameUpdate)
            {
                Interlocked.Increment(ref _renderedFrameCount);
            }

            bool explicitRedraw = Interlocked.Exchange(ref _redrawRequested, 0) != 0;
            return hasFrameUpdate || explicitRedraw;
        }
    }

    public void Render(int framebufferId, int width, int height)
    {
        if (!_isInitialized || _disposing || _shuttingDown || width <= 0 || height <= 0)
        {
            return;
        }

        lock (_renderLock)
        {
            if (_renderContext is null || _renderContext.IsInvalid || _renderContext.IsClosed)
            {
                return;
            }

            nint ctx = _renderContext.DangerousGetHandle();

            // Do NOT pass MPV_RENDER_PARAM_SKIP_RENDERING or call mpv_render_context_report_swap here
            // because MPV_RENDER_PARAM_ADVANCED_CONTROL is not enabled and unconditional ReportSwap
            // breaks libmpv frame/subtitle pacing.
            MpvOpenGlFbo fbo = new()
            {
                Fbo = framebufferId,
                W = width,
                H = height,
                InternalFormat = 0
            };

            int flipY = 1;
            int blockForTargetTime = 0;

            MpvRenderParam* renderParams = stackalloc MpvRenderParam[4];
            renderParams[0] = new MpvRenderParam
            {
                Type = MpvRenderParamType.OpenGlFbo,
                Data = (nint)(&fbo)
            };
            renderParams[1] = new MpvRenderParam
            {
                Type = MpvRenderParamType.FlipY,
                Data = (nint)(&flipY)
            };
            renderParams[2] = new MpvRenderParam
            {
                Type = MpvRenderParamType.BlockForTargetTime,
                Data = (nint)(&blockForTargetTime)
            };
            renderParams[3] = new MpvRenderParam
            {
                Type = MpvRenderParamType.Invalid,
                Data = nint.Zero
            };

            _ = LibMpvNative.RenderContextRender(ctx, renderParams);
        }
    }

    public void RenderD3D11(nint d3d11Texture2D)
    {
        if (!_isInitialized || _disposing || _shuttingDown || d3d11Texture2D == nint.Zero)
        {
            return;
        }

        lock (_renderLock)
        {
            if (_renderContext is null || _renderContext.IsInvalid || _renderContext.IsClosed)
            {
                return;
            }

            nint ctx = _renderContext.DangerousGetHandle();

            // D3D11 textures use top-left origin matching PlatformGraphicsExternalImageProperties.TopLeftOrigin = true.
            MpvD3D11Fbo fbo = new()
            {
                Tex = d3d11Texture2D
            };

            int blockForTargetTime = 0;

            MpvRenderParam* renderParams = stackalloc MpvRenderParam[3];
            renderParams[0] = new MpvRenderParam
            {
                Type = MpvRenderParamType.D3D11Fbo,
                Data = (nint)(&fbo)
            };
            renderParams[1] = new MpvRenderParam
            {
                Type = MpvRenderParamType.BlockForTargetTime,
                Data = (nint)(&blockForTargetTime)
            };
            renderParams[2] = new MpvRenderParam
            {
                Type = MpvRenderParamType.Invalid,
                Data = nint.Zero
            };

            _ = LibMpvNative.RenderContextRender(ctx, renderParams);
        }
    }

    public void NotifyBackendFallback(RenderingBackend fallbackBackend)
    {
        RenderingBackend normalized = Enum.IsDefined(fallbackBackend)
            ? fallbackBackend
            : RenderingBackend.Angle;

        RenderingBackend previous = (RenderingBackend)Interlocked.Exchange(
            ref _activeRenderingBackend,
            (int)normalized);

        if (previous == normalized)
        {
            return;
        }

        Trace.WriteLine(
            $"[AvioX.Mpv] Active rendering backend switched via fallback: {previous} -> {normalized}.");

        if (TryGetNativeHandle(out nint ctx))
        {
            AppSettings settings = _settingsStore.Current.Normalize();
            string hwdec = MpvOptionBuilder.ResolveHardwareDecodingOption(settings.HardwareDecodingMode, normalized);
            _ = LibMpvNative.SetPropertyString(ctx, "hwdec", hwdec);
        }
    }

    public void RequestRedraw()
    {
        if (_isInitialized && !_disposing && !_shuttingDown)
        {
            Interlocked.Exchange(ref _redrawRequested, 1);
            FrameReady?.Invoke(this, EventArgs.Empty);
        }
    }

    public void BeginShutdown()
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;

        MpvHandle? mpv = _mpvHandle;
        if (mpv is not null && !mpv.IsInvalid && !mpv.IsClosed)
        {
            nint ctx = mpv.DangerousGetHandle();
            try
            {
                _ = LibMpvNative.CommandAsync(ctx, 0, ["stop"]);
                _ = LibMpvNative.CommandAsync(ctx, 0, ["quit"]);
                LibMpvNative.Wakeup(ctx);
            }
            catch (DllNotFoundException)
            {
                // Ignore during shutdown if native library was never available.
            }
        }
    }

    public void Deinitialize()
    {
        lock (_renderLock)
        {
            _isInitialized = false;
            Interlocked.Exchange(ref _redrawRequested, 0);

            if (_renderContext is not null)
            {
                _renderContext.Dispose();
                _renderContext = null;
            }

            _managedGetProcAddress = null;
            _nativeGetProcAddressDelegate = null;
            _nativeRenderUpdateDelegate = null;
        }
    }

    public Task LoadAsync(IMediaSource source, TimeSpan? startPosition = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureEngineCreated();

        nint ctx = GetNativeHandleOrThrow();
        _currentSource = source;
        _isLoadingFile = true;
        _hasActiveFile = true;
        _mpvEofReached = false;
        _lastEmittedPositionSeconds = double.NaN;
        ResetVideoMetadata();
        UpdateState(PlaybackState.Loading);

        IReadOnlyDictionary<string, string> sourceOptions = MpvOptionBuilder.BuildSourceOptions(source);
        foreach (KeyValuePair<string, string> option in sourceOptions)
        {
            _ = LibMpvNative.SetPropertyString(ctx, option.Key, option.Value);
        }

        string startArg = startPosition is { TotalSeconds: > 0 } pos
            ? pos.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)
            : "none";
        _ = LibMpvNative.SetPropertyString(ctx, "start", startArg);
        ClearAbLoopNative(ctx);
        ResetPerMediaNativeState(ctx, resetSubtitleVisibility: false);

        string target = source is LocalFileSource localFile
            ? localFile.FilePath
            : source.Uri.AbsoluteUri;

        // Strictly argv-only loadfile command (zero command-string formatting).
        int result = LibMpvNative.CommandAsync(ctx, 0, ["loadfile", target, "replace"]);
        if (result < 0)
        {
            string error = LibMpvNative.GetErrorString(result);
            _isLoadingFile = false;
            UpdateState(PlaybackState.Error);
            PlaybackError?.Invoke(this, $"Failed to load media: {error}");
            return Task.CompletedTask;
        }

        SetFlagPropertyAsync(ctx, "pause", false);
        return Task.CompletedTask;
    }

    public Task PlayAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        if (_mpvEofReached || _state == PlaybackState.Ended)
        {
            _ = LibMpvNative.CommandAsync(ctx, 0, ["seek", "0", "absolute"]);
        }

        SetFlagPropertyAsync(ctx, "pause", false);
        return Task.CompletedTask;
    }

    public Task PauseAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        SetFlagPropertyAsync(ctx, "pause", true);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        _hasActiveFile = false;
        _isLoadingFile = false;
        _currentSource = null;
        ResetVideoMetadata();
        ClearAbLoopNative(ctx);
        ResetPerMediaNativeState(ctx, resetSubtitleVisibility: true);
        _ = LibMpvNative.CommandAsync(ctx, 0, ["stop"]);
        UpdateState(PlaybackState.Idle);
        return Task.CompletedTask;
    }

    public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        double seconds = Math.Max(0.0, position.TotalSeconds);
        if (_duration > TimeSpan.Zero && seconds > _duration.TotalSeconds)
        {
            seconds = _duration.TotalSeconds;
        }

        _lastEmittedPositionSeconds = double.NaN;
        _ = LibMpvNative.CommandAsync(
            ctx,
            0,
            ["seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), "absolute"]);

        return Task.CompletedTask;
    }

    public Task SetVolumeAsync(double volumePercent, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        double maxVolume = _settingsStore.Current.Normalize().EffectiveMaxVolumePercent;
        double clamped = Math.Clamp(volumePercent, 0.0, maxVolume);

        if (!TryGetNativeHandle(out nint ctx))
        {
            _volume = clamped;
            VolumeChanged?.Invoke(this, clamped);
            return Task.CompletedTask;
        }

        SetDoublePropertyAsync(ctx, "volume", clamped);
        return Task.CompletedTask;
    }

    public Task SetMutedAsync(bool isMuted, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            _isMuted = isMuted;
            MuteChanged?.Invoke(this, isMuted);
            return Task.CompletedTask;
        }

        SetFlagPropertyAsync(ctx, "mute", isMuted);
        return Task.CompletedTask;
    }

    public Task SetSpeedAsync(double speed, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        double clamped = Math.Clamp(speed, 0.25, 4.0);

        if (!TryGetNativeHandle(out nint ctx))
        {
            _speed = clamped;
            SpeedChanged?.Invoke(this, clamped);
            return Task.CompletedTask;
        }

        SetDoublePropertyAsync(ctx, "speed", clamped);
        return Task.CompletedTask;
    }

    public Task SelectTrackAsync(TrackType trackType, int? trackId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        string propertyName = trackType switch
        {
            TrackType.Video => "vid",
            TrackType.Audio => "aid",
            TrackType.Subtitle => "sid",
            _ => throw new ArgumentOutOfRangeException(nameof(trackType), trackType, "Unsupported track type.")
        };

        string value = trackId is > 0
            ? trackId.Value.ToString(CultureInfo.InvariantCulture)
            : "no";

        _ = LibMpvNative.SetPropertyString(ctx, propertyName, value);
        return Task.CompletedTask;
    }

    public Task AddExternalSubtitleAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        string fullPath = Path.GetFullPath(filePath.Trim());

        // Strictly argv-only sub-add command (zero command-string formatting).
        int result = LibMpvNative.CommandAsync(ctx, 0, ["sub-add", fullPath, "select"]);
        if (result < 0)
        {
            PlaybackError?.Invoke(this, $"Failed to load subtitle: {LibMpvNative.GetErrorString(result)}");
        }

        return Task.CompletedTask;
    }

    public Task SetSubtitleScaleAsync(double scale, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        double minScale = AppSettings.MinPerVideoSubtitleScalePercent / 100.0;
        double maxScale = AppSettings.MaxPerVideoSubtitleScalePercent / 100.0;
        double clamped = double.IsNaN(scale) || double.IsInfinity(scale)
            ? 1.0
            : Math.Clamp(scale, minScale, maxScale);

        SetDoublePropertyAsync(ctx, "sub-scale", clamped);
        return Task.CompletedTask;
    }

    public Task SetSubtitlePositionAsync(int position, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        int clamped = Math.Clamp(position, AppSettings.MinSubtitlePosition, AppSettings.MaxSubtitlePosition);
        _ = LibMpvNative.SetPropertyString(ctx, "sub-pos", clamped.ToString(CultureInfo.InvariantCulture));
        return Task.CompletedTask;
    }

    public Task SetAbLoopAsync(TimeSpan? pointA, TimeSpan? pointB, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        string aValue = FormatAbLoopPoint(pointA);
        string bValue = FormatAbLoopPoint(pointB);
        _ = LibMpvNative.SetPropertyString(ctx, "ab-loop-a", aValue);
        _ = LibMpvNative.SetPropertyString(ctx, "ab-loop-b", bValue);
        return Task.CompletedTask;
    }

    public Task StepFrameAsync(bool forward, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        _lastEmittedPositionSeconds = double.NaN;
        _ = LibMpvNative.CommandAsync(ctx, 0, MpvOptionBuilder.BuildFrameStepCommandArgs(forward));
        return Task.CompletedTask;
    }

    public Task SetVideoTransformAsync(VideoTransformState transform, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transform);
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        VideoTransformState normalized = transform.Normalize();
        _ = LibMpvNative.SetPropertyString(
            ctx,
            "video-rotate",
            normalized.RotationDegrees.ToString(CultureInfo.InvariantCulture));
        _ = LibMpvNative.SetPropertyString(
            ctx,
            "video-aspect-override",
            VideoTransformState.ToMpvAspectRatioOverride(normalized.AspectRatio));
        SetDoublePropertyAsync(ctx, "panscan", VideoTransformState.ToMpvPanscan(normalized.ZoomMode));

        ApplyHorizontalFlipShader(ctx, normalized.IsHorizontallyFlipped);
        return Task.CompletedTask;
    }

    public Task SelectSecondarySubtitleTrackAsync(int? trackId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        string value = trackId is > 0
            ? trackId.Value.ToString(CultureInfo.InvariantCulture)
            : "no";

        _ = LibMpvNative.SetPropertyString(ctx, "secondary-sid", value);
        return Task.CompletedTask;
    }

    public Task SetSubtitleVisibilityAsync(bool isVisible, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _isSubtitleVisible = isVisible;

        if (!TryGetNativeHandle(out nint ctx))
        {
            SubtitleVisibilityChanged?.Invoke(this, isVisible);
            return Task.CompletedTask;
        }

        SetFlagPropertyAsync(ctx, "sub-visibility", isVisible);
        return Task.CompletedTask;
    }

    public Task SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        double minSeconds = SyncDelayState.MinSubtitleDelayMilliseconds / 1000.0;
        double maxSeconds = SyncDelayState.MaxSubtitleDelayMilliseconds / 1000.0;
        double clamped = double.IsNaN(seconds) || double.IsInfinity(seconds)
            ? 0.0
            : Math.Clamp(seconds, minSeconds, maxSeconds);

        SetDoublePropertyAsync(ctx, "sub-delay", clamped);
        return Task.CompletedTask;
    }

    public Task SetAudioDelayAsync(double seconds, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        double minSeconds = SyncDelayState.MinAudioDelayMilliseconds / 1000.0;
        double maxSeconds = SyncDelayState.MaxAudioDelayMilliseconds / 1000.0;
        double clamped = double.IsNaN(seconds) || double.IsInfinity(seconds)
            ? 0.0
            : Math.Clamp(seconds, minSeconds, maxSeconds);

        SetDoublePropertyAsync(ctx, "audio-delay", clamped);
        return Task.CompletedTask;
    }

    public Task SetSubtitleMarginYAsync(int marginY, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        int clamped = Math.Clamp(marginY, 0, 300);
        _ = LibMpvNative.SetPropertyString(ctx, "sub-margin-y", clamped.ToString(CultureInfo.InvariantCulture));
        return Task.CompletedTask;
    }

    public Task ApplySettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryGetNativeHandle(out nint ctx))
        {
            return Task.CompletedTask;
        }

        AppSettings normalized = settings.Normalize();
        IReadOnlyDictionary<string, string> runtimeProps = MpvOptionBuilder.BuildRuntimeProperties(
            normalized,
            ActiveRenderingBackend);
        foreach (KeyValuePair<string, string> prop in runtimeProps)
        {
            _ = LibMpvNative.SetPropertyString(ctx, prop.Key, prop.Value);
        }

        if (_stableVolumeApplied != normalized.EnableStableVolume)
        {
            _ = LibMpvNative.CommandAsync(
                ctx,
                0,
                MpvOptionBuilder.BuildStableVolumeCommandArgs(normalized.EnableStableVolume));
            _stableVolumeApplied = normalized.EnableStableVolume;
        }

        int maxVolume = normalized.EffectiveMaxVolumePercent;
        if (_volume > maxVolume)
        {
            _volume = maxVolume;
            SetDoublePropertyAsync(ctx, "volume", maxVolume);
            VolumeChanged?.Invoke(this, maxVolume);
        }

        return Task.CompletedTask;
    }

    public PlaybackStatsSnapshot? GetPlaybackStats()
    {
        if (!TryGetNativeHandle(out nint ctx))
        {
            return null;
        }

        string? videoCodec = LibMpvNative.GetPropertyString(ctx, "video-format");
        if (string.IsNullOrWhiteSpace(videoCodec))
        {
            videoCodec = LibMpvNative.GetPropertyString(ctx, "video-codec");
        }

        string? hwdecCurrent = LibMpvNative.GetPropertyString(ctx, "hwdec-current");
        string? videoGamma = LibMpvNative.GetPropertyString(ctx, "video-params/gamma");
        string? toneMapping = LibMpvNative.GetPropertyString(ctx, "tone-mapping");
        string? hdrComputePeakRaw = LibMpvNative.GetPropertyString(ctx, "hdr-compute-peak");
        string? estimatedFpsRaw = LibMpvNative.GetPropertyString(ctx, "estimated-vf-fps");
        string? containerFpsRaw = LibMpvNative.GetPropertyString(ctx, "container-fps");
        string? droppedFramesRaw = LibMpvNative.GetPropertyString(ctx, "frame-drop-count");

        bool hdrComputePeak = !string.Equals(hdrComputePeakRaw?.Trim(), "no", StringComparison.OrdinalIgnoreCase);

        double? estimatedFps = double.TryParse(estimatedFpsRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double est)
            ? est
            : null;
        double? containerFps = double.TryParse(containerFpsRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double cont)
            ? cont
            : null;
        long? droppedFrames = long.TryParse(droppedFramesRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long dropped)
            ? dropped
            : null;

        (int videoWidth, int videoHeight) = _videoSize;

        return new PlaybackStatsSnapshot(
            VideoCodec: string.IsNullOrWhiteSpace(videoCodec) ? null : videoCodec.Trim(),
            VideoWidth: videoWidth,
            VideoHeight: videoHeight,
            HardwareDecoder: string.IsNullOrWhiteSpace(hwdecCurrent) ? null : hwdecCurrent.Trim(),
            IsHdr: _isHdrContent,
            VideoGamma: string.IsNullOrWhiteSpace(videoGamma) ? null : videoGamma.Trim(),
            ToneMapping: string.IsNullOrWhiteSpace(toneMapping) ? null : toneMapping.Trim(),
            HdrComputePeak: hdrComputePeak,
            EstimatedFps: estimatedFps,
            ContainerFps: containerFps,
            DroppedFrames: droppedFrames);
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _shuttingDown = true;
        _disposing = true;
        _disposed = true;

        MpvHandle? handleToDispose;
        Thread? eventThreadToJoin;

        lock (_lifecycleLock)
        {
            handleToDispose = _mpvHandle;
            _mpvHandle = null;
            eventThreadToJoin = _eventThread;
            _eventThread = null;
        }

        if (handleToDispose is not null && !handleToDispose.IsInvalid && !handleToDispose.IsClosed)
        {
            nint ctx = handleToDispose.DangerousGetHandle();
            try
            {
                _ = LibMpvNative.CommandAsync(ctx, 0, ["quit"]);
                LibMpvNative.Wakeup(ctx);
            }
            catch (DllNotFoundException)
            {
                // Ignore during shutdown if native library was never available.
            }
        }

        if (eventThreadToJoin is not null && eventThreadToJoin.IsAlive && eventThreadToJoin != Thread.CurrentThread)
        {
            _ = eventThreadToJoin.Join(millisecondsTimeout: 500);
        }

        // Ensure render context is released if Deinitialize was not already called on the GL thread.
        Deinitialize();

        return handleToDispose is not null
            ? new ValueTask(MpvTeardownHelper.DisposeHandleBoundedAsync(handleToDispose))
            : ValueTask.CompletedTask;
    }

    private void EnsureEngineCreated()
    {
        if (_nativeLibraryMissing)
        {
            throw MpvLibraryNotFoundException.CreateDefault();
        }

        if (_mpvHandle is not null && !_mpvHandle.IsInvalid)
        {
            return;
        }

        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed || _disposing, this);

            if (_nativeLibraryMissing)
            {
                throw MpvLibraryNotFoundException.CreateDefault();
            }

            if (_mpvHandle is not null && !_mpvHandle.IsInvalid)
            {
                return;
            }

            nint rawHandle;
            try
            {
                rawHandle = LibMpvNative.Create();
            }
            catch (DllNotFoundException ex)
            {
                _nativeLibraryMissing = true;
                throw MpvLibraryNotFoundException.CreateDefault(ex);
            }
            catch (BadImageFormatException ex)
            {
                _nativeLibraryMissing = true;
                throw MpvLibraryNotFoundException.CreateDefault(ex);
            }

            if (rawHandle == nint.Zero)
            {
                throw new InvalidOperationException("mpv_create() returned a null handle.");
            }

            MpvHandle handle = new(rawHandle);
            try
            {
                AppSettings initialSettings = _settingsStore.Current.Normalize();
                RenderingBackend activeBackend = ActiveRenderingBackend;
                IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildInitialOptions(
                    initialSettings,
                    activeBackend);
                if (options.TryGetValue("gpu-shader-cache-dir", out string? shaderCacheDir) &&
                    !string.IsNullOrWhiteSpace(shaderCacheDir))
                {
                    try
                    {
                        Directory.CreateDirectory(shaderCacheDir);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                    {
                        Trace.WriteLine($"[AvioX.Mpv] Failed to create shader cache directory '{shaderCacheDir}': {ex.Message}");
                    }
                }

                foreach (KeyValuePair<string, string> option in options)
                {
                    _ = LibMpvNative.SetOptionString(rawHandle, option.Key, option.Value);
                }

                Trace.WriteLine(
                    $"[AvioX.Mpv] Configured libmpv (backend={activeBackend}, hwdec={options["hwdec"]}).");

                _stableVolumeApplied = initialSettings.EnableStableVolume;
                _volume = initialSettings.Volume;
                _isMuted = initialSettings.IsMuted;

                int initResult = LibMpvNative.Initialize(rawHandle);
                if (initResult < 0)
                {
                    throw new InvalidOperationException(
                        $"mpv_initialize() failed: {LibMpvNative.GetErrorString(initResult)}");
                }

                string? rawVersion = LibMpvNative.GetPropertyString(rawHandle, "mpv-version");
                _engineVersion = MpvVersionFormatter.FormatVersion(rawVersion);

                ObserveProperties(rawHandle);
                _mpvHandle = handle;

                _eventThread = new Thread(EventLoop)
                {
                    IsBackground = true,
                    Name = "AvioX.MpvEvents"
                };
                _eventThread.Start(handle);
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }
    }

    private static void ObserveProperties(nint ctx)
    {
        _ = LibMpvNative.ObserveProperty(ctx, 1, "pause", MpvFormat.Flag);
        _ = LibMpvNative.ObserveProperty(ctx, 2, "time-pos", MpvFormat.Double);
        _ = LibMpvNative.ObserveProperty(ctx, 3, "duration", MpvFormat.Double);
        _ = LibMpvNative.ObserveProperty(ctx, 4, "volume", MpvFormat.Double);
        _ = LibMpvNative.ObserveProperty(ctx, 5, "mute", MpvFormat.Flag);
        _ = LibMpvNative.ObserveProperty(ctx, 6, "speed", MpvFormat.Double);
        _ = LibMpvNative.ObserveProperty(ctx, 7, "core-idle", MpvFormat.Flag);
        _ = LibMpvNative.ObserveProperty(ctx, 8, "eof-reached", MpvFormat.Flag);
        _ = LibMpvNative.ObserveProperty(ctx, 9, "track-list", MpvFormat.Node);
        _ = LibMpvNative.ObserveProperty(ctx, 10, "chapter-list", MpvFormat.Node);
        _ = LibMpvNative.ObserveProperty(ctx, 11, "video-params/w", MpvFormat.Int64);
        _ = LibMpvNative.ObserveProperty(ctx, 12, "video-params/h", MpvFormat.Int64);
        _ = LibMpvNative.ObserveProperty(ctx, 13, "media-title", MpvFormat.String);
        _ = LibMpvNative.ObserveProperty(ctx, 14, "hwdec-current", MpvFormat.String);
        _ = LibMpvNative.ObserveProperty(ctx, 15, "video-params/gamma", MpvFormat.String);
        _ = LibMpvNative.ObserveProperty(ctx, 16, "video-params/primaries", MpvFormat.String);
        _ = LibMpvNative.ObserveProperty(ctx, 17, "video-params/sig-peak", MpvFormat.Double);
        _ = LibMpvNative.ObserveProperty(ctx, 18, "sub-visibility", MpvFormat.Flag);
        _ = LibMpvNative.ObserveProperty(ctx, 19, "dwidth", MpvFormat.Int64);
        _ = LibMpvNative.ObserveProperty(ctx, 20, "dheight", MpvFormat.Int64);
        _ = LibMpvNative.ObserveProperty(ctx, 21, "video-params/rotate", MpvFormat.Int64);
    }

    private void EventLoop(object? state)
    {
        if (state is not MpvHandle handle)
        {
            return;
        }

        nint ctx = handle.DangerousGetHandle();

        while (!_disposing && !_shuttingDown)
        {
            nint eventPtr = LibMpvNative.WaitEvent(ctx, timeoutSeconds: 0.25);
            if (eventPtr == nint.Zero || _disposing || _shuttingDown)
            {
                continue;
            }

            MpvEvent mpvEvent = *(MpvEvent*)eventPtr;
            switch (mpvEvent.EventId)
            {
                case MpvEventId.None:
                    break;

                case MpvEventId.Shutdown:
                    return;

                case MpvEventId.StartFile:
                    _isLoadingFile = true;
                    _hasActiveFile = true;
                    _mpvEofReached = false;
                    UpdateState(PlaybackState.Loading);
                    break;

                case MpvEventId.FileLoaded:
                    _isLoadingFile = false;
                    _hasActiveFile = true;
                    RecomputePlaybackState();
                    RequestRedraw();
                    break;

                case MpvEventId.PlaybackRestart:
                    _isLoadingFile = false;
                    _lastEmittedPositionSeconds = double.NaN;
                    RecomputePlaybackState();
                    RequestRedraw();
                    break;

                case MpvEventId.EndFile:
                    HandleEndFile(mpvEvent.Data);
                    break;

                case MpvEventId.PropertyChange:
                    HandlePropertyChange(mpvEvent.Data);
                    break;
            }
        }
    }

    private void HandleEndFile(nint dataPtr)
    {
        _isLoadingFile = false;

        if (dataPtr == nint.Zero)
        {
            return;
        }

        MpvEventEndFile endFile = *(MpvEventEndFile*)dataPtr;
        switch (endFile.Reason)
        {
            case MpvEndFileReason.Eof:
                _mpvEofReached = true;
                UpdateState(PlaybackState.Ended);
                break;

            case MpvEndFileReason.Stop:
                _hasActiveFile = false;
                _position = TimeSpan.Zero;
                _duration = TimeSpan.Zero;
                ResetVideoMetadata();
                PositionChanged?.Invoke(this, TimeSpan.Zero);
                DurationChanged?.Invoke(this, TimeSpan.Zero);
                UpdateState(PlaybackState.Idle);
                break;

            case MpvEndFileReason.Error:
                _hasActiveFile = false;
                UpdateState(PlaybackState.Error);
                string message = LibMpvNative.GetErrorString(endFile.Error);
                PlaybackError?.Invoke(this, $"Playback failed: {message}");
                break;
        }
    }

    private void HandlePropertyChange(nint dataPtr)
    {
        if (dataPtr == nint.Zero)
        {
            return;
        }

        MpvEventProperty prop = *(MpvEventProperty*)dataPtr;
        if (prop.Name == nint.Zero)
        {
            return;
        }

        string? name = Marshal.PtrToStringUTF8(prop.Name);
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        switch (name)
        {
            case "pause" when prop.Format == MpvFormat.Flag && prop.Data != nint.Zero:
                _mpvPaused = *(int*)prop.Data != 0;
                RecomputePlaybackState();
                break;

            case "core-idle" when prop.Format == MpvFormat.Flag && prop.Data != nint.Zero:
                _mpvCoreIdle = *(int*)prop.Data != 0;
                RecomputePlaybackState();
                break;

            case "eof-reached" when prop.Format == MpvFormat.Flag && prop.Data != nint.Zero:
                _mpvEofReached = *(int*)prop.Data != 0;
                RecomputePlaybackState();
                break;

            case "time-pos" when prop.Format == MpvFormat.Double && prop.Data != nint.Zero:
                HandlePositionChange(*(double*)prop.Data);
                break;

            case "duration" when prop.Format == MpvFormat.Double && prop.Data != nint.Zero:
                double durationSeconds = *(double*)prop.Data;
                if (!double.IsNaN(durationSeconds) && !double.IsInfinity(durationSeconds) && durationSeconds >= 0)
                {
                    TimeSpan newDuration = TimeSpan.FromSeconds(durationSeconds);
                    _duration = newDuration;
                    DurationChanged?.Invoke(this, newDuration);
                }
                break;

            case "volume" when prop.Format == MpvFormat.Double && prop.Data != nint.Zero:
                double volume = *(double*)prop.Data;
                if (!double.IsNaN(volume) && !double.IsInfinity(volume))
                {
                    _volume = volume;
                    VolumeChanged?.Invoke(this, volume);
                }
                break;

            case "mute" when prop.Format == MpvFormat.Flag && prop.Data != nint.Zero:
                bool muted = *(int*)prop.Data != 0;
                _isMuted = muted;
                MuteChanged?.Invoke(this, muted);
                break;

            case "speed" when prop.Format == MpvFormat.Double && prop.Data != nint.Zero:
                double speed = *(double*)prop.Data;
                if (!double.IsNaN(speed) && !double.IsInfinity(speed) && speed > 0)
                {
                    _speed = speed;
                    SpeedChanged?.Invoke(this, speed);
                }
                break;

            case "track-list" when prop.Format == MpvFormat.Node && prop.Data != nint.Zero:
                IReadOnlyList<MediaTrack> tracks = MpvNodeParser.ParseTracks(prop.Data);
                _tracks = tracks;
                TracksChanged?.Invoke(this, tracks);
                break;

            case "chapter-list" when prop.Format == MpvFormat.Node && prop.Data != nint.Zero:
                IReadOnlyList<ChapterInfo> chapters = MpvNodeParser.ParseChapters(prop.Data);
                _chapters = chapters;
                ChaptersChanged?.Invoke(this, chapters);
                break;

            case "video-params/w":
                int newWidth = prop.Format == MpvFormat.Int64 && prop.Data != nint.Zero
                    ? (int)*(long*)prop.Data
                    : 0;
                UpdateVideoSize(newWidth, _videoSize.Height);
                break;

            case "video-params/h":
                int newHeight = prop.Format == MpvFormat.Int64 && prop.Data != nint.Zero
                    ? (int)*(long*)prop.Data
                    : 0;
                UpdateVideoSize(_videoSize.Width, newHeight);
                break;

            case "dwidth":
                int newDisplayWidth = prop.Format == MpvFormat.Int64 && prop.Data != nint.Zero
                    ? (int)*(long*)prop.Data
                    : 0;
                UpdateVideoDisplaySize(newDisplayWidth, _videoDisplaySize.Height);
                break;

            case "dheight":
                int newDisplayHeight = prop.Format == MpvFormat.Int64 && prop.Data != nint.Zero
                    ? (int)*(long*)prop.Data
                    : 0;
                UpdateVideoDisplaySize(_videoDisplaySize.Width, newDisplayHeight);
                break;

            case "video-params/rotate":
                int newRotation = prop.Format == MpvFormat.Int64 && prop.Data != nint.Zero
                    ? (int)*(long*)prop.Data
                    : 0;
                if (_videoRotation != newRotation)
                {
                    _videoRotation = newRotation;
                    if (!_shuttingDown && !_disposing)
                    {
                        VideoInfoChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
                break;

            case "video-params/gamma":
                string? gamma = prop.Format == MpvFormat.String && prop.Data != nint.Zero
                    ? Marshal.PtrToStringUTF8(*(nint*)prop.Data)
                    : null;
                UpdateVideoHdrMetadata(gamma, _videoPrimaries, _videoSigPeak);
                break;

            case "video-params/primaries":
                string? primaries = prop.Format == MpvFormat.String && prop.Data != nint.Zero
                    ? Marshal.PtrToStringUTF8(*(nint*)prop.Data)
                    : null;
                UpdateVideoHdrMetadata(_videoGamma, primaries, _videoSigPeak);
                break;

            case "video-params/sig-peak":
                double sigPeak = prop.Format == MpvFormat.Double && prop.Data != nint.Zero
                    ? *(double*)prop.Data
                    : 0.0;
                UpdateVideoHdrMetadata(_videoGamma, _videoPrimaries, sigPeak);
                break;

            case "media-title" when prop.Format == MpvFormat.String && prop.Data != nint.Zero:
                nint strPtr = *(nint*)prop.Data;
                string? title = strPtr != nint.Zero ? Marshal.PtrToStringUTF8(strPtr) : null;
                _mediaTitle = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
                MediaTitleChanged?.Invoke(this, _mediaTitle);
                break;

            case "hwdec-current":
                string? hwdecCurrent = prop.Format == MpvFormat.String && prop.Data != nint.Zero
                    ? Marshal.PtrToStringUTF8(*(nint*)prop.Data)
                    : null;
                string? normalizedHwdec = string.IsNullOrWhiteSpace(hwdecCurrent) ? null : hwdecCurrent.Trim();
                bool hwActive = MpvOptionBuilder.IsHardwareDecodingActiveValue(normalizedHwdec);
                if (!string.Equals(_activeHardwareDecoder, normalizedHwdec, StringComparison.Ordinal))
                {
                    _activeHardwareDecoder = normalizedHwdec;
                    Trace.WriteLine(
                        $"[AvioX.Mpv] hwdec-current={normalizedHwdec ?? "<none>"} (backend={ActiveRenderingBackend}, active={hwActive})");
                }

                if (_isHardwareDecodingActive != hwActive)
                {
                    _isHardwareDecodingActive = hwActive;
                    HardwareDecodingChanged?.Invoke(this, hwActive);
                }
                break;

            case "sub-visibility" when prop.Format == MpvFormat.Flag && prop.Data != nint.Zero:
                bool subVisible = *(int*)prop.Data != 0;
                if (_isSubtitleVisible != subVisible)
                {
                    _isSubtitleVisible = subVisible;
                    SubtitleVisibilityChanged?.Invoke(this, subVisible);
                }
                break;
        }
    }

    private void HandlePositionChange(double positionSeconds)
    {
        if (double.IsNaN(positionSeconds) || double.IsInfinity(positionSeconds) || positionSeconds < 0)
        {
            return;
        }

        TimeSpan position = TimeSpan.FromSeconds(positionSeconds);
        _position = position;

        long now = Stopwatch.GetTimestamp();
        double elapsedMs = Stopwatch.GetElapsedTime(_lastPositionEmitTimestamp, now).TotalMilliseconds;
        bool meaningfulDelta = double.IsNaN(_lastEmittedPositionSeconds) ||
            Math.Abs(positionSeconds - _lastEmittedPositionSeconds) >= 0.04;

        if (_lastPositionEmitTimestamp == 0 || (elapsedMs >= PositionEmitIntervalMs && meaningfulDelta))
        {
            _lastPositionEmitTimestamp = now;
            _lastEmittedPositionSeconds = positionSeconds;
            PositionChanged?.Invoke(this, position);
        }
    }

    private void UpdateVideoSize(int width, int height)
    {
        if (width == _videoSize.Width && height == _videoSize.Height)
        {
            return;
        }

        _videoSize = (width, height);
        if (!_shuttingDown && !_disposing)
        {
            if (width > 0 && height > 0)
            {
                VideoSizeChanged?.Invoke(this, _videoSize);
            }

            VideoInfoChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateVideoHdrMetadata(string? gamma, string? primaries, double sigPeak)
    {
        _videoGamma = gamma;
        _videoPrimaries = primaries;
        _videoSigPeak = sigPeak;

        bool nextIsHdr = VideoBadgeFormatter.IsHdrVideo(gamma, primaries, sigPeak);
        if (_isHdrContent == nextIsHdr)
        {
            return;
        }

        _isHdrContent = nextIsHdr;
        if (!_shuttingDown && !_disposing)
        {
            VideoInfoChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateVideoDisplaySize(int width, int height)
    {
        if (width == _videoDisplaySize.Width && height == _videoDisplaySize.Height)
        {
            return;
        }

        _videoDisplaySize = (width, height);
        if (!_shuttingDown && !_disposing)
        {
            VideoInfoChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ResetVideoMetadata()
    {
        bool changed = _videoSize.Width != 0 ||
                       _videoSize.Height != 0 ||
                       _videoDisplaySize.Width != 0 ||
                       _videoDisplaySize.Height != 0 ||
                       _videoRotation != 0 ||
                       _isHdrContent;
        _videoSize = (0, 0);
        _videoDisplaySize = (0, 0);
        _videoRotation = 0;
        _videoGamma = null;
        _videoPrimaries = null;
        _videoSigPeak = 0.0;
        _isHdrContent = false;

        if (changed && !_shuttingDown && !_disposing)
        {
            VideoInfoChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void RecomputePlaybackState()
    {
        PlaybackState next;
        if (!_hasActiveFile)
        {
            next = PlaybackState.Idle;
        }
        else if (_isLoadingFile)
        {
            next = PlaybackState.Loading;
        }
        else if (_mpvEofReached)
        {
            next = PlaybackState.Ended;
        }
        else if (_mpvPaused)
        {
            next = PlaybackState.Paused;
        }
        else if (_mpvCoreIdle)
        {
            next = PlaybackState.Buffering;
        }
        else
        {
            next = PlaybackState.Playing;
        }

        UpdateState(next);
    }

    private void UpdateState(PlaybackState next)
    {
        if (_state == next)
        {
            return;
        }

        _state = next;
        StateChanged?.Invoke(this, next);
    }

    private nint OnGetProcAddress(nint ctx, nint namePtr)
    {
        Func<string, nint>? resolver = _managedGetProcAddress;
        if (resolver is null || namePtr == nint.Zero)
        {
            return nint.Zero;
        }

        string? name = Marshal.PtrToStringUTF8(namePtr);
        return string.IsNullOrEmpty(name) ? nint.Zero : resolver(name);
    }

    private void OnRenderUpdateCallback(nint ctx)
    {
        if (!_disposing && !_shuttingDown && _isInitialized)
        {
            FrameReady?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool TryGetNativeHandle(out nint handle)
    {
        MpvHandle? mpv = _mpvHandle;
        if (mpv is not null && !mpv.IsInvalid && !mpv.IsClosed && !_disposing && !_shuttingDown)
        {
            handle = mpv.DangerousGetHandle();
            return true;
        }

        handle = nint.Zero;
        return false;
    }

    private nint GetNativeHandleOrThrow()
    {
        if (TryGetNativeHandle(out nint handle))
        {
            return handle;
        }

        throw new InvalidOperationException("libmpv engine handle is not initialized.");
    }

    private static void SetFlagPropertyAsync(nint ctx, string propertyName, bool value)
    {
        int flag = value ? 1 : 0;
        _ = LibMpvNative.SetPropertyAsync(ctx, 0, propertyName, MpvFormat.Flag, (nint)(&flag));
    }

    private static void SetDoublePropertyAsync(nint ctx, string propertyName, double value)
    {
        _ = LibMpvNative.SetPropertyAsync(ctx, 0, propertyName, MpvFormat.Double, (nint)(&value));
    }

    private static string FormatAbLoopPoint(TimeSpan? point)
    {
        if (point is null || point.Value < TimeSpan.Zero)
        {
            return "no";
        }

        double seconds = point.Value.TotalSeconds;
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0.0)
        {
            return "no";
        }

        return seconds.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static void ClearAbLoopNative(nint ctx)
    {
        _ = LibMpvNative.SetPropertyString(ctx, "ab-loop-a", "no");
        _ = LibMpvNative.SetPropertyString(ctx, "ab-loop-b", "no");
    }

    private void ResetPerMediaNativeState(nint ctx, bool resetSubtitleVisibility)
    {
        _ = LibMpvNative.SetPropertyString(ctx, "video-rotate", "0");
        _ = LibMpvNative.SetPropertyString(ctx, "video-aspect-override", "no");
        SetDoublePropertyAsync(ctx, "panscan", 0.0);
        ApplyHorizontalFlipShader(ctx, enabled: false);

        _ = LibMpvNative.SetPropertyString(ctx, "secondary-sid", "no");
        SetDoublePropertyAsync(ctx, "sub-delay", 0.0);
        SetDoublePropertyAsync(ctx, "audio-delay", 0.0);

        if (resetSubtitleVisibility)
        {
            _isSubtitleVisible = true;
            SetFlagPropertyAsync(ctx, "sub-visibility", true);
        }
    }

    private void ApplyHorizontalFlipShader(nint ctx, bool enabled)
    {
        if (enabled == _horizontalFlipApplied)
        {
            return;
        }

        if (enabled)
        {
            string shaderPath = EnsureHorizontalFlipShaderFile();
            _ = LibMpvNative.CommandAsync(
                ctx,
                0,
                MpvOptionBuilder.BuildHorizontalFlipShaderCommandArgs(enabled: true, shaderPath));
            _appliedHorizontalFlipShaderPath = shaderPath;
            _horizontalFlipApplied = true;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(_appliedHorizontalFlipShaderPath))
            {
                _ = LibMpvNative.CommandAsync(
                    ctx,
                    0,
                    MpvOptionBuilder.BuildHorizontalFlipShaderCommandArgs(
                        enabled: false,
                        _appliedHorizontalFlipShaderPath));
            }

            _horizontalFlipApplied = false;
        }
    }

    private static string EnsureHorizontalFlipShaderFile()
    {
        string shaderPath = MpvOptionBuilder.GetHorizontalFlipShaderPath();
        string? directory = Path.GetDirectoryName(shaderPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (!File.Exists(shaderPath) ||
            !string.Equals(
                File.ReadAllText(shaderPath),
                MpvOptionBuilder.HorizontalFlipShaderSource,
                StringComparison.Ordinal))
        {
            string tempPath = shaderPath + ".tmp";
            File.WriteAllText(tempPath, MpvOptionBuilder.HorizontalFlipShaderSource);
            File.Move(tempPath, shaderPath, overwrite: true);
        }

        return shaderPath;
    }
}

file static class MpvTeardownHelper
{
    public static async Task DisposeHandleBoundedAsync(MpvHandle handle)
    {
        try
        {
            await Task.Run(handle.Dispose)
                .WaitAsync(TimeSpan.FromMilliseconds(600))
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Bounded teardown wait guarantees clean <1s process exit even if audio/demuxer stalls.
        }
    }
}
