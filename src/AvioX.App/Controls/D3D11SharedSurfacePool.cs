using System.Diagnostics;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace AvioX.App.Controls;

/// <summary>
/// Manages a triple-buffered ring of shared D3D11 textures imported into Avalonia's compositor
/// with IDXGIKeyedMutex synchronization, safe deferred disposal on resize/idle, and bounded teardown.
/// </summary>
internal sealed class D3D11SharedSurfacePool
{
    internal const int DefaultRingSlotCount = 3;

    private readonly ICompositionGpuInterop _interop;
    private readonly nint _d3d11Device;
    private readonly string _handleDescriptor;
    private readonly bool _useNtHandle;
    private readonly Lock _poolLock = new();
    private readonly List<Slot> _retiredSlots = [];

    private Slot[]? _activeSlots;
    private int _nextSlotIndex;
    private int _width;
    private int _height;
    private long _poolGeneration;
    private volatile bool _disposed;

    public D3D11SharedSurfacePool(
        ICompositionGpuInterop interop,
        nint d3d11Device,
        string handleDescriptor,
        bool useNtHandle)
    {
        ArgumentNullException.ThrowIfNull(interop);
        ArgumentException.ThrowIfNullOrWhiteSpace(handleDescriptor);

        _interop = interop;
        _d3d11Device = d3d11Device;
        _handleDescriptor = handleDescriptor;
        _useNtHandle = useNtHandle;
    }

    public int Width
    {
        get
        {
            lock (_poolLock)
            {
                return _width;
            }
        }
    }

    public int Height
    {
        get
        {
            lock (_poolLock)
            {
                return _height;
            }
        }
    }

    public long CurrentGeneration => Volatile.Read(ref _poolGeneration);

    public bool IsCurrentGeneration(long generation)
    {
        return !_disposed && Volatile.Read(ref _poolGeneration) == generation;
    }

    public bool HasActiveSize(int width, int height)
    {
        lock (_poolLock)
        {
            return !_disposed &&
                   _activeSlots is { Length: > 0 } &&
                   _width == width &&
                   _height == height;
        }
    }

    /// <summary>
    /// Allocates and imports a fresh triple-buffered ring at the requested physical dimensions,
    /// retiring any previous slots for deferred disposal once their in-flight presents complete.
    /// </summary>
    public async Task<bool> RecreateAsync(int width, int height, CancellationToken cancellationToken)
    {
        if (_disposed || width <= 0 || height <= 0 || _interop.IsLost)
        {
            return false;
        }

        Slot[] newSlots = new Slot[DefaultRingSlotCount];
        int createdCount = 0;

        try
        {
            for (int i = 0; i < DefaultRingSlotCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                Slot slot = await CreateSlotAsync(width, height);
                newSlots[i] = slot;
                createdCount++;
            }

            List<Slot>? toDispose = null;
            lock (_poolLock)
            {
                if (_disposed || cancellationToken.IsCancellationRequested)
                {
                    DisposeSlotsImmediate(newSlots, createdCount);
                    return false;
                }

                long nextGeneration = _poolGeneration + 1;
                Volatile.Write(ref _poolGeneration, nextGeneration);
                for (int i = 0; i < newSlots.Length; i++)
                {
                    newSlots[i].SetPoolGeneration(nextGeneration);
                }

                RetireActiveSlotsLocked();
                _activeSlots = newSlots;
                _nextSlotIndex = 0;
                _width = width;
                _height = height;
                toDispose = CollectCompletedRetiredSlotsLocked();
            }

            DisposeSlotList(toDispose);
            return true;
        }
        catch (OperationCanceledException)
        {
            DisposeSlotsImmediate(newSlots, createdCount);
            return false;
        }
        catch
        {
            DisposeSlotsImmediate(newSlots, createdCount);
            throw;
        }
    }

    /// <summary>
    /// Attempts to claim a ring slot whose previous render and compositor snapshot have completed.
    /// Atomically marks the claimed slot as pending-present via <paramref name="presentGate"/> so
    /// concurrent render iterations, resizes, or teardown cannot reuse or dispose it prematurely.
    /// Returns false if all slots are still in-flight (wait on <paramref name="earliestInFlight"/>).
    /// </summary>
    public bool TryAcquireAvailableSlot(
        out Slot? slot,
        out TaskCompletionSource? presentGate,
        out long poolGeneration,
        out Task? earliestInFlight)
    {
        slot = null;
        presentGate = null;
        poolGeneration = 0;
        earliestInFlight = null;

        List<Slot>? toDispose = null;
        try
        {
            lock (_poolLock)
            {
                if (_disposed || _activeSlots is not { Length: > 0 } slots)
                {
                    return false;
                }

                toDispose = CollectCompletedRetiredSlotsLocked();

                for (int attempt = 0; attempt < slots.Length; attempt++)
                {
                    int index = (_nextSlotIndex + attempt) % slots.Length;
                    Slot candidate = slots[index];
                    Task? inFlight = candidate.InFlightPresentTask;

                    if (inFlight is null || inFlight.IsCompleted)
                    {
                        _nextSlotIndex = (index + 1) % slots.Length;
                        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        candidate.MarkPendingPresent(gate.Task);
                        slot = candidate;
                        presentGate = gate;
                        poolGeneration = _poolGeneration;
                        return true;
                    }

                    earliestInFlight ??= inFlight;
                }

                return false;
            }
        }
        finally
        {
            DisposeSlotList(toDispose);
        }
    }

    /// <summary>
    /// Releases active shared textures when returning to the idle canvas so 4K VRAM/RAM is reclaimed
    /// immediately once any final in-flight compositor snapshot finishes.
    /// </summary>
    public void ReleaseIdleSurfaces()
    {
        if (_disposed)
        {
            return;
        }

        List<Slot>? toDispose;
        List<Slot>? pendingDisposal = null;

        lock (_poolLock)
        {
            if (_disposed)
            {
                return;
            }

            Volatile.Write(ref _poolGeneration, _poolGeneration + 1);
            RetireActiveSlotsLocked();
            toDispose = CollectCompletedRetiredSlotsLocked();

            for (int i = 0; i < _retiredSlots.Count; i++)
            {
                Slot pending = _retiredSlots[i];
                if (pending.InFlightPresentTask is { IsCompleted: false })
                {
                    pendingDisposal ??= [];
                    pendingDisposal.Add(pending);
                }
            }
        }

        DisposeSlotList(toDispose);

        if (pendingDisposal is not null)
        {
            for (int i = 0; i < pendingDisposal.Count; i++)
            {
                Slot pending = pendingDisposal[i];
                if (pending.InFlightPresentTask is { IsCompleted: false } inFlight)
                {
                    _ = inFlight.ContinueWith(
                        _ => Dispatcher.UIThread.Post(pending.DisposeResources),
                        CancellationToken.None,
                        TaskContinuationOptions.None,
                        TaskScheduler.Default);
                }
            }
        }
    }

    public void ReapCompletedRetiredSlots()
    {
        List<Slot>? toDispose;
        lock (_poolLock)
        {
            toDispose = CollectCompletedRetiredSlotsLocked();
        }

        DisposeSlotList(toDispose);
    }

    /// <summary>
    /// Drains all in-flight compositor updates within a bounded timeout and releases all imported images and COM pointers.
    /// </summary>
    public void DisposeBounded(TimeSpan drainTimeout)
    {
        List<Slot> slotsToDrain;
        lock (_poolLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Volatile.Write(ref _poolGeneration, _poolGeneration + 1);
            RetireActiveSlotsLocked();

            if (_retiredSlots.Count == 0)
            {
                return;
            }

            slotsToDrain = [.. _retiredSlots];
            _retiredSlots.Clear();
        }

        List<Task> pendingTasks = [];
        foreach (Slot slot in slotsToDrain)
        {
            if (slot.InFlightPresentTask is { IsCompleted: false } task)
            {
                pendingTasks.Add(task);
            }
        }

        if (pendingTasks.Count > 0)
        {
            try
            {
                _ = Task.WhenAll(pendingTasks).Wait(drainTimeout);
            }
            catch (AggregateException)
            {
                // Expected if compositor surface was torn down during shutdown.
            }
            catch (ObjectDisposedException)
            {
                // Ignore during shutdown.
            }
        }

        foreach (Slot slot in slotsToDrain)
        {
            slot.DisposeResources();
        }
    }

    private async Task<Slot> CreateSlotAsync(int width, int height)
    {
        if (!D3D11NativeInterop.TryCreateSharedTexture2D(
                _d3d11Device,
                width,
                height,
                _useNtHandle,
                out nint texture,
                out nint keyedMutex,
                out nint sharedHandle,
                out string? error))
        {
            throw new InvalidOperationException(error ?? "Failed to create shared D3D11 texture.");
        }

        ICompositionImportedGpuImage? importedImage = null;
        try
        {
            PlatformHandle platformHandle = new(sharedHandle, _handleDescriptor);
            PlatformGraphicsExternalImageProperties properties = new()
            {
                Width = width,
                Height = height,
                Format = PlatformGraphicsExternalImageFormat.R8G8B8A8UNorm,
                TopLeftOrigin = true
            };

            // ICompositionGpuInterop.ImportImage accesses the Avalonia Compositor and must run on the UI thread.
            importedImage = Dispatcher.UIThread.CheckAccess()
                ? _interop.ImportImage(platformHandle, properties)
                : await Dispatcher.UIThread.InvokeAsync(() => _interop.ImportImage(platformHandle, properties));

            await importedImage.ImportCompleted;

            // Per Microsoft Learn (IDXGIResource1::CreateSharedHandle) and Avalonia ImportCompleted contract:
            // once ImportCompleted finishes, close our NT handle immediately to prevent kernel handle leaks.
            if (_useNtHandle)
            {
                D3D11NativeInterop.SafeCloseHandle(ref sharedHandle);
            }

            Slot slot = new(texture, keyedMutex, importedImage, width, height);
            texture = nint.Zero;
            keyedMutex = nint.Zero;
            importedImage = null;
            return slot;
        }
        finally
        {
            if (_useNtHandle && sharedHandle != nint.Zero)
            {
                D3D11NativeInterop.SafeCloseHandle(ref sharedHandle);
            }

            if (importedImage is not null)
            {
                DisposeImportedImageSafe(importedImage);
            }

            D3D11NativeInterop.SafeReleaseCom(ref keyedMutex);
            D3D11NativeInterop.SafeReleaseCom(ref texture);
        }
    }

    private void RetireActiveSlotsLocked()
    {
        if (_activeSlots is { Length: > 0 } current)
        {
            for (int i = 0; i < current.Length; i++)
            {
                current[i].MarkRetired();
                _retiredSlots.Add(current[i]);
            }

            _activeSlots = null;
        }

        _nextSlotIndex = 0;
        _width = 0;
        _height = 0;
    }

    private List<Slot>? CollectCompletedRetiredSlotsLocked()
    {
        List<Slot>? completed = null;
        for (int i = _retiredSlots.Count - 1; i >= 0; i--)
        {
            Slot retired = _retiredSlots[i];
            if (retired.InFlightPresentTask is null || retired.InFlightPresentTask.IsCompleted)
            {
                _retiredSlots.RemoveAt(i);
                completed ??= [];
                completed.Add(retired);
            }
        }

        return completed;
    }

    private static void DisposeSlotList(List<Slot>? slots)
    {
        if (slots is null)
        {
            return;
        }

        for (int i = 0; i < slots.Count; i++)
        {
            slots[i].DisposeResources();
        }
    }

    private static void DisposeSlotsImmediate(Slot[] slots, int count)
    {
        for (int i = 0; i < count; i++)
        {
            slots[i].DisposeResources();
        }
    }

    private static void DisposeImportedImageSafe(ICompositionImportedGpuImage image)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => DisposeImportedImageSafe(image));
            return;
        }

        try
        {
            ValueTask disposeTask = image.DisposeAsync();
            if (!disposeTask.IsCompleted)
            {
                _ = disposeTask.AsTask().ContinueWith(
                    static t =>
                    {
                        if (t.Exception is not null)
                        {
                            Trace.WriteLine($"[AvioX.D3D11] Imported image async dispose warning: {t.Exception.GetBaseException().Message}");
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted,
                    TaskScheduler.Default);
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[AvioX.D3D11] Imported image dispose warning: {ex.Message}");
        }
    }

    internal sealed class Slot
    {
        private nint _texturePtr;
        private nint _keyedMutexPtr;
        private ICompositionImportedGpuImage? _importedImage;
        private Task? _inFlightPresentTask;
        private long _poolGeneration;
        private int _retired;
        private int _disposed;

        public Slot(
            nint texturePtr,
            nint keyedMutexPtr,
            ICompositionImportedGpuImage importedImage,
            int width,
            int height)
        {
            _texturePtr = texturePtr;
            _keyedMutexPtr = keyedMutexPtr;
            _importedImage = importedImage;
            Width = width;
            Height = height;
        }

        public nint TexturePtr => Volatile.Read(ref _texturePtr);

        public nint KeyedMutexPtr => Volatile.Read(ref _keyedMutexPtr);

        public ICompositionImportedGpuImage? ImportedImage => Volatile.Read(ref _importedImage);

        public int Width { get; }

        public int Height { get; }

        public long PoolGeneration => Volatile.Read(ref _poolGeneration);

        public bool IsRetired => Volatile.Read(ref _retired) != 0;

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public Task? InFlightPresentTask => Volatile.Read(ref _inFlightPresentTask);

        public void SetPoolGeneration(long generation)
        {
            Volatile.Write(ref _poolGeneration, generation);
        }

        public void MarkRetired()
        {
            Volatile.Write(ref _retired, 1);
        }

        public void MarkPendingPresent(Task gateTask)
        {
            Volatile.Write(ref _inFlightPresentTask, gateTask);
        }

        public void DisposeResources()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            Volatile.Write(ref _retired, 1);

            ICompositionImportedGpuImage? imported = Interlocked.Exchange(ref _importedImage, null);
            if (imported is not null)
            {
                DisposeImportedImageSafe(imported);
            }

            D3D11NativeInterop.SafeReleaseCom(ref _keyedMutexPtr);
            D3D11NativeInterop.SafeReleaseCom(ref _texturePtr);
        }
    }
}
