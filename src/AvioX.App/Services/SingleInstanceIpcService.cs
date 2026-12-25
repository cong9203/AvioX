using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace AvioX.App.Services;

public sealed partial class SingleInstanceIpcService : IAsyncDisposable, IDisposable
{
    public const string DefaultPipeName = "AvioX.SingleInstance.v1";

    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listenTask;
    private bool _disposed;

    public SingleInstanceIpcService(string? pipeName = null)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? DefaultPipeName : pipeName.Trim();
    }

    public string PipeName => _pipeName;

    public event EventHandler<IReadOnlyList<string>>? ArgumentsReceived;

    /// <summary>
    /// Fast (<0.1 ms) per-user mutex check to detect whether this process is the primary instance,
    /// avoiding a 250 ms named-pipe connect timeout on every cold launch.
    /// </summary>
    public static bool TryAcquirePrimaryInstanceLock(out Mutex? primaryMutex, string? pipeName = null)
    {
        string targetPipe = string.IsNullOrWhiteSpace(pipeName) ? DefaultPipeName : pipeName.Trim();
        string mutexName = $@"Local\{targetPipe}.Mutex";
        primaryMutex = null;

        try
        {
            Mutex mutex = new(initiallyOwned: false, name: mutexName, out bool createdNew);
            if (createdNew)
            {
                primaryMutex = mutex;
                return true;
            }

            mutex.Dispose();
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static bool TryForwardToPrimary(
        IReadOnlyList<string> paths,
        string? pipeName = null,
        int connectTimeoutMs = 250)
    {
        return TryForwardToPrimaryAsync(paths, pipeName, connectTimeoutMs)
            .GetAwaiter()
            .GetResult();
    }

    public static async Task<bool> TryForwardToPrimaryAsync(
        IReadOnlyList<string> paths,
        string? pipeName = null,
        int connectTimeoutMs = 250,
        CancellationToken cancellationToken = default)
    {
        string targetPipe = string.IsNullOrWhiteSpace(pipeName) ? DefaultPipeName : pipeName.Trim();

        try
        {
            await using NamedPipeClientStream client = new(
                ".",
                targetPipe,
                PipeDirection.Out,
                PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);

            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(Math.Max(50, connectTimeoutMs));

            await client.ConnectAsync(timeoutCts.Token).ConfigureAwait(false);

            SingleInstancePayload payload = new(paths is string[] array ? array : [.. paths]);
            string json = JsonSerializer.Serialize(payload, SingleInstanceJsonContext.Default.SingleInstancePayload);
            byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");

            await client.WriteAsync(bytes, timeoutCts.Token).ConfigureAwait(false);
            await client.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void StartListening()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_listenTask is not null)
        {
            return;
        }

        _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _cts.CancelAsync().ConfigureAwait(false);

        Task? listenTask = _listenTask;
        if (listenTask is not null)
        {
            try
            {
                await listenTask.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Best-effort bounded wait on shutdown.
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown cancellation.
            }
        }

        _cts.Dispose();
    }

    private async Task ListenLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                using StreamReader reader = new(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                string? line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(line))
                {
                    SingleInstancePayload? payload = JsonSerializer.Deserialize(
                        line,
                        SingleInstanceJsonContext.Default.SingleInstancePayload);
                    string[] paths = payload?.Paths ?? [];
                    ArgumentsReceived?.Invoke(this, paths);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // Isolate malformed/dropped client connections so the pipe server stays alive.
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
            }
            finally
            {
                if (server is not null)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private sealed record SingleInstancePayload(string[] Paths);

    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
    [JsonSerializable(typeof(SingleInstancePayload))]
    private sealed partial class SingleInstanceJsonContext : JsonSerializerContext;
}
