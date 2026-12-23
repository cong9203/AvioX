using System.Diagnostics;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace AvioX.App.Controls;

/// <summary>
/// Manages a double-buffered ring of shared D3D11 textures imported into Avalonia's compositor
/// with IDXGIKeyedMutex synchronization, safe deferred disposal on resize/idle, and bounded teardown.
/// </summary>
internal sealed class D3D11SharedSurfacePool
{
    private const int RingSlotCount = 2;

    private readonly ICompositionGpuInterop _interop;
    private readonly nint _d3d11Device;
    private readonly string _handleDescriptor;
    private readonly bool _useNtHandle;
    private readonly List<Slot> _retiredSlots = [];

    private Slot[]? _activeSlots;
    private int _nextSlotIndex;
    private int _width;
    private int _height;
    private bool _disposed;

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

    public int Width => _width;

    public int Height => _height;

    public bool HasActiveSize(int width, int height)
    {
        return !_disposed &&
               _activeSlots is { Length: > 0 } &&
               _width == width &&
               _height == height;
    }

    /// <summary>
    /// Allocates and imports a fresh double-buffered ring at the requested physical dimensions,
    /// retiring any previous slots for deferred disposal once their in-flight presents complete.
    /// </summary>
    public async Task<bool> RecreateAsync(int width, int height, CancellationToken cancellationToken)
    {
        if (_disposed || width <= 0 || height <= 0 || _interop.IsLost)
        {
            return false;
        }

        Slot[] newSlots = new Slot[RingSlotCount];
        int createdCount = 0;

        try
        {
            for (int i = 0; i < RingSlotCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                Slot slot = await CreateSlotAsync(width, height);
                newSlots[i] = slot;
                createdCount++;
            }

            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                DisposeSlotsImmediate(newSlots, createdCount);
                return false;
            }

            RetireActiveSlots();
            _activeSlots = newSlots;
            _nextSlotIndex = 0;
            _width = width;
            _height = height;
            ReapCompletedRetiredSlots();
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
    /// Attempts to claim a ring slot whose previous compositor snapshot has completed.
    /// Returns false if all slots are still in-flight (wait on <paramref name="earliestInFlight"/>).
    /// </summary>
    public bool TryAcquireAvailableSlot(out Slot? slot, out Task? earliestInFlight)
    {
        slot = null;
        earliestInFlight = null;

        if (_disposed || _activeSlots is not { Length: > 0 } slots)
        {
            return false;
        }

        ReapCompletedRetiredSlots();

        for (int attempt = 0; attempt < slots.Length; attempt++)
        {
            int index = (_nextSlotIndex + attempt) % slots.Length;
            Slot candidate = slots[index];
            Task? inFlight = candidate.InFlightPresentTask;

            if (inFlight is null || inFlight.IsCompleted)
            {
                _nextSlotIndex = (index + 1) % slots.Length;
                slot = candidate;
                return true;
            }

            earliestInFlight ??= inFlight;
        }

        return false;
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

        RetireActiveSlots();
        ReapCompletedRetiredSlots();

        for (int i = 0; i < _retiredSlots.Count; i++)
        {
            Slot pending = _retiredSlots[i];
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

    public void ReapCompletedRetiredSlots()
    {
        for (int i = _retiredSlots.Count - 1; i >= 0; i--)
        {
            Slot retired = _retiredSlots[i];
            if (retired.InFlightPresentTask is null || retired.InFlightPresentTask.IsCompleted)
            {
                _retiredSlots.RemoveAt(i);
                retired.DisposeResources();
            }
        }
    }

    /// <summary>
    /// Drains all in-flight compositor updates within a bounded timeout and releases all imported images and COM pointers.
    /// </summary>
    public void DisposeBounded(TimeSpan drainTimeout)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RetireActiveSlots();

        if (_retiredSlots.Count == 0)
        {
            return;
        }

        List<Task> pendingTasks = [];
        foreach (Slot slot in _retiredSlots)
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

        foreach (Slot slot in _retiredSlots)
        {
            slot.DisposeResources();
        }

        _retiredSlots.Clear();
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

    private void RetireActiveSlots()
    {
        if (_activeSlots is { Length: > 0 } current)
        {
            for (int i = 0; i < current.Length; i++)
            {
                _retiredSlots.Add(current[i]);
            }

            _activeSlots = null;
        }

        _nextSlotIndex = 0;
        _width = 0;
        _height = 0;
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

        public nint TexturePtr => _texturePtr;

        public nint KeyedMutexPtr => _keyedMutexPtr;

        public ICompositionImportedGpuImage? ImportedImage => _importedImage;

        public int Width { get; }

        public int Height { get; }

        public Task? InFlightPresentTask { get; private set; }

        public void TrackPresent(Task presentTask, Action<Exception> onFaulted)
        {
            InFlightPresentTask = presentTask;

            if (!presentTask.IsCompletedSuccessfully)
            {
                _ = presentTask.ContinueWith(
                    t =>
                    {
                        if (t.IsFaulted && t.Exception is not null)
                        {
                            onFaulted(t.Exception.GetBaseException());
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted,
                    TaskScheduler.Default);
            }
        }

        public void DisposeResources()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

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
