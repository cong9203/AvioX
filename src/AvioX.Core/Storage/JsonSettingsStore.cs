using System.Text.Json;
using System.Text.Json.Serialization;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;

namespace AvioX.Core.Storage;

public sealed class JsonSettingsStore : ISettingsStore, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsFilePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings _current = AppSettings.Default;

    public JsonSettingsStore()
        : this(GetDefaultSettingsPath())
    {
    }

    public JsonSettingsStore(string settingsFilePath)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
        {
            throw new ArgumentException("Settings file path cannot be null or whitespace.", nameof(settingsFilePath));
        }

        _settingsFilePath = Path.GetFullPath(settingsFilePath);
    }

    public string SettingsFilePath => _settingsFilePath;

    public AppSettings Current => _current;

    public event EventHandler<AppSettings>? SettingsChanged;

    public static string GetDefaultSettingsPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "AvioX", "settings.json");
    }

    public AppSettings LoadSync()
    {
        _gate.Wait();
        try
        {
            AppSettings loaded = ReadFromDiskOrDefault();
            _current = loaded;
            return loaded;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                _current = AppSettings.Default;
                return _current;
            }

            try
            {
                await using FileStream stream = new(
                    _settingsFilePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read);

                if (stream.Length == 0)
                {
                    _current = AppSettings.Default;
                    return _current;
                }

                AppSettings? parsed = await JsonSerializer.DeserializeAsync<AppSettings>(
                    stream,
                    SerializerOptions,
                    cancellationToken).ConfigureAwait(false);

                _current = (parsed ?? AppSettings.Default).Normalize();
                return _current;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _current = AppSettings.Default;
                return _current;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AppSettings normalized = settings.Normalize();
        string? directory = Path.GetDirectoryName(_settingsFilePath);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = $"{_settingsFilePath}.{Guid.NewGuid():N}.tmp";

            try
            {
                await using (FileStream stream = new(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(
                        stream,
                        normalized,
                        SerializerOptions,
                        cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                File.Move(tempPath, _settingsFilePath, overwrite: true);
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }

            _current = normalized;
        }
        finally
        {
            _gate.Release();
        }

        SettingsChanged?.Invoke(this, normalized);
    }

    public async Task<AppSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
    {
        AppSettings defaults = AppSettings.Default;
        await SaveAsync(defaults, cancellationToken).ConfigureAwait(false);
        return defaults;
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private AppSettings ReadFromDiskOrDefault()
    {
        if (!File.Exists(_settingsFilePath))
        {
            return AppSettings.Default;
        }

        try
        {
            string json = File.ReadAllText(_settingsFilePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return AppSettings.Default;
            }

            AppSettings? parsed = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            return (parsed ?? AppSettings.Default).Normalize();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return AppSettings.Default;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp file.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of temp file.
        }
    }
}
