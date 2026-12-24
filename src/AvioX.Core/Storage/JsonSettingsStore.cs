using System.Text.Json;
using System.Text.Json.Serialization;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;

namespace AvioX.Core.Storage;

public sealed class JsonSettingsStore : ISettingsStore, IDisposable
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters =
        {
            new LenientGlassTransparencyModeConverter(),
            new LenientResumePlaybackModeConverter(),
            new JsonStringEnumConverter()
        }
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
                string json = await File.ReadAllTextAsync(_settingsFilePath, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json))
                {
                    _current = AppSettings.Default;
                    return _current;
                }

                _current = DeserializeWithMigration(json);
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

            return DeserializeWithMigration(json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return AppSettings.Default;
        }
    }

    private static AppSettings DeserializeWithMigration(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json, DocumentOptions);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return AppSettings.Default;
        }

        AppSettings parsed = root.Deserialize<AppSettings>(SerializerOptions) ?? AppSettings.Default;

        bool hasGlassTransparency = false;
        bool hasLegacyBlurDisabled = false;
        bool hasVolumeBoostEnabled = false;
        bool hasLegacyBoostedMaxVolume = false;
        bool hasResumePlayback = false;
        bool? legacyAutoResumeEnabled = null;

        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, nameof(AppSettings.GlassTransparency), StringComparison.OrdinalIgnoreCase))
            {
                hasGlassTransparency = true;
            }
            else if (string.Equals(property.Name, "EnableLiveBlur", StringComparison.OrdinalIgnoreCase) &&
                     property.Value.ValueKind == JsonValueKind.False)
            {
                hasLegacyBlurDisabled = true;
            }
            else if (string.Equals(property.Name, nameof(AppSettings.VolumeBoostEnabled), StringComparison.OrdinalIgnoreCase))
            {
                hasVolumeBoostEnabled = true;
            }
            else if (string.Equals(property.Name, "MaxVolumePercent", StringComparison.OrdinalIgnoreCase) &&
                     property.Value.ValueKind == JsonValueKind.Number &&
                     property.Value.TryGetInt32(out int legacyMaxVolume) &&
                     legacyMaxVolume >= 125)
            {
                hasLegacyBoostedMaxVolume = true;
            }
            else if (string.Equals(property.Name, nameof(AppSettings.ResumePlayback), StringComparison.OrdinalIgnoreCase))
            {
                hasResumePlayback = true;
            }
            else if (string.Equals(property.Name, "AutoResumeEnabled", StringComparison.OrdinalIgnoreCase))
            {
                if (property.Value.ValueKind == JsonValueKind.True)
                {
                    legacyAutoResumeEnabled = true;
                }
                else if (property.Value.ValueKind == JsonValueKind.False)
                {
                    legacyAutoResumeEnabled = false;
                }
            }
        }

        if (!hasGlassTransparency && hasLegacyBlurDisabled)
        {
            parsed = parsed with { GlassTransparency = GlassTransparencyMode.Off };
        }

        if (!hasVolumeBoostEnabled && hasLegacyBoostedMaxVolume)
        {
            parsed = parsed with { VolumeBoostEnabled = true };
        }

        if (!hasResumePlayback && legacyAutoResumeEnabled.HasValue)
        {
            parsed = parsed with
            {
                ResumePlayback = legacyAutoResumeEnabled.Value
                    ? ResumePlaybackMode.Ask
                    : ResumePlaybackMode.Off
            };
        }

        // Rendering Backend picker was removed from Settings UI; migrate any legacy persisted
        // WGL/ANGLE value to native D3D11 so upgraded users are never trapped on ANGLE
        // (explicit overrides remain available via CLI --backend=d3d11|angle|wgl).
        if (parsed.RenderingBackend != RenderingBackend.D3D11)
        {
            parsed = parsed with { RenderingBackend = RenderingBackend.D3D11 };
        }

        return parsed.Normalize();
    }

    private sealed class LenientGlassTransparencyModeConverter : JsonConverter<GlassTransparencyMode>
    {
        public override GlassTransparencyMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                string? raw = reader.GetString();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    // Backward-compatibility: v0.3.0 persisted "Transparent", renamed to "Clear" in v0.3.1.
                    if (string.Equals(raw, "Transparent", StringComparison.OrdinalIgnoreCase))
                    {
                        return GlassTransparencyMode.Clear;
                    }

                    if (Enum.TryParse<GlassTransparencyMode>(raw, ignoreCase: true, out GlassTransparencyMode parsed) &&
                        Enum.IsDefined(parsed))
                    {
                        return parsed;
                    }
                }

                return GlassTransparencyMode.Default;
            }

            if (reader.TokenType == JsonTokenType.Number &&
                reader.TryGetInt32(out int numeric) &&
                Enum.IsDefined((GlassTransparencyMode)numeric))
            {
                return (GlassTransparencyMode)numeric;
            }

            reader.Skip();
            return GlassTransparencyMode.Default;
        }

        public override void Write(Utf8JsonWriter writer, GlassTransparencyMode value, JsonSerializerOptions options)
        {
            GlassTransparencyMode normalized = Enum.IsDefined(value) ? value : GlassTransparencyMode.Default;
            writer.WriteStringValue(normalized.ToString());
        }
    }

    private sealed class LenientResumePlaybackModeConverter : JsonConverter<ResumePlaybackMode>
    {
        public override ResumePlaybackMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.True)
            {
                return ResumePlaybackMode.Ask;
            }

            if (reader.TokenType == JsonTokenType.False)
            {
                return ResumePlaybackMode.Off;
            }

            if (reader.TokenType == JsonTokenType.String)
            {
                string? raw = reader.GetString();
                if (!string.IsNullOrWhiteSpace(raw) &&
                    Enum.TryParse<ResumePlaybackMode>(raw.Trim(), ignoreCase: true, out ResumePlaybackMode parsed) &&
                    Enum.IsDefined(parsed))
                {
                    return parsed;
                }

                return ResumePlaybackMode.Ask;
            }

            if (reader.TokenType == JsonTokenType.Number &&
                reader.TryGetInt32(out int numeric) &&
                Enum.IsDefined((ResumePlaybackMode)numeric))
            {
                return (ResumePlaybackMode)numeric;
            }

            reader.Skip();
            return ResumePlaybackMode.Ask;
        }

        public override void Write(Utf8JsonWriter writer, ResumePlaybackMode value, JsonSerializerOptions options)
        {
            ResumePlaybackMode normalized = Enum.IsDefined(value) ? value : ResumePlaybackMode.Ask;
            writer.WriteStringValue(normalized.ToString());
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
