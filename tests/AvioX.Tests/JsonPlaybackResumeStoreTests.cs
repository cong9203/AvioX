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
