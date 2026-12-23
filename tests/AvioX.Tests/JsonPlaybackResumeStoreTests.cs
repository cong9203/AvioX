using AvioX.Core.Models;
using AvioX.Core.Storage;
using Xunit;

namespace AvioX.Tests;

public sealed class JsonPlaybackResumeStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _resumePath;

    public JsonPlaybackResumeStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AvioX_ResumeTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _resumePath = Path.Combine(_tempDir, "resume.json");
    }

    [Fact]
    public async Task SaveAndGetRoundTripsNormalizedPath()
    {
        using JsonPlaybackResumeStore store = new(_resumePath);
        string path = Path.Combine(_tempDir, "movie.mkv");

        await store.SaveAsync(new ResumeEntry(
            SourceKey: path,
            Position: TimeSpan.FromSeconds(120),
            Duration: TimeSpan.FromSeconds(3600),
            UpdatedAtUtc: DateTimeOffset.UtcNow), TestContext.Current.CancellationToken);

        using JsonPlaybackResumeStore reloaded = new(_resumePath);
        ResumeEntry? loaded = await reloaded.GetAsync(path.ToUpperInvariant(), TestContext.Current.CancellationToken);

        Assert.NotNull(loaded);
        Assert.Equal(120, loaded.Position.TotalSeconds, precision: 2);
        Assert.Equal(3600, loaded.Duration.TotalSeconds, precision: 2);
    }

    [Fact]
    public async Task SaveClearsEntryBelowFiveSecondsOrAboveNinetyFivePercent()
    {
        using JsonPlaybackResumeStore store = new(_resumePath);
        string path = Path.Combine(_tempDir, "episode.mkv");
        CancellationToken ct = TestContext.Current.CancellationToken;

        // First save valid position
        await store.SaveAsync(new ResumeEntry(path, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(1000), DateTimeOffset.UtcNow), ct);
        Assert.NotNull(await store.GetAsync(path, ct));

        // Save < 5s -> removes entry
        await store.SaveAsync(new ResumeEntry(path, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1000), DateTimeOffset.UtcNow), ct);
        Assert.Null(await store.GetAsync(path, ct));

        // Save valid again, then save >= 95% -> removes entry
        await store.SaveAsync(new ResumeEntry(path, TimeSpan.FromSeconds(500), TimeSpan.FromSeconds(1000), DateTimeOffset.UtcNow), ct);
        Assert.NotNull(await store.GetAsync(path, ct));

        await store.SaveAsync(new ResumeEntry(path, TimeSpan.FromSeconds(960), TimeSpan.FromSeconds(1000), DateTimeOffset.UtcNow), ct);
        Assert.Null(await store.GetAsync(path, ct));
    }

    [Fact]
    public async Task SaveEnforcesMaxTwoHundredEntriesLruEviction()
    {
        using JsonPlaybackResumeStore store = new(_resumePath);
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset baseTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        for (int i = 0; i < 205; i++)
        {
            string key = Path.Combine(_tempDir, $"video_{i}.mkv");
            await store.SaveAsync(
                new ResumeEntry(key, TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(1000), baseTime.AddMinutes(i)),
                ct);
        }

        // Oldest 5 (0..4) evicted; newest (5..204) retained
        Assert.Null(await store.GetAsync(Path.Combine(_tempDir, "video_0.mkv"), ct));
        Assert.Null(await store.GetAsync(Path.Combine(_tempDir, "video_4.mkv"), ct));
        Assert.NotNull(await store.GetAsync(Path.Combine(_tempDir, "video_5.mkv"), ct));
        Assert.NotNull(await store.GetAsync(Path.Combine(_tempDir, "video_204.mkv"), ct));
    }

    [Fact]
    public async Task GetRecoversGracefullyFromCorruptedJson()
    {
        await File.WriteAllTextAsync(_resumePath, "{ corrupted json !!!", TestContext.Current.CancellationToken);

        using JsonPlaybackResumeStore store = new(_resumePath);
        ResumeEntry? loaded = await store.GetAsync(Path.Combine(_tempDir, "any.mkv"), TestContext.Current.CancellationToken);

        Assert.Null(loaded);
    }

    [Fact]
    public async Task SaveAndGetRoundTripsPerVideoSubtitleOverridesAndPreservesAcrossShortOrCompletedPositions()
    {
        using JsonPlaybackResumeStore store = new(_resumePath);
        string path = Path.Combine(_tempDir, "anime.mkv");
        CancellationToken ct = TestContext.Current.CancellationToken;

        // Save position + per-video subtitle scale & vertical position
        await store.SaveAsync(new ResumeEntry(
            SourceKey: path,
            Position: TimeSpan.FromSeconds(240),
            Duration: TimeSpan.FromSeconds(1400),
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            SubtitleScalePercent: 130,
            SubtitlePosition: 88), ct);

        using JsonPlaybackResumeStore reloaded = new(_resumePath);
        ResumeEntry? loaded = await reloaded.GetAsync(path, ct);
        Assert.NotNull(loaded);
        Assert.Equal(240, loaded.Position.TotalSeconds, precision: 2);
        Assert.Equal(130, loaded.SubtitleScalePercent);
        Assert.Equal(88, loaded.SubtitlePosition);
        Assert.True(loaded.HasSubtitleOverride);

        // Saving completed position (>= 95%) resets stored position to 0 but preserves subtitle overrides
        await reloaded.SaveAsync(new ResumeEntry(
            SourceKey: path,
            Position: TimeSpan.FromSeconds(1390),
            Duration: TimeSpan.FromSeconds(1400),
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            SubtitleScalePercent: 130,
            SubtitlePosition: 88), ct);

        ResumeEntry? afterCompletion = await reloaded.GetAsync(path, ct);
        Assert.NotNull(afterCompletion);
        Assert.Equal(0.0, afterCompletion.Position.TotalSeconds, precision: 2);
        Assert.Equal(130, afterCompletion.SubtitleScalePercent);
        Assert.Equal(88, afterCompletion.SubtitlePosition);

        // Clearing overrides when position is < 5s removes the entry cleanly
        await reloaded.SaveAsync(new ResumeEntry(
            SourceKey: path,
            Position: TimeSpan.FromSeconds(2),
            Duration: TimeSpan.FromSeconds(1400),
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            SubtitleScalePercent: null,
            SubtitlePosition: null), ct);

        Assert.Null(await reloaded.GetAsync(path, ct));
    }

    [Fact]
    public async Task LoadIsBackwardCompatibleWithLegacyResumeJsonAndClampsOutOfRangeSubtitleOverrides()
    {
        string legacyKey = Path.Combine(_tempDir, "legacy.mkv");
        string clampedKey = Path.Combine(_tempDir, "clamped.mkv");
        CancellationToken ct = TestContext.Current.CancellationToken;

        string json = $$"""
            {
              {{System.Text.Json.JsonSerializer.Serialize(legacyKey)}}: {
                "PositionSeconds": 95.5,
                "DurationSeconds": 1800.0,
                "LastPlayedUtc": "2026-12-20T12:00:00+00:00"
              },
              {{System.Text.Json.JsonSerializer.Serialize(clampedKey)}}: {
                "PositionSeconds": 100.0,
                "DurationSeconds": 1800.0,
                "LastPlayedUtc": "2026-12-20T12:00:00+00:00",
                "SubtitleScalePercent": 999,
                "SubtitlePosition": -50
              }
            }
            """;
        await File.WriteAllTextAsync(_resumePath, json, ct);

        using JsonPlaybackResumeStore store = new(_resumePath);
        ResumeEntry? legacy = await store.GetAsync(legacyKey, ct);
        Assert.NotNull(legacy);
        Assert.Equal(95.5, legacy.Position.TotalSeconds, precision: 2);
        Assert.Null(legacy.SubtitleScalePercent);
        Assert.Null(legacy.SubtitlePosition);

        ResumeEntry? clamped = await store.GetAsync(clampedKey, ct);
        Assert.NotNull(clamped);
        Assert.Equal(AppSettings.MaxPerVideoSubtitleScalePercent, clamped.SubtitleScalePercent);
        Assert.Equal(AppSettings.MinSubtitlePosition, clamped.SubtitlePosition);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Ignore cleanup failure in temp dir.
        }
    }
}
