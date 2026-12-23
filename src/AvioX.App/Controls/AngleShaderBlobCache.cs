using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace AvioX.App.Controls;

/// <summary>
/// Persists ANGLE D3D11 compiled shader/program binaries across launches via
/// <c>EGL_ANDROID_blob_cache</c> (<c>eglSetBlobCacheFuncsANDROID</c>) on Avalonia's loaded
/// <c>av_libglesv2.dll</c>, eliminating multi-second FXC (<c>D3DCompile</c>) stalls on repeat runs
/// without altering Liquid Glass optical shaders.
/// </summary>
internal static unsafe partial class AngleShaderBlobCache
{
    private const int MaxCachedEntries = 96;
    private const int MaxBlobSizeBytes = 4 * 1024 * 1024;
    private const int MaxKeySizeBytes = 1024;

    private static readonly Lock InitLock = new();
    private static readonly ConcurrentDictionary<string, byte[]> MemoryCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<Task, byte> PendingWriteTasks = new();
    private static readonly HashSet<nint> RegisteredDisplays = [];

    private static string? s_cacheDirectory;
    private static bool s_diskLoaded;
    private static int s_hitCount;
    private static int s_missCount;
    private static int s_storeCount;

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandle(string lpModuleName);

    public static int CachedEntryCount => MemoryCache.Count;

    public static (int Hits, int Misses, int Stores) Stats =>
        (Volatile.Read(ref s_hitCount), Volatile.Read(ref s_missCount), Volatile.Read(ref s_storeCount));

    public static string GetDefaultCacheDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "AvioX", "angle-shader-cache");
    }

    /// <summary>
    /// Preloads existing binary cache entries from disk into memory (safe to call from any thread).
    /// </summary>
    public static void PreloadFromDisk(string? cacheDirectory = null)
    {
        lock (InitLock)
        {
            if (s_diskLoaded)
            {
                return;
            }

            s_diskLoaded = true;
            s_cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory)
                ? GetDefaultCacheDirectory()
                : cacheDirectory;

            if (!Directory.Exists(s_cacheDirectory))
            {
                return;
            }

            try
            {
                foreach (string filePath in Directory.EnumerateFiles(s_cacheDirectory, "*.blob"))
                {
                    if (MemoryCache.Count >= MaxCachedEntries)
                    {
                        break;
                    }

                    string fileName = Path.GetFileNameWithoutExtension(filePath);
                    if (string.IsNullOrWhiteSpace(fileName))
                    {
                        continue;
                    }

                    FileInfo info = new(filePath);
                    if (info.Length <= 0 || info.Length > MaxBlobSizeBytes)
                    {
                        continue;
                    }

                    byte[] data = File.ReadAllBytes(filePath);
                    if (data.Length > 0)
                    {
                        MemoryCache[fileName] = data;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Trace.WriteLine($"[AvioX.AngleCache] Disk preload warning: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Hooks <c>eglSetBlobCacheFuncsANDROID</c> on the current thread's active ANGLE <c>EGLDisplay</c>.
    /// Must be called on a thread with a current ANGLE EGL context (e.g. Avalonia's render thread).
    /// </summary>
    public static bool TryRegisterOnCurrentDisplay()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        PreloadFromDisk();

        nint module = GetModuleHandle("av_libglesv2.dll");
        if (module == nint.Zero)
        {
            return false;
        }

        if (!TryGetAnyExport(module, "EGL_GetCurrentDisplay", "eglGetCurrentDisplay", out nint pGetCurrentDisplay) ||
            !TryGetAnyExport(module, "EGL_GetProcAddress", "eglGetProcAddress", out nint pGetProcAddress))
        {
            return false;
        }

        var eglGetCurrentDisplay = (delegate* unmanaged[Stdcall]<nint>)pGetCurrentDisplay;
        nint display = eglGetCurrentDisplay();
        if (display == nint.Zero)
        {
            return false;
        }

        return TryRegisterOnDisplay(module, pGetProcAddress, display);
    }

    internal static bool TryRegisterOnDisplay(nint module, nint pGetProcAddress, nint display)
    {
        if (display == nint.Zero)
        {
            return false;
        }

        lock (InitLock)
        {
            if (RegisteredDisplays.Contains(display))
            {
                return true;
            }

            var eglGetProcAddress = (delegate* unmanaged[Stdcall]<byte*, nint>)pGetProcAddress;
            nint pSetBlobFuncs = nint.Zero;

            ReadOnlySpan<byte> procName = "eglSetBlobCacheFuncsANDROID\0"u8;
            fixed (byte* namePtr = procName)
            {
                pSetBlobFuncs = eglGetProcAddress(namePtr);
            }

            if (pSetBlobFuncs == nint.Zero)
            {
                _ = TryGetAnyExport(module, "EGL_SetBlobCacheFuncsANDROID", "eglSetBlobCacheFuncsANDROID", out pSetBlobFuncs);
            }

            if (pSetBlobFuncs == nint.Zero)
            {
                return false;
            }

            var eglSetBlobCacheFuncs =
                (delegate* unmanaged[Stdcall]<nint, delegate* unmanaged[Stdcall]<void*, nint, void*, nint, void>, delegate* unmanaged[Stdcall]<void*, nint, void*, nint, nint>, void>)pSetBlobFuncs;

            eglSetBlobCacheFuncs(display, &OnSetBlob, &OnGetBlob);
            RegisteredDisplays.Add(display);
            return true;
        }
    }

    private static bool TryGetAnyExport(nint module, string primary, string fallback, out nint address)
    {
        return NativeLibrary.TryGetExport(module, primary, out address) ||
               NativeLibrary.TryGetExport(module, fallback, out address);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnSetBlob(void* key, nint keySize, void* value, nint valueSize)
    {
        if (key == null || value == null ||
            keySize <= 0 || keySize > MaxKeySizeBytes ||
            valueSize <= 0 || valueSize > MaxBlobSizeBytes)
        {
            return;
        }

        try
        {
            string hashKey = ComputeHashKey(new ReadOnlySpan<byte>(key, (int)keySize));
            byte[] payload = new byte[(int)valueSize];
            new ReadOnlySpan<byte>(value, (int)valueSize).CopyTo(payload);

            if (MemoryCache.Count < MaxCachedEntries || MemoryCache.ContainsKey(hashKey))
            {
                MemoryCache[hashKey] = payload;
                Interlocked.Increment(ref s_storeCount);
                PersistBlobAsync(hashKey, payload);
            }
        }
        catch
        {
            // Never allow managed exceptions to cross native EGL callback boundaries.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint OnGetBlob(void* key, nint keySize, void* value, nint valueSize)
    {
        if (key == null || keySize <= 0 || keySize > MaxKeySizeBytes)
        {
            return 0;
        }

        try
        {
            string hashKey = ComputeHashKey(new ReadOnlySpan<byte>(key, (int)keySize));
            if (!MemoryCache.TryGetValue(hashKey, out byte[]? cached) || cached.Length == 0)
            {
                Interlocked.Increment(ref s_missCount);
                return 0;
            }

            if (value != null && valueSize >= cached.Length)
            {
                cached.CopyTo(new Span<byte>(value, cached.Length));
                Interlocked.Increment(ref s_hitCount);
            }

            return cached.Length;
        }
        catch
        {
            return 0;
        }
    }

    private static string ComputeHashKey(ReadOnlySpan<byte> keyBytes)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(keyBytes, hash);
        return Convert.ToHexString(hash);
    }

    /// <summary>
    /// Waits up to <paramref name="timeout"/> for any queued disk shader-cache writes to finish on shutdown.
    /// </summary>
    public static void FlushPendingWrites(TimeSpan timeout)
    {
        Task[] tasks = [.. PendingWriteTasks.Keys];
        if (tasks.Length == 0)
        {
            return;
        }

        try
        {
            _ = Task.WhenAll(tasks).Wait(timeout);
        }
        catch (AggregateException)
        {
            // Ignore best-effort cache persistence errors on shutdown.
        }
    }

    private static void PersistBlobAsync(string hashKey, byte[] payload)
    {
        string? directory = s_cacheDirectory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Task writeTask = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(directory);
                string finalPath = Path.Combine(directory, $"{hashKey}.blob");
                string tempPath = $"{finalPath}.{Guid.NewGuid():N}.tmp";

                try
                {
                    File.WriteAllBytes(tempPath, payload);
                    File.Move(tempPath, finalPath, overwrite: true);
                }
                catch
                {
                    if (File.Exists(tempPath))
                    {
                        try { File.Delete(tempPath); } catch { }
                    }
                }
            }
            catch
            {
                // Best-effort disk persistence.
            }
        });

        PendingWriteTasks[writeTask] = 0;
        _ = writeTask.ContinueWith(
            static t => PendingWriteTasks.TryRemove(t, out _),
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }
}
