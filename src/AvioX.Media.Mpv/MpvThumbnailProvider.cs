using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using AvioX.Core.Abstractions;
using AvioX.Core.Controllers;
using AvioX.Media.Mpv.Interop;

namespace AvioX.Media.Mpv;

public sealed class MpvThumbnailProvider : IThumbnailProvider
{
    public const int DefaultCacheCapacity = 96;

    private const int LoadTimeoutMs = 3000;
    private const int SeekTimeoutMs = 800;
    private const int FrameReadyWaitMs = 150;
    private const int ShutdownJoinTimeoutMs = 500;
    private const int StrideAlignmentBytes = 64;

    private readonly BoundedLruCache<int, ThumbnailFrame> _cache;
    private readonly LatestRequestCoalescer<ThumbnailRequest> _coalescer = new();
    private readonly Lock _stateGate = new();
    private readonly Lock _nativeWakeupGate = new();

    private MediaDescriptor? _activeMedia;
    private Thread? _workerThread;
    private nint _wakeupMpvPtr;
    private bool _pendingUnload;
    private bool _nativeUnavailable;
    private volatile bool _disposed;

    public MpvThumbnailProvider(int cacheCapacity = DefaultCacheCapacity)
    {
        _cache = new BoundedLruCache<int, ThumbnailFrame>(cacheCapacity);
    }

    public event EventHandler<ThumbnailReadyEventArgs>? ThumbnailReady;

    public void SetMedia(string? filePath, double durationSeconds, int displayWidth, int displayHeight)
    {
        if (_disposed)
        {
            return;
        }

        string? normalizedPath = string.IsNullOrWhiteSpace(filePath) ? null : filePath.Trim();
        bool validMedia = normalizedPath is not null &&
                          durationSeconds > 0.0 &&
                          !double.IsNaN(durationSeconds) &&
                          !double.IsInfinity(durationSeconds) &&
                          displayWidth > 0 &&
                          displayHeight > 0;

        bool mediaChanged = false;
        bool shouldUnload = false;

        lock (_stateGate)
        {
            if (!validMedia)
            {
                if (_activeMedia is not null)
                {
                    _activeMedia = null;
                    _pendingUnload = true;
                    mediaChanged = true;
                    shouldUnload = true;
                }
            }
            else
            {
                ThumbnailDisplaySize thumbSize = ThumbnailLayoutCalculator.CalculateDisplaySize(displayWidth, displayHeight);
                MediaDescriptor next = new(normalizedPath!, durationSeconds, thumbSize.Width, thumbSize.Height);

                if (_activeMedia is { } current &&
                    string.Equals(current.FilePath, next.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    // Same file: only clear cache if thumbnail target dimensions or duration bucket interval changed.
                    double oldInterval = ThumbnailBucketQuantizer.GetBucketIntervalSeconds(current.DurationSeconds);
                    double newInterval = ThumbnailBucketQuantizer.GetBucketIntervalSeconds(next.DurationSeconds);
                    bool geometryChanged = current.ThumbWidth != next.ThumbWidth ||
                                           current.ThumbHeight != next.ThumbHeight ||
                                           Math.Abs(oldInterval - newInterval) > 0.001;
                    _activeMedia = next;
                    if (geometryChanged)
                    {
                        mediaChanged = true;
                    }
                }
                else
                {
                    _activeMedia = next;
                    _pendingUnload = false;
                    mediaChanged = true;
                }
            }
        }

        if (mediaChanged)
        {
            _cache.Clear();
            _coalescer.Reset();
            WakeupNative();
        }
        else if (shouldUnload)
        {
            _coalescer.Reset();
            WakeupNative();
        }
    }

    public void ClearMedia()
    {
        SetMedia(null, 0.0, 0, 0);
    }

    public bool TryGetCached(double timestampSeconds, out ThumbnailFrame? frame)
    {
        MediaDescriptor? media = GetActiveMediaSnapshot();
        if (media is null)
        {
            frame = null;
            return false;
        }

        ThumbnailBucket bucket = ThumbnailBucketQuantizer.Quantize(timestampSeconds, media.DurationSeconds);
        return _cache.TryGet(bucket.Index, out frame);
    }

    public bool TryGetNearestCached(double timestampSeconds, out ThumbnailFrame? frame)
    {
        MediaDescriptor? media = GetActiveMediaSnapshot();
        if (media is null)
        {
            frame = null;
            return false;
        }

        ThumbnailBucket bucket = ThumbnailBucketQuantizer.Quantize(timestampSeconds, media.DurationSeconds);
        if (_cache.TryFindNearest(key => key - bucket.Index, out _, out ThumbnailFrame nearest))
        {
            frame = nearest;
            return true;
        }

        frame = null;
        return false;
    }

    public void RequestThumbnail(double timestampSeconds)
    {
        if (_disposed || _nativeUnavailable)
        {
            return;
        }

        MediaDescriptor? media = GetActiveMediaSnapshot();
        if (media is null)
        {
            return;
        }

        ThumbnailBucket bucket = ThumbnailBucketQuantizer.Quantize(timestampSeconds, media.DurationSeconds);
        if (_cache.TryGet(bucket.Index, out _))
        {
            return;
        }

        EnsureWorkerStarted();
        _coalescer.Enqueue(new ThumbnailRequest(media, bucket));
        WakeupNative();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cache.Clear();

        Thread? worker;
        lock (_stateGate)
        {
            _activeMedia = null;
            _pendingUnload = true;
            worker = _workerThread;
        }

        _coalescer.Dispose();
        WakeupNative();

        if (worker is not null && worker.IsAlive)
        {
            await Task.Run(() => worker.Join(ShutdownJoinTimeoutMs)).ConfigureAwait(false);
        }
    }

    private MediaDescriptor? GetActiveMediaSnapshot()
    {
        lock (_stateGate)
        {
            return _activeMedia;
        }
    }

    private void EnsureWorkerStarted()
    {
        lock (_stateGate)
        {
            if (_workerThread is not null || _disposed || _nativeUnavailable)
            {
                return;
            }

            _workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "AvioX.ThumbnailWorker"
            };
            _workerThread.Start();
        }
    }

    private void WakeupNative()
    {
        lock (_nativeWakeupGate)
        {
            if (_wakeupMpvPtr != nint.Zero)
            {
                try
                {
                    LibMpvNative.Wakeup(_wakeupMpvPtr);
                }
                catch
                {
                    // Non-fatal during shutdown.
                }
            }
        }
    }

    private unsafe void WorkerLoop()
    {
        MpvHandle? mpvHandle = null;
        MpvRenderContextHandle? renderContext = null;
        string? loadedFilePath = null;
        double lastDecodedSeconds = double.NaN;
        bool justLoadedFile = false;
        nint scratchBuffer = nint.Zero;
        nuint scratchCapacity = 0;

        try
        {
            while (!_disposed)
            {
                bool shouldUnload;
                lock (_stateGate)
                {
                    shouldUnload = _pendingUnload;
                    if (shouldUnload)
                    {
                        _pendingUnload = false;
                    }
                }

                if (shouldUnload && mpvHandle is not null && loadedFilePath is not null)
                {
                    StopLoadedFile(mpvHandle);
                    loadedFilePath = null;
                    lastDecodedSeconds = double.NaN;
                    justLoadedFile = false;
                }

                if (!_coalescer.TryTakeLatest(out ThumbnailRequest request, out long epoch, out long version))
                {
                    _coalescer.WaitForSignal(200);
                    continue;
                }

                if (_disposed || _coalescer.IsStale(epoch, version))
                {
                    continue;
                }

                if (!File.Exists(request.Media.FilePath))
                {
                    continue;
                }

                if (mpvHandle is null || renderContext is null)
                {
                    if (!TryCreateHeadlessMpv(out mpvHandle, out renderContext))
                    {
                        _nativeUnavailable = true;
                        return;
                    }
                }

                // Load new file if needed.
                if (!string.Equals(loadedFilePath, request.Media.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryLoadFile(mpvHandle, renderContext, request.Media.FilePath, epoch, version))
                    {
                        loadedFilePath = null;
                        lastDecodedSeconds = double.NaN;
                        justLoadedFile = false;
                        continue;
                    }

                    loadedFilePath = request.Media.FilePath;
                    lastDecodedSeconds = 0.0;
                    justLoadedFile = true;
                }

                if (_disposed || _coalescer.IsStale(epoch, version))
                {
                    continue;
                }

                // Seek to requested bucket timestamp (skip redundant seek to 0s immediately after load;
                // TryLoadFile already verified PlaybackRestart + MpvRenderUpdateFlag.Frame).
                bool skipSeek = justLoadedFile && request.Bucket.Seconds <= 0.05;
                justLoadedFile = false;

                if (!skipSeek)
                {
                    if (!TrySeekAndWaitForFrame(mpvHandle, renderContext, request.Bucket.Seconds, epoch, version))
                    {
                        continue;
                    }

                    lastDecodedSeconds = request.Bucket.Seconds;
                }

                if (_disposed || _coalescer.IsStale(epoch, version))
                {
                    continue;
                }

                int width = request.Media.ThumbWidth;
                int height = request.Media.ThumbHeight;
                if (width <= 0 || height <= 0)
                {
                    continue;
                }

                ThumbnailFrame? frame = TryRenderSoftwareFrame(
                    renderContext,
                    width,
                    height,
                    ref scratchBuffer,
                    ref scratchCapacity);

                if (frame is null || _disposed || _coalescer.CurrentEpoch != epoch)
                {
                    continue;
                }

                _cache.Set(request.Bucket.Index, frame);
                ThumbnailReady?.Invoke(
                    this,
                    new ThumbnailReadyEventArgs(
                        request.Media.FilePath,
                        request.Bucket.Index,
                        request.Bucket.Seconds,
                        frame));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _nativeUnavailable = true;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[AvioX.Thumbnails] Worker terminated unexpectedly: {ex.Message}");
        }
        finally
        {
            if (scratchBuffer != nint.Zero)
            {
                NativeMemory.AlignedFree((void*)scratchBuffer);
            }

            if (mpvHandle is not null && loadedFilePath is not null)
            {
                StopLoadedFile(mpvHandle);
            }

            lock (_nativeWakeupGate)
            {
                _wakeupMpvPtr = nint.Zero;
            }

            if (renderContext is not null)
            {
                try
                {
                    renderContext.Dispose();
                }
                catch
                {
                }
            }

            if (mpvHandle is not null)
            {
                try
                {
                    mpvHandle.Dispose();
                }
                catch
                {
                }
            }

            _ = lastDecodedSeconds;
        }
    }

    private unsafe bool TryCreateHeadlessMpv(
        [NotNullWhen(true)] out MpvHandle? mpvHandle,
        [NotNullWhen(true)] out MpvRenderContextHandle? renderContext)
    {
        mpvHandle = null;
        renderContext = null;

        nint rawCtx = LibMpvNative.Create();
        if (rawCtx == nint.Zero)
        {
            return false;
        }

        MpvHandle handle = new(rawCtx);
        try
        {
            foreach (KeyValuePair<string, string> option in MpvOptionBuilder.BuildThumbnailOptions())
            {
                _ = LibMpvNative.SetOptionString(rawCtx, option.Key, option.Value);
            }

            int initErr = LibMpvNative.Initialize(rawCtx);
            if (initErr < 0)
            {
                handle.Dispose();
                return false;
            }

            nint swApiPtr = Marshal.StringToCoTaskMemUTF8(LibMpvNative.SwApiType);
            try
            {
                MpvRenderParam* renderParams = stackalloc MpvRenderParam[2];
                renderParams[0] = new MpvRenderParam
                {
                    Type = MpvRenderParamType.ApiType,
                    Data = swApiPtr
                };
                renderParams[1] = new MpvRenderParam
                {
                    Type = MpvRenderParamType.Invalid,
                    Data = nint.Zero
                };

                int rcErr = LibMpvNative.RenderContextCreate(out nint rcPtr, rawCtx, renderParams);
                if (rcErr < 0 || rcPtr == nint.Zero)
                {
                    handle.Dispose();
                    return false;
                }

                renderContext = new MpvRenderContextHandle(rcPtr);
            }
            finally
            {
                Marshal.ZeroFreeCoTaskMemUTF8(swApiPtr);
            }

            lock (_nativeWakeupGate)
            {
                _wakeupMpvPtr = rawCtx;
            }

            mpvHandle = handle;
            return true;
        }
        catch
        {
            renderContext?.Dispose();
            handle.Dispose();
            mpvHandle = null;
            renderContext = null;
            return false;
        }
    }

    private unsafe bool TryLoadFile(
        MpvHandle mpvHandle,
        MpvRenderContextHandle renderContext,
        string filePath,
        long epoch,
        long version)
    {
        nint ctx = mpvHandle.DangerousGetHandle();
        DrainPendingEvents(ctx);

        int err = LibMpvNative.CommandAsync(ctx, 1, ["loadfile", filePath, "replace"]);
        if (err < 0)
        {
            return false;
        }

        long startTs = Stopwatch.GetTimestamp();
        bool sawPlaybackRestart = false;

        while (!_disposed && !_coalescer.IsStale(epoch, version))
        {
            if (Stopwatch.GetElapsedTime(startTs).TotalMilliseconds >= LoadTimeoutMs)
            {
                return false;
            }

            nint eventPtr = LibMpvNative.WaitEvent(ctx, 0.05);
            if (eventPtr == nint.Zero)
            {
                continue;
            }

            MpvEvent ev = *(MpvEvent*)eventPtr;
            if (ev.EventId == MpvEventId.None)
            {
                if (sawPlaybackRestart && HasFrameReady(renderContext))
                {
                    return true;
                }

                continue;
            }

            if (ev.EventId == MpvEventId.PlaybackRestart)
            {
                sawPlaybackRestart = true;
                if (HasFrameReady(renderContext))
                {
                    return true;
                }
            }
            else if (ev.EventId == MpvEventId.EndFile && ev.Data != nint.Zero)
            {
                MpvEventEndFile endFile = *(MpvEventEndFile*)ev.Data;
                if (endFile.Reason == MpvEndFileReason.Error)
                {
                    return false;
                }
            }
            else if (ev.EventId == MpvEventId.Shutdown)
            {
                return false;
            }
        }

        return false;
    }

    private unsafe bool TrySeekAndWaitForFrame(
        MpvHandle mpvHandle,
        MpvRenderContextHandle renderContext,
        double targetSeconds,
        long epoch,
        long version)
    {
        nint ctx = mpvHandle.DangerousGetHandle();
        DrainPendingEvents(ctx);

        string secondsText = targetSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        int err = LibMpvNative.CommandAsync(ctx, 2, ["seek", secondsText, "absolute+keyframes"]);
        if (err < 0)
        {
            return false;
        }

        long startTs = Stopwatch.GetTimestamp();
        bool sawPlaybackRestart = false;

        while (!_disposed && !_coalescer.IsStale(epoch, version))
        {
            if (Stopwatch.GetElapsedTime(startTs).TotalMilliseconds >= SeekTimeoutMs)
            {
                return sawPlaybackRestart && HasFrameReady(renderContext);
            }

            nint eventPtr = LibMpvNative.WaitEvent(ctx, 0.03);
            if (eventPtr == nint.Zero)
            {
                continue;
            }

            MpvEvent ev = *(MpvEvent*)eventPtr;
            if (ev.EventId == MpvEventId.None)
            {
                if (sawPlaybackRestart && HasFrameReady(renderContext))
                {
                    return true;
                }

                continue;
            }

            if (ev.EventId == MpvEventId.PlaybackRestart)
            {
                sawPlaybackRestart = true;
                return WaitForRenderFrameReady(mpvHandle, renderContext, epoch, version);
            }

            if (ev.EventId == MpvEventId.EndFile || ev.EventId == MpvEventId.Shutdown)
            {
                return false;
            }
        }

        return false;
    }

    private bool WaitForRenderFrameReady(
        MpvHandle mpvHandle,
        MpvRenderContextHandle renderContext,
        long epoch,
        long version)
    {
        if (HasFrameReady(renderContext))
        {
            return true;
        }

        nint ctx = mpvHandle.DangerousGetHandle();
        long startTs = Stopwatch.GetTimestamp();

        while (!_disposed &&
               !_coalescer.IsStale(epoch, version) &&
               Stopwatch.GetElapsedTime(startTs).TotalMilliseconds < FrameReadyWaitMs)
        {
            _ = LibMpvNative.WaitEvent(ctx, 0.01);
            if (HasFrameReady(renderContext))
            {
                return true;
            }
        }

        return HasFrameReady(renderContext);
    }

    private static bool HasFrameReady(MpvRenderContextHandle renderContext)
    {
        ulong flags = LibMpvNative.RenderContextUpdate(renderContext.DangerousGetHandle());
        return ((MpvRenderUpdateFlag)flags & MpvRenderUpdateFlag.Frame) != 0;
    }

    private static unsafe ThumbnailFrame? TryRenderSoftwareFrame(
        MpvRenderContextHandle renderContext,
        int width,
        int height,
        ref nint scratchBuffer,
        ref nuint scratchCapacity)
    {
        int rowBytes = width * 4;
        int alignedStride = (rowBytes + (StrideAlignmentBytes - 1)) & ~(StrideAlignmentBytes - 1);
        nuint requiredBytes = (nuint)alignedStride * (nuint)height;

        if (scratchBuffer == nint.Zero || scratchCapacity < requiredBytes)
        {
            if (scratchBuffer != nint.Zero)
            {
                NativeMemory.AlignedFree((void*)scratchBuffer);
                scratchBuffer = nint.Zero;
                scratchCapacity = 0;
            }

            scratchBuffer = (nint)NativeMemory.AlignedAlloc(requiredBytes, StrideAlignmentBytes);
            scratchCapacity = requiredBytes;
        }

        int* size = stackalloc int[2];
        size[0] = width;
        size[1] = height;
        nuint strideValue = (nuint)alignedStride;
        int blockForTargetTime = 0;

        nint formatPtr = Marshal.StringToCoTaskMemUTF8("bgr0");
        try
        {
            MpvRenderParam* renderParams = stackalloc MpvRenderParam[6];
            renderParams[0] = new MpvRenderParam { Type = MpvRenderParamType.SwSize, Data = (nint)size };
            renderParams[1] = new MpvRenderParam { Type = MpvRenderParamType.SwFormat, Data = formatPtr };
            renderParams[2] = new MpvRenderParam { Type = MpvRenderParamType.SwStride, Data = (nint)(&strideValue) };
            renderParams[3] = new MpvRenderParam { Type = MpvRenderParamType.SwPointer, Data = scratchBuffer };
            renderParams[4] = new MpvRenderParam { Type = MpvRenderParamType.BlockForTargetTime, Data = (nint)(&blockForTargetTime) };
            renderParams[5] = new MpvRenderParam { Type = MpvRenderParamType.Invalid, Data = nint.Zero };

            int err = LibMpvNative.RenderContextRender(renderContext.DangerousGetHandle(), renderParams);
            if (err < 0)
            {
                return null;
            }
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUTF8(formatPtr);
        }

        byte[] pixels = new byte[rowBytes * height];
        byte* srcBase = (byte*)scratchBuffer;

        fixed (byte* dstBase = pixels)
        {
            for (int y = 0; y < height; y++)
            {
                byte* srcRow = srcBase + (y * alignedStride);
                byte* dstRow = dstBase + (y * rowBytes);
                Buffer.MemoryCopy(srcRow, dstRow, rowBytes, rowBytes);

                // Normalize the undefined "0" channel in libmpv's "bgr0" format to 0xFF (opaque BGRA8888).
                for (int x = 3; x < rowBytes; x += 4)
                {
                    dstRow[x] = 0xFF;
                }
            }
        }

        return new ThumbnailFrame(width, height, rowBytes, pixels);
    }

    private static unsafe void StopLoadedFile(MpvHandle mpvHandle)
    {
        try
        {
            nint ctx = mpvHandle.DangerousGetHandle();
            _ = LibMpvNative.CommandAsync(ctx, 3, ["stop"]);
            // Pump briefly so libmpv processes stop and closes the OS file descriptor promptly.
            for (int i = 0; i < 6; i++)
            {
                nint evPtr = LibMpvNative.WaitEvent(ctx, 0.01);
                if (evPtr == nint.Zero)
                {
                    break;
                }

                MpvEvent ev = *(MpvEvent*)evPtr;
                if (ev.EventId == MpvEventId.None || ev.EventId == MpvEventId.EndFile)
                {
                    break;
                }
            }
        }
        catch
        {
            // Non-fatal teardown/unload guard.
        }
    }

    private static unsafe void DrainPendingEvents(nint ctx)
    {
        for (int i = 0; i < 32; i++)
        {
            nint evPtr = LibMpvNative.WaitEvent(ctx, 0.0);
            if (evPtr == nint.Zero)
            {
                break;
            }

            MpvEvent ev = *(MpvEvent*)evPtr;
            if (ev.EventId == MpvEventId.None)
            {
                break;
            }
        }
    }

    private sealed record MediaDescriptor(string FilePath, double DurationSeconds, int ThumbWidth, int ThumbHeight);

    private readonly record struct ThumbnailRequest(MediaDescriptor Media, ThumbnailBucket Bucket);
}
