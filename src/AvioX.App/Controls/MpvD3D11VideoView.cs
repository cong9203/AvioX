using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using AvioX.Media.Mpv;

namespace AvioX.App.Controls;

/// <summary>
/// Zero-airspace native D3D11 libmpv video surface rendered into Avalonia's Skia composition tree
/// via <see cref="ICompositionGpuInterop"/> and <see cref="CompositionDrawingSurface"/> so
/// LiquidGlassAvaloniaUI backdrop refraction/blur composites seamlessly over live video.
/// </summary>
public sealed class MpvD3D11VideoView : Control, IDisposable
{
    private const uint KeyedMutexAcquireTimeoutMs = 100;
    private const int MaxConsecutiveAcquireTimeouts = 10;
    private const int MaxConsecutivePresentFaults = 3;
    private const int SlotWaitTimeoutMs = 32;

    private readonly Lock _nativeResourceLock = new();
    private readonly ManualResetEventSlim _renderSignal = new(false);

    private IMpvRenderHost? _renderHost;
    private TopLevel? _attachedTopLevel;
    private ICompositionGpuInterop? _gpuInterop;
    private CompositionDrawingSurface? _drawingSurface;
    private CompositionSurfaceVisual? _surfaceVisual;
    private D3D11SharedSurfacePool? _surfacePool;

    private nint _d3d11Device;
    private nint _d3d11ImmediateContext;
    private CancellationTokenSource? _lifecycleCts;
    private CancellationTokenSource? _resizeCts;
    private Thread? _renderThread;

    private double _cachedRenderScaling = 1.0;
    private int _targetPixelWidth;
    private int _targetPixelHeight;
    private int _forceNextMpvRender;
    private int _fallbackTriggered;
    private int _consecutiveAcquireTimeouts;
    private int _consecutivePresentFaults;
    private int _resizeGeneration;
    private bool _resizeInFlight;
    private int _pendingResizeWidth;
    private int _pendingResizeHeight;
    private bool _firstFrameNotified;
    private volatile bool _hasPendingMedia;
    private volatile bool _isMediaActive;
    private volatile bool _isD3D11Ready;
    private volatile bool _isDeinitialized;

    public MpvD3D11VideoView()
    {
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

    private bool _initStarted;

    /// <summary>
    /// When true, <see cref="OnAttachedToVisualTree"/> waits for an explicit
    /// <see cref="BeginInitialization"/> call (e.g. right after the first window frame is uncloaked)
    /// so startup GPU/driver work never contends with initial frame presentation.
    /// </summary>
    public bool DeferInitialization { get; set; }

    /// <summary>
    /// Hints that media is queued to open immediately during startup so the initial shared-texture
    /// ring allocates directly at the window's physical target size instead of a throwaway 64x64 probe.
    /// </summary>
    public bool HasPendingMedia
    {
        get => _hasPendingMedia;
        set => _hasPendingMedia = value;
    }

    public event EventHandler<MpvLibraryNotFoundException>? NativeLibraryMissing;

    public event EventHandler<string>? FallbackToAngleRequested;

    public event EventHandler? InitializationSettled;

    public event EventHandler? FirstFramePresented;

    /// <summary>
    /// Synchronizes cached DPI scaling and forces immediate + next-render-pass presentation
    /// so resize/fullscreen transitions never display stale frames.
    /// </summary>
    public void RequestImmediateRedraw()
    {
        if (_isDeinitialized || !_isD3D11Ready || _renderHost?.IsInitialized != true)
        {
            return;
        }

        if (_attachedTopLevel is not null && _attachedTopLevel.RenderScaling > 0.0)
        {
            _cachedRenderScaling = _attachedTopLevel.RenderScaling;
        }

        SyncSurfaceVisualSize();
        UpdateCachedTargetPixelSize();
        Interlocked.Exchange(ref _forceNextMpvRender, 1);
        SignalRenderThread();

        Dispatcher.UIThread.Post(() =>
        {
            if (!_isDeinitialized && _isD3D11Ready && _renderHost?.IsInitialized == true)
            {
                SyncSurfaceVisualSize();
                UpdateCachedTargetPixelSize();
                Interlocked.Exchange(ref _forceNextMpvRender, 1);
                SignalRenderThread();
            }
        }, DispatcherPriority.Render);
    }

    /// <summary>
    /// Tracks whether active media is loaded. When false (idle canvas), large 4K shared textures are released
    /// and window resize does not re-allocate video surfaces until playback resumes.
    /// </summary>
    public void SetMediaActive(bool isActive)
    {
        bool previous = _isMediaActive;
        _isMediaActive = isActive;

        if (!isActive)
        {
            ReleaseIdleSurfaces();
            return;
        }

        if (!previous && !_isDeinitialized && _isD3D11Ready && _renderHost?.IsInitialized == true)
        {
            RequestImmediateRedraw();
        }
    }

    /// <summary>
    /// Releases large shared 4K textures when playback returns to the idle canvas.
    /// </summary>
    public void ReleaseIdleSurfaces()
    {
        if (_isDeinitialized || !_isD3D11Ready)
        {
            return;
        }

        CancelPendingResize();
        _surfacePool?.ReleaseIdleSurfaces();
    }

    public void Dispose()
    {
        DetachTopLevelScaling();
        TeardownResources();
        if (_renderThread is null)
        {
            _renderSignal.Dispose();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _isDeinitialized = false;
        _isD3D11Ready = false;
        _firstFrameNotified = false;
        _renderSignal.Reset();
        Interlocked.Exchange(ref _forceNextMpvRender, 1);
        Interlocked.Exchange(ref _fallbackTriggered, 0);
        _consecutiveAcquireTimeouts = 0;
        _consecutivePresentFaults = 0;

        AttachTopLevelScaling();
        UpdateCachedTargetPixelSize();

        _lifecycleCts?.Cancel();
        _lifecycleCts?.Dispose();
        _lifecycleCts = new CancellationTokenSource();
        _initStarted = false;

        if (!DeferInitialization)
        {
            BeginInitialization();
        }
    }

    /// <summary>
    /// Starts asynchronous D3D11 + libmpv initialization if not already started.
    /// Safe to call multiple times; subsequent calls are no-ops.
    /// </summary>
    public void BeginInitialization()
    {
        if (_initStarted || _isDeinitialized || _lifecycleCts is null)
        {
            return;
        }

        _initStarted = true;
        CancellationToken token = _lifecycleCts.Token;
        Dispatcher.UIThread.Post(
            () => _ = InitializeD3D11Async(token),
            DispatcherPriority.Background);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachTopLevelScaling();
        TeardownResources();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BoundsProperty)
        {
            SyncSurfaceVisualSize();
            UpdateCachedTargetPixelSize();
            if (_isD3D11Ready && _renderHost?.IsInitialized == true)
            {
                Interlocked.Exchange(ref _forceNextMpvRender, 1);
                SignalRenderThread();
            }
        }
    }

    private async Task InitializeD3D11Async(CancellationToken cancellationToken)
    {
        IMpvRenderHost? host = _renderHost;
        if (host is null)
        {
            return;
        }

        try
        {
            Compositor? compositor = await ResolveCompositorOnUiThreadAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested || _isDeinitialized)
            {
                return;
            }

            if (compositor is null)
            {
                TriggerFallbackToAngle("Avalonia Compositor is unavailable for native D3D11 surface.");
                return;
            }

            ICompositionGpuInterop? interop = await compositor.TryGetCompositionGpuInterop();
            if (cancellationToken.IsCancellationRequested || _isDeinitialized)
            {
                return;
            }

            if (interop is null || interop.IsLost)
            {
                TriggerFallbackToAngle("Avalonia ICompositionGpuInterop is unavailable or lost on the active graphics backend.");
                return;
            }

            if (!TrySelectHandleDescriptor(interop, out string? handleDescriptor, out bool useNtHandle))
            {
                TriggerFallbackToAngle("Avalonia GPU interop does not advertise D3D11 shared texture import with KeyedMutex support.");
                return;
            }

            byte[]? deviceLuid = interop.DeviceLuid is { Length: > 0 } luid ? [.. luid] : null;

            // Offload heavy native D3D11 device creation, 152 MB libmpv-2.dll load, mpv_initialize,
            // and MPV_RENDER_API_TYPE_D3D11 context setup onto a background thread so the UI thread
            // never stalls during startup.
            BackgroundInitResult initResult = await Task.Run(
                () => InitializeNativeD3D11OnBackgroundThread(host, deviceLuid, cancellationToken),
                CancellationToken.None);

            if (initResult.Status == BackgroundInitStatus.Cancelled ||
                cancellationToken.IsCancellationRequested ||
                _isDeinitialized)
            {
                return;
            }

            if (initResult.Status == BackgroundInitStatus.MissingLibrary && initResult.MissingLibraryException is not null)
            {
                TeardownResources();
                NativeLibraryMissing?.Invoke(this, initResult.MissingLibraryException);
                InitializationSettled?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (initResult.Status == BackgroundInitStatus.Fallback)
            {
                TriggerFallbackToAngle(initResult.ErrorMessage ?? "libmpv D3D11 initialization failed.");
                return;
            }

            nint device = initResult.Device;
            D3D11SharedSurfacePool surfacePool = new(interop, device, handleDescriptor!, useNtHandle);

            // Attach CompositionDrawingSurface + CompositionSurfaceVisual strictly on the UI thread.
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (cancellationToken.IsCancellationRequested || _isDeinitialized)
                {
                    return;
                }

                CompositionDrawingSurface drawingSurface = compositor.CreateDrawingSurface();
                CompositionSurfaceVisual surfaceVisual = compositor.CreateSurfaceVisual();
                surfaceVisual.Surface = drawingSurface;

                _gpuInterop = interop;
                _drawingSurface = drawingSurface;
                _surfaceVisual = surfaceVisual;
                _surfacePool = surfacePool;

                SyncSurfaceVisualSize();
                ElementComposition.SetElementChildVisual(this, surfaceVisual);
            });

            if (cancellationToken.IsCancellationRequested || _isDeinitialized)
            {
                surfacePool.DisposeBounded(TimeSpan.FromMilliseconds(150));
                Dispatcher.UIThread.Post(TeardownResources);
                return;
            }

            // Allocate at full target pixel size immediately when media is active or queued for startup
            // (avoiding a throwaway 64x64 probe + immediate resize round-trip). On idle canvas, keep
            // the tiny 64x64 validation probe and release it immediately afterward to save VRAM/RAM.
            int initialWidth = 64;
            int initialHeight = 64;

            if (_isMediaActive || _hasPendingMedia)
            {
                (int targetW, int targetH) = await Dispatcher.UIThread.InvokeAsync(ComputeTargetPixelSize);
                if (targetW > 0 && targetH > 0)
                {
                    initialWidth = targetW;
                    initialHeight = targetH;
                }
            }

            bool allocated = await surfacePool.RecreateAsync(initialWidth, initialHeight, cancellationToken);
            if (!allocated || cancellationToken.IsCancellationRequested || _isDeinitialized)
            {
                if (!cancellationToken.IsCancellationRequested && !_isDeinitialized)
                {
                    TriggerFallbackToAngle("Failed to allocate initial shared D3D11 frame surfaces.");
                }

                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (cancellationToken.IsCancellationRequested || _isDeinitialized)
                {
                    return;
                }

                if (!_isMediaActive && !_hasPendingMedia)
                {
                    surfacePool.ReleaseIdleSurfaces();
                }

                UpdateCachedTargetPixelSize();
                _isD3D11Ready = true;
                Interlocked.Exchange(ref _forceNextMpvRender, 1);
                StartRenderThread(cancellationToken);

                string readyMessage =
                    $"[AvioX.D3D11] Native MPV_RENDER_API_TYPE_D3D11 initialized (handle={handleDescriptor}).";
                Trace.WriteLine(readyMessage);
                Console.Error.WriteLine(readyMessage);
                InitializationSettled?.Invoke(this, EventArgs.Empty);

                if (_isMediaActive)
                {
                    SignalRenderThread();
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Normal during control detach/shutdown.
        }
        catch (Exception ex)
        {
            TriggerFallbackToAngle($"Unexpected D3D11 initialization error: {ex.Message}");
        }
    }

    private BackgroundInitResult InitializeNativeD3D11OnBackgroundThread(
        IMpvRenderHost host,
        byte[]? deviceLuid,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || _isDeinitialized)
        {
            return BackgroundInitResult.Cancelled();
        }

        if (!D3D11NativeInterop.TryCreateDeviceForLuid(
                deviceLuid,
                out nint device,
                out nint immediateContext,
                out string? deviceError))
        {
            return BackgroundInitResult.Fallback(deviceError ?? "Failed to create adapter-matched ID3D11Device.");
        }

        if (cancellationToken.IsCancellationRequested || _isDeinitialized)
        {
            D3D11NativeInterop.SafeReleaseCom(ref immediateContext);
            D3D11NativeInterop.SafeReleaseCom(ref device);
            return BackgroundInitResult.Cancelled();
        }

        host.FrameReady -= OnFrameReady;
        host.FrameReady += OnFrameReady;

        try
        {
            host.InitializeD3D11(device);
        }
        catch (MpvLibraryNotFoundException ex)
        {
            host.FrameReady -= OnFrameReady;
            D3D11NativeInterop.SafeReleaseCom(ref immediateContext);
            D3D11NativeInterop.SafeReleaseCom(ref device);
            return BackgroundInitResult.MissingLibrary(ex);
        }
        catch (Exception ex)
        {
            host.FrameReady -= OnFrameReady;
            host.Deinitialize();
            D3D11NativeInterop.SafeReleaseCom(ref immediateContext);
            D3D11NativeInterop.SafeReleaseCom(ref device);
            return BackgroundInitResult.Fallback($"libmpv D3D11 render context initialization failed: {ex.Message}");
        }

        lock (_nativeResourceLock)
        {
            if (cancellationToken.IsCancellationRequested || _isDeinitialized)
            {
                host.FrameReady -= OnFrameReady;
                host.Deinitialize();
                D3D11NativeInterop.SafeReleaseCom(ref immediateContext);
                D3D11NativeInterop.SafeReleaseCom(ref device);
                return BackgroundInitResult.Cancelled();
            }

            _d3d11Device = device;
            _d3d11ImmediateContext = immediateContext;
            return BackgroundInitResult.Success(device);
        }
    }

    private enum BackgroundInitStatus
    {
        Success,
        Cancelled,
        MissingLibrary,
        Fallback
    }

    private readonly record struct BackgroundInitResult(
        BackgroundInitStatus Status,
        nint Device = 0,
        MpvLibraryNotFoundException? MissingLibraryException = null,
        string? ErrorMessage = null)
    {
        public static BackgroundInitResult Success(nint device) => new(BackgroundInitStatus.Success, Device: device);
        public static BackgroundInitResult Cancelled() => new(BackgroundInitStatus.Cancelled);
        public static BackgroundInitResult MissingLibrary(MpvLibraryNotFoundException ex) => new(BackgroundInitStatus.MissingLibrary, MissingLibraryException: ex);
        public static BackgroundInitResult Fallback(string error) => new(BackgroundInitStatus.Fallback, ErrorMessage: error);
    }

    private async Task<Compositor?> ResolveCompositorOnUiThreadAsync(CancellationToken cancellationToken)
    {
        Compositor? compositor = await Dispatcher.UIThread.InvokeAsync(
            () => ElementComposition.GetElementVisual(this)?.Compositor);

        if (compositor is not null || cancellationToken.IsCancellationRequested || _isDeinitialized)
        {
            return compositor;
        }

        // Wait one render pass in case ElementComposition visual attachment has not committed yet.
        return await Dispatcher.UIThread.InvokeAsync(
            () => ElementComposition.GetElementVisual(this)?.Compositor,
            DispatcherPriority.Render);
    }

    private void StartRenderThread(CancellationToken cancellationToken)
    {
        if (_renderThread is not null || _isDeinitialized || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Thread thread = new(() => RenderLoop(cancellationToken))
        {
            IsBackground = true,
            Name = "AvioX.D3D11Render"
        };
        _renderThread = thread;
        thread.Start();
    }

    private void RenderLoop(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && !_isDeinitialized)
        {
            try
            {
                _renderSignal.Wait(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (cancellationToken.IsCancellationRequested || _isDeinitialized)
            {
                break;
            }

            // Reset BEFORE checking ShouldRenderFrame() / _forceNextMpvRender so any OnFrameReady
            // arriving during mpv_render_context_update / RenderD3D11 re-sets the event and is never lost.
            _renderSignal.Reset();

            while (!cancellationToken.IsCancellationRequested && !_isDeinitialized)
            {
                if (!TryRenderOneFrame(cancellationToken))
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Renders at most one frame on the dedicated D3D11 render thread and posts a single
    /// high-priority UI-thread UpdateWithKeyedMutexAsync handoff without waiting on VSync.
    /// Returns true if a frame was rendered (prompting immediate drain of any queued update).
    /// </summary>
    private bool TryRenderOneFrame(CancellationToken cancellationToken)
    {
        if (_isDeinitialized || !_isD3D11Ready)
        {
            return false;
        }

        IMpvRenderHost? host = _renderHost;
        ICompositionGpuInterop? interop = _gpuInterop;
        CompositionDrawingSurface? drawingSurface = _drawingSurface;
        D3D11SharedSurfacePool? pool = _surfacePool;

        if (host is null || !host.IsInitialized || interop is null || drawingSurface is null || pool is null)
        {
            return false;
        }

        if (interop.IsLost)
        {
            TriggerFallbackToAngle("Avalonia GPU interop device was lost during D3D11 playback.");
            return false;
        }

        if (!_isMediaActive)
        {
            pool.ReapCompletedRetiredSlots();
            return false;
        }

        int pixelWidth = Volatile.Read(ref _targetPixelWidth);
        int pixelHeight = Volatile.Read(ref _targetPixelHeight);
        if (pixelWidth <= 0 || pixelHeight <= 0)
        {
            return false;
        }

        if (!pool.HasActiveSize(pixelWidth, pixelHeight))
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_isDeinitialized && _isD3D11Ready)
                {
                    SchedulePoolResize(pixelWidth, pixelHeight);
                }
            }, DispatcherPriority.Render);
            return false;
        }

        // Per mpv/render.h: all mpv_render_context_* calls (update + render) stay strictly
        // on this single dedicated render thread.
        bool mpvHasUpdate = host.ShouldRenderFrame();
        bool forceRedraw = Interlocked.Exchange(ref _forceNextMpvRender, 0) != 0;

        if (!MpvRenderDecision.ShouldInvokeMpvRender(mpvHasUpdate, false, forceRedraw))
        {
            pool.ReapCompletedRetiredSlots();
            return false;
        }

        D3D11SharedSurfacePool.Slot? slot = null;
        TaskCompletionSource? presentGate = null;
        long poolGeneration = 0;

        for (int acquireAttempt = 0; acquireAttempt < 2; acquireAttempt++)
        {
            if (pool.TryAcquireAvailableSlot(
                    out slot,
                    out presentGate,
                    out poolGeneration,
                    out Task? earliestInFlight) &&
                slot is not null &&
                presentGate is not null &&
                slot.ImportedImage is not null)
            {
                break;
            }

            slot = null;
            presentGate = null;

            if (acquireAttempt == 0 && earliestInFlight is not null && !cancellationToken.IsCancellationRequested)
            {
                try
                {
                    _ = earliestInFlight.Wait(SlotWaitTimeoutMs, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
                catch (AggregateException)
                {
                    // Handled by present fault callback.
                }
            }
            else
            {
                // All 3 slots remain in-flight; preserve the pending redraw and retry on next signal.
                Interlocked.Exchange(ref _forceNextMpvRender, 1);
                if (earliestInFlight is not null)
                {
                    _ = earliestInFlight.ContinueWith(
                        _ => SignalRenderThread(),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                }

                return false;
            }
        }

        if (slot is null || presentGate is null)
        {
            Interlocked.Exchange(ref _forceNextMpvRender, 1);
            return false;
        }

        int acquireHr = D3D11NativeInterop.AcquireKeyedMutex(
            slot.KeyedMutexPtr,
            key: 0,
            timeoutMs: KeyedMutexAcquireTimeoutMs);

        if (!D3D11NativeInterop.IsAcquireSyncSuccess(acquireHr))
        {
            presentGate.TrySetResult();
            Dispatcher.UIThread.Post(() => HandleAcquireMutexFailure(acquireHr), DispatcherPriority.Render);
            return false;
        }

        Interlocked.Exchange(ref _consecutiveAcquireTimeouts, 0);

        try
        {
            host.RenderD3D11(slot.TexturePtr);
        }
        catch (Exception ex)
        {
            _ = D3D11NativeInterop.ReleaseKeyedMutex(slot.KeyedMutexPtr, key: 0);
            presentGate.TrySetResult();
            TriggerFallbackToAngle($"libmpv RenderD3D11 threw an exception: {ex.Message}");
            return false;
        }

        int releaseHr = D3D11NativeInterop.ReleaseKeyedMutex(slot.KeyedMutexPtr, key: 1);
        if (releaseHr < 0)
        {
            presentGate.TrySetResult();
            TriggerFallbackToAngle($"IDXGIKeyedMutex::ReleaseSync(1) failed with HRESULT 0x{releaseHr:X8}.");
            return false;
        }

        // Slot is already marked pending-present via presentGate.Task (acquired atomically inside
        // TryAcquireAvailableSlot), so the render thread cannot re-acquire it prematurely and
        // resize/teardown cannot dispose it while the UI handoff or compositor snapshot is in-flight.
        Dispatcher.UIThread.Post(() =>
        {
            if (_isDeinitialized ||
                !_isD3D11Ready ||
                cancellationToken.IsCancellationRequested ||
                !ReferenceEquals(_drawingSurface, drawingSurface) ||
                slot.IsRetired ||
                slot.IsDisposed ||
                !pool.IsCurrentGeneration(poolGeneration) ||
                slot.ImportedImage is not { } importedImage)
            {
                RestoreKeyedMutexToProducer(slot);
                presentGate.TrySetResult();
                return;
            }

            try
            {
                Task presentTask = drawingSurface.UpdateWithKeyedMutexAsync(
                    importedImage,
                    acquireIndex: 1,
                    releaseIndex: 0);

                _consecutivePresentFaults = 0;

                if (presentTask.IsCompleted)
                {
                    if (presentTask.IsFaulted && presentTask.Exception is not null)
                    {
                        OnPresentTaskFaulted(presentTask.Exception.GetBaseException());
                    }

                    presentGate.TrySetResult();
                }
                else
                {
                    _ = presentTask.ContinueWith(
                        t =>
                        {
                            if (t.IsFaulted && t.Exception is not null)
                            {
                                OnPresentTaskFaulted(t.Exception.GetBaseException());
                            }

                            presentGate.TrySetResult();
                        },
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                }

                if (!_firstFrameNotified)
                {
                    _firstFrameNotified = true;
                    FirstFramePresented?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (Exception ex)
            {
                RestoreKeyedMutexToProducer(slot);
                presentGate.TrySetResult();
                OnPresentTaskFaulted(ex);
            }
        }, DispatcherPriority.Send);

        return true;
    }

    private static void RestoreKeyedMutexToProducer(D3D11SharedSurfacePool.Slot slot)
    {
        nint mutexPtr = slot.KeyedMutexPtr;
        if (mutexPtr == nint.Zero || slot.IsDisposed)
        {
            return;
        }

        _ = D3D11NativeInterop.AcquireKeyedMutex(mutexPtr, key: 1, timeoutMs: 0);
        _ = D3D11NativeInterop.ReleaseKeyedMutex(mutexPtr, key: 0);
    }

    private void HandleAcquireMutexFailure(int hr)
    {
        if (hr == D3D11NativeInterop.WaitTimeout)
        {
            int count = ++_consecutiveAcquireTimeouts;
            Trace.WriteLine(
                $"[AvioX.D3D11] IDXGIKeyedMutex::AcquireSync(0) timed out (consecutive={count}/{MaxConsecutiveAcquireTimeouts}); skipping frame.");

            if (count >= MaxConsecutiveAcquireTimeouts)
            {
                TriggerFallbackToAngle(
                    $"IDXGIKeyedMutex::AcquireSync timed out {count} consecutive times.");
                return;
            }

            Interlocked.Exchange(ref _forceNextMpvRender, 1);
            SignalRenderThread();
            return;
        }

        string label = hr == D3D11NativeInterop.WaitAbandoned
            ? "WAIT_ABANDONED"
            : $"HRESULT 0x{hr:X8}";
        Trace.WriteLine($"[AvioX.D3D11] IDXGIKeyedMutex::AcquireSync(0) failed with {label}; triggering ANGLE fallback.");
        TriggerFallbackToAngle($"Shared D3D11 texture synchronization failed ({label}).");
    }

    private void OnPresentTaskFaulted(Exception ex)
    {
        if (_isDeinitialized)
        {
            return;
        }

        int faults = Interlocked.Increment(ref _consecutivePresentFaults);
        Trace.WriteLine(
            $"[AvioX.D3D11] CompositionDrawingSurface.UpdateWithKeyedMutexAsync failed (count={faults}): {ex.Message}");

        if (faults >= MaxConsecutivePresentFaults || _gpuInterop?.IsLost == true)
        {
            Dispatcher.UIThread.Post(() =>
                TriggerFallbackToAngle($"CompositionDrawingSurface update failed: {ex.Message}"));
        }
    }

    private void SchedulePoolResize(int targetWidth, int targetHeight)
    {
        if (_resizeInFlight && _pendingResizeWidth == targetWidth && _pendingResizeHeight == targetHeight)
        {
            return;
        }

        CancelPendingResize();
        _pendingResizeWidth = targetWidth;
        _pendingResizeHeight = targetHeight;
        _resizeInFlight = true;

        int generation = ++_resizeGeneration;
        CancellationTokenSource resizeCts = CancellationTokenSource.CreateLinkedTokenSource(
            _lifecycleCts?.Token ?? CancellationToken.None);
        _resizeCts = resizeCts;

        _ = ResizePoolAsync(targetWidth, targetHeight, generation, resizeCts.Token);
    }

    private async Task ResizePoolAsync(int width, int height, int generation, CancellationToken ct)
    {
        D3D11SharedSurfacePool? pool = _surfacePool;
        if (pool is null)
        {
            return;
        }

        try
        {
            bool recreated = await pool.RecreateAsync(width, height, ct);
            if (_isDeinitialized || ct.IsCancellationRequested || generation != _resizeGeneration)
            {
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (_isDeinitialized || generation != _resizeGeneration)
                {
                    return;
                }

                _resizeInFlight = false;
                if (recreated)
                {
                    Interlocked.Exchange(ref _forceNextMpvRender, 1);
                    SignalRenderThread();
                }
                else
                {
                    TriggerFallbackToAngle($"Failed to resize shared D3D11 textures to {width}x{height}.");
                }
            }, DispatcherPriority.Render);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer resize or control detach.
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[AvioX.D3D11] Shared texture resize ({width}x{height}) failed: {ex.Message}");
            Dispatcher.UIThread.Post(() =>
            {
                if (!_isDeinitialized && generation == _resizeGeneration)
                {
                    _resizeInFlight = false;
                    TriggerFallbackToAngle($"Shared D3D11 texture resize failed: {ex.Message}");
                }
            });
        }
    }

    private void TriggerFallbackToAngle(string reason)
    {
        if (_isDeinitialized)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => TriggerFallbackToAngle(reason));
            return;
        }

        if (Interlocked.Exchange(ref _fallbackTriggered, 1) != 0)
        {
            return;
        }

        string fallbackMessage = $"[AvioX.D3D11] Requesting automatic fallback to ANGLE: {reason}";
        Trace.WriteLine(fallbackMessage);
        Console.Error.WriteLine(fallbackMessage);
        TeardownResources();

        FallbackToAngleRequested?.Invoke(this, reason);
    }

    private void TeardownResources()
    {
        lock (_nativeResourceLock)
        {
            if (_isDeinitialized)
            {
                return;
            }

            _isDeinitialized = true;
            _isD3D11Ready = false;
        }

        Interlocked.Exchange(ref _forceNextMpvRender, 0);

        CancelPendingResize();

        CancellationTokenSource? lifecycleCts = _lifecycleCts;
        _lifecycleCts = null;
        if (lifecycleCts is not null)
        {
            try
            {
                lifecycleCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignore.
            }

            lifecycleCts.Dispose();
        }

        SignalRenderThread();

        IMpvRenderHost? host = _renderHost;
        if (host is not null)
        {
            host.FrameReady -= OnFrameReady;
        }

        // 1. Detach visual from Avalonia's composition tree first so no new frames sample the surface.
        try
        {
            ElementComposition.SetElementChildVisual(this, null);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[AvioX.D3D11] SetElementChildVisual(null) warning: {ex.Message}");
        }

        if (_surfaceVisual is not null)
        {
            _surfaceVisual.Surface = null;
            _surfaceVisual = null;
        }

        if (_drawingSurface is not null)
        {
            _drawingSurface.Dispose();
            _drawingSurface = null;
        }

        _gpuInterop = null;

        // 2. Join the dedicated D3D11 render thread (never blocks on UI thread, so Join is
        //    deadlock-free), then drain in-flight compositor updates and release resources.
        Thread? renderThread = Interlocked.Exchange(ref _renderThread, null);
        if (renderThread is not null && renderThread.IsAlive && renderThread != Thread.CurrentThread)
        {
            _ = renderThread.Join(millisecondsTimeout: 250);
        }

        D3D11SharedSurfacePool? pool = _surfacePool;
        _surfacePool = null;
        pool?.DisposeBounded(TimeSpan.FromMilliseconds(150));

        // 3. Free libmpv D3D11 render context (releases libmpv's AddRef on ID3D11Device & d3d11va resources)
        //    and release D3D11 COM pointers atomically under _nativeResourceLock.
        lock (_nativeResourceLock)
        {
            host?.Deinitialize();
            D3D11NativeInterop.SafeReleaseCom(ref _d3d11ImmediateContext);
            D3D11NativeInterop.SafeReleaseCom(ref _d3d11Device);
        }
    }

    private void CancelPendingResize()
    {
        _resizeGeneration++;
        _resizeInFlight = false;
        _pendingResizeWidth = 0;
        _pendingResizeHeight = 0;

        CancellationTokenSource? resizeCts = _resizeCts;
        _resizeCts = null;
        if (resizeCts is not null)
        {
            try
            {
                resizeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignore.
            }

            resizeCts.Dispose();
        }
    }

    private void OnFrameReady(object? sender, EventArgs e)
    {
        if (_isDeinitialized || !_isD3D11Ready)
        {
            return;
        }

        SignalRenderThread();
    }

    private void SignalRenderThread()
    {
        try
        {
            _renderSignal.Set();
        }
        catch (ObjectDisposedException)
        {
            // Ignore during teardown.
        }
    }

    private void UpdateCachedTargetPixelSize()
    {
        (int pixelWidth, int pixelHeight) = ComputeTargetPixelSize();
        Volatile.Write(ref _targetPixelWidth, pixelWidth);
        Volatile.Write(ref _targetPixelHeight, pixelHeight);
    }

    private void SyncSurfaceVisualSize()
    {
        if (_surfaceVisual is not null)
        {
            _surfaceVisual.Size = new Vector2((float)Math.Max(0.0, Bounds.Width), (float)Math.Max(0.0, Bounds.Height));
        }
    }

    private (int Width, int Height) ComputeTargetPixelSize()
    {
        if (_attachedTopLevel is not null && _attachedTopLevel.RenderScaling > 0.0)
        {
            _cachedRenderScaling = _attachedTopLevel.RenderScaling;
        }

        double scaling = _cachedRenderScaling > 0.0 ? _cachedRenderScaling : 1.0;
        int pixelWidth = (int)Math.Round(Bounds.Width * scaling);
        int pixelHeight = (int)Math.Round(Bounds.Height * scaling);
        return (pixelWidth, pixelHeight);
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

    private static bool TrySelectHandleDescriptor(
        ICompositionGpuInterop interop,
        out string? handleDescriptor,
        out bool useNtHandle)
    {
        IReadOnlyList<string> supported = interop.SupportedImageHandleTypes;

        if (ContainsOrdinal(supported, KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureNtHandle) &&
            interop.GetSynchronizationCapabilities(KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureNtHandle)
                .HasFlag(CompositionGpuImportedImageSynchronizationCapabilities.KeyedMutex))
        {
            handleDescriptor = KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureNtHandle;
            useNtHandle = true;
            return true;
        }

        if (ContainsOrdinal(supported, KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle) &&
            interop.GetSynchronizationCapabilities(KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle)
                .HasFlag(CompositionGpuImportedImageSynchronizationCapabilities.KeyedMutex))
        {
            handleDescriptor = KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle;
            useNtHandle = false;
            return true;
        }

        handleDescriptor = null;
        useNtHandle = false;
        return false;
    }

    private static bool ContainsOrdinal(IReadOnlyList<string> items, string target)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i], target, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
