using System.Text.Json;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;

namespace AvioX.Core.Storage;

public sealed class JsonPlaybackResumeStore : IResumeStore, IDisposable
{
    public const int MaxEntries = 200;
    public const double MinResumePositionSeconds = 5.0;
    public const double CompletionFractionThreshold = 0.95;
    public const double CompletionRemainingSecondsThreshold = 10.0;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly string _resumeFilePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<string, ResumeRecord>? _cache;

    public JsonPlaybackResumeStore()
        : this(GetDefaultResumePath())
    {
    }

    public JsonPlaybackResumeStore(string resumeFilePath)
    {
        if (string.IsNullOrWhiteSpace(resumeFilePath))
        {
            throw new ArgumentException("Resume file path cannot be null or whitespace.", nameof(resumeFilePath));
        }

        _resumeFilePath = Path.GetFullPath(resumeFilePath);
    }

    public string ResumeFilePath => _resumeFilePath;

    public static string GetDefaultResumePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "AvioX", "resume.json");
    }

    public static bool ShouldPersistPosition(TimeSpan position, TimeSpan duration)
    {
        double posSec = position.TotalSeconds;
        if (double.IsNaN(posSec) || double.IsInfinity(posSec) || posSec < MinResumePositionSeconds)
        {
            return false;
        }

        double durSec = duration.TotalSeconds;
        if (durSec > 0.0)
        {
            if (posSec / durSec >= CompletionFractionThreshold)
            {
                return false;
            }

            if (durSec - posSec <= CompletionRemainingSecondsThreshold)
            {
                return false;
            }
        }

        return true;
    }

    public static string NormalizeKey(string sourceKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceKey);

        string trimmed = sourceKey.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) && !uri.IsFile)
        {
            return uri.AbsoluteUri;
        }

        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return trimmed;
        }
    }

    public async Task<ResumeEntry?> GetAsync(string sourceKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceKey))
        {
            return null;
        }

        string normalizedKey = NormalizeKey(sourceKey);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, ResumeRecord> entries = await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            if (!entries.TryGetValue(normalizedKey, out ResumeRecord? record))
            {
                return null;
            }

            return new ResumeEntry(
                SourceKey: normalizedKey,
                Position: TimeSpan.FromSeconds(Math.Max(0.0, record.PositionSeconds)),
                Duration: TimeSpan.FromSeconds(Math.Max(0.0, record.DurationSeconds)),
                UpdatedAtUtc: record.LastPlayedUtc,
                SubtitleScalePercent: NormalizeSubtitleScale(record.SubtitleScalePercent),
                SubtitlePosition: NormalizeSubtitlePosition(record.SubtitlePosition));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(ResumeEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.SourceKey))
        {
            return;
        }

        string normalizedKey = NormalizeKey(entry.SourceKey);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, ResumeRecord> entries = await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);

            int? normalizedScale = NormalizeSubtitleScale(entry.SubtitleScalePercent);
            int? normalizedPosition = NormalizeSubtitlePosition(entry.SubtitlePosition);
            bool hasSubtitleOverride = normalizedScale.HasValue || normalizedPosition.HasValue;
            bool shouldPersistPosition = ShouldPersistPosition(entry.Position, entry.Duration);

            if (!shouldPersistPosition && !hasSubtitleOverride)
            {
                if (entries.Remove(normalizedKey))
                {
                    await PersistAtomicallyAsync(entries, cancellationToken).ConfigureAwait(false);
                }

                return;
            }

            entries[normalizedKey] = new ResumeRecord(
                PositionSeconds: shouldPersistPosition ? entry.Position.TotalSeconds : 0.0,
                DurationSeconds: Math.Max(0.0, entry.Duration.TotalSeconds),
                LastPlayedUtc: entry.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : entry.UpdatedAtUtc,
                SubtitleScalePercent: normalizedScale,
                SubtitlePosition: normalizedPosition);

            EnforceLruBound(entries);
            await PersistAtomicallyAsync(entries, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(string sourceKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceKey))
        {
            return;
        }

        string normalizedKey = NormalizeKey(sourceKey);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, ResumeRecord> entries = await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            if (entries.Remove(normalizedKey))
            {
                await PersistAtomicallyAsync(entries, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private async Task<Dictionary<string, ResumeRecord>> EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (_cache is not null)
        {
            return _cache;
        }

        Dictionary<string, ResumeRecord> result = new(GetKeyComparer());

        if (File.Exists(_resumeFilePath))
        {
            try
            {
                FileStream stream = new(
                    _resumeFilePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read);
                await using (stream.ConfigureAwait(false))
                {
                    if (stream.Length > 0)
                    {
                        Dictionary<string, ResumeRecord>? parsed =
                            await JsonSerializer.DeserializeAsync<Dictionary<string, ResumeRecord>>(
                                stream,
                                SerializerOptions,
                                cancellationToken).ConfigureAwait(false);

                        if (parsed is not null)
                        {
                            foreach (KeyValuePair<string, ResumeRecord> kvp in parsed)
                            {
                                if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value is not null)
                                {
                                    result[NormalizeKey(kvp.Key)] = kvp.Value;
                                }
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Graceful recovery from missing/corrupted resume.json.
                result.Clear();
            }
        }

        EnforceLruBound(result);
        _cache = result;
        return result;
    }

    private async Task PersistAtomicallyAsync(
        Dictionary<string, ResumeRecord> entries,
        CancellationToken cancellationToken)
    {
        string? directory = Path.GetDirectoryName(_resumeFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = $"{_resumeFilePath}.{Guid.NewGuid():N}.tmp";

        try
        {
            FileStream stream = new(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    entries,
                    SerializerOptions,
                    cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, _resumeFilePath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static void EnforceLruBound(Dictionary<string, ResumeRecord> entries)
    {
        if (entries.Count <= MaxEntries)
        {
            return;
        }

        List<KeyValuePair<string, ResumeRecord>> ordered = [.. entries];
        ordered.Sort(static (a, b) => a.Value.LastPlayedUtc.CompareTo(b.Value.LastPlayedUtc));

        int removeCount = entries.Count - MaxEntries;
        for (int i = 0; i < removeCount; i++)
        {
            entries.Remove(ordered[i].Key);
        }
    }

    private static StringComparer GetKeyComparer()
    {
        return OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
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
            // Best-effort temp cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort temp cleanup.
        }
    }

    private static int? NormalizeSubtitleScale(int? scalePercent)
    {
        return scalePercent.HasValue
            ? Math.Clamp(scalePercent.Value, AppSettings.MinPerVideoSubtitleScalePercent, AppSettings.MaxPerVideoSubtitleScalePercent)
            : null;
    }

    private static int? NormalizeSubtitlePosition(int? position)
    {
        return position.HasValue
            ? Math.Clamp(position.Value, AppSettings.MinSubtitlePosition, AppSettings.MaxSubtitlePosition)
            : null;
    }

    private sealed record ResumeRecord(
        double PositionSeconds,
        double DurationSeconds,
        DateTimeOffset LastPlayedUtc,
        int? SubtitleScalePercent = null,
        int? SubtitlePosition = null);
}
