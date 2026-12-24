using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Controllers;
using AvioX.Core.Models;
using AvioX.Core.Storage;
using AvioX.Media.Mpv;
using AvioX.Media.Mpv.Interop;
using Xunit;

namespace AvioX.Tests;

public sealed class SeekbarThumbnailTests
{
    [Theory]
    [InlineData(120.0, 1.0)]
    [InlineData(599.9, 1.0)]
    [InlineData(600.0, 2.0)]
    [InlineData(1800.0, 2.0)]
    [InlineData(2700.0, 3.0)]
    [InlineData(4800.0, 3.0)]
    [InlineData(5400.0, 5.0)]
    [InlineData(10800.0, 5.0)]
    public void BucketQuantizerSelectsDurationAdaptiveInterval(double durationSeconds, double expectedInterval)
    {
        Assert.Equal(expectedInterval, ThumbnailBucketQuantizer.GetBucketIntervalSeconds(durationSeconds));
    }

    [Fact]
    public void BucketQuantizerClampsNegativeNaNAndOutOfBoundsTimestamps()
    {
        ThumbnailBucket negative = ThumbnailBucketQuantizer.Quantize(-25.0, 300.0);
        Assert.Equal(0, negative.Index);
        Assert.Equal(0.0, negative.Seconds);

        ThumbnailBucket nan = ThumbnailBucketQuantizer.Quantize(double.NaN, 300.0);
        Assert.Equal(0, nan.Index);
        Assert.Equal(0.0, nan.Seconds);

        ThumbnailBucket over = ThumbnailBucketQuantizer.Quantize(999.0, 300.0);
        Assert.Equal(300, over.Index);
        Assert.Equal(300.0, over.Seconds);

        ThumbnailBucket invalidDuration = ThumbnailBucketQuantizer.Quantize(42.0, 0.0);
        Assert.Equal(0, invalidDuration.Index);
        Assert.Equal(0.0, invalidDuration.Seconds);
    }

    [Fact]
    public void BucketQuantizerMapsNearbyTimestampsIntoSameBucket()
    {
        // 30-minute video -> 2s buckets
        ThumbnailBucket a = ThumbnailBucketQuantizer.Quantize(12.1, 1800.0);
        ThumbnailBucket b = ThumbnailBucketQuantizer.Quantize(13.9, 1800.0);
        ThumbnailBucket c = ThumbnailBucketQuantizer.Quantize(14.0, 1800.0);

        Assert.Equal(6, a.Index);
        Assert.Equal(12.0, a.Seconds);
        Assert.Equal(a.Index, b.Index);
        Assert.Equal(7, c.Index);
        Assert.Equal(14.0, c.Seconds);
    }

    [Fact]
    public void BoundedLruCacheEnforcesCapacityEvictionOrderCallbacksAndClear()
    {
        List<(int Key, string Value)> evicted = [];
        BoundedLruCache<int, string> cache = new(capacity: 3, onEvicted: (k, v) => evicted.Add((k, v)));

        cache.Set(1, "A");
        cache.Set(2, "B");
        cache.Set(3, "C");
        Assert.Equal(3, cache.Count);

        // Promote key 1 to MRU; key 2 becomes LRU.
        Assert.True(cache.TryGet(1, out string val1));
        Assert.Equal("A", val1);

        // Adding key 4 should evict key 2.
        cache.Set(4, "D");
        Assert.Equal(3, cache.Count);
        Assert.False(cache.TryGet(2, out _));
        Assert.True(cache.TryGet(1, out _));
        Assert.True(cache.TryGet(3, out _));
        Assert.True(cache.TryGet(4, out _));
        Assert.Single(evicted);
        Assert.Equal((2, "B"), evicted[0]);

        // Overwriting existing key invokes eviction callback with old value.
        cache.Set(3, "C2");
        Assert.Equal(2, evicted.Count);
        Assert.Equal((3, "C"), evicted[1]);

        // Nearest lookup finds closest bucket key.
        Assert.True(cache.TryFindNearest(k => k - 2.2, out int nearestKey, out string nearestVal));
        Assert.Equal(3, nearestKey);
        Assert.Equal("C2", nearestVal);

        // Clear invokes eviction callback for all remaining items.
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.Equal(5, evicted.Count);
    }

    [Fact]
    public void LatestRequestCoalescerDropsStalePendingRequestsAndCancelsOnReset()
    {
        using LatestRequestCoalescer<int> coalescer = new();

        long v1 = coalescer.Enqueue(10);
        long v2 = coalescer.Enqueue(20);
        long v3 = coalescer.Enqueue(30);

        Assert.True(coalescer.IsStale(coalescer.CurrentEpoch, v1));
        Assert.True(coalescer.IsStale(coalescer.CurrentEpoch, v2));
        Assert.False(coalescer.IsStale(coalescer.CurrentEpoch, v3));

        Assert.True(coalescer.TryTakeLatest(out int latest, out long epoch, out long takenVersion));
        Assert.Equal(30, latest);
        Assert.Equal(v3, takenVersion);
        Assert.False(coalescer.IsStale(epoch, takenVersion));

        // Queue is now empty.
        Assert.False(coalescer.TryTakeLatest(out _, out _, out _));

        // Enqueuing a newer request marks the in-flight request stale.
        long v4 = coalescer.Enqueue(40);
        Assert.True(coalescer.IsStale(epoch, takenVersion));
        Assert.False(coalescer.IsStale(epoch, v4));

        // Reset bumps epoch, clears pending request, and invalidates previous epoch.
        long nextEpoch = coalescer.Reset();
        Assert.Equal(epoch + 1, nextEpoch);
        Assert.True(coalescer.IsStale(epoch, v4));
        Assert.False(coalescer.TryTakeLatest(out _, out _, out _));
    }

    [Theory]
    [InlineData(1920, 1080, 192, 108)]   // 16:9
    [InlineData(3840, 2160, 192, 108)]   // 4K 16:9
    [InlineData(1080, 1920, 82, 144)]    // Portrait 9:16
    [InlineData(2560, 1080, 192, 82)]    // Ultrawide 21:9
    [InlineData(1440, 1080, 144, 108)]   // 4:3
    [InlineData(1080, 1080, 108, 108)]   // Square 1:1
    [InlineData(0, 0, 192, 108)]         // Invalid fallback
    [InlineData(-100, 1080, 192, 108)]   // Negative fallback
    public void ThumbnailLayoutCalculatorComputesBoundedAspectDimensions(
        int sourceWidth,
        int sourceHeight,
        int expectedWidth,
        int expectedHeight)
    {
        ThumbnailDisplaySize size = ThumbnailLayoutCalculator.CalculateDisplaySize(sourceWidth, sourceHeight);
        Assert.Equal(expectedWidth, size.Width);
        Assert.Equal(expectedHeight, size.Height);
    }

    [Fact]
    public void ThumbnailLayoutCalculatorAppliesContainerRotation()
    {
        Assert.Equal((1080, 1920), ThumbnailLayoutCalculator.ApplyRotation(1920, 1080, 90));
        Assert.Equal((1080, 1920), ThumbnailLayoutCalculator.ApplyRotation(1920, 1080, 270));
        Assert.Equal((1080, 1920), ThumbnailLayoutCalculator.ApplyRotation(1920, 1080, -90));
        Assert.Equal((1920, 1080), ThumbnailLayoutCalculator.ApplyRotation(1920, 1080, 180));
        Assert.Equal((1920, 1080), ThumbnailLayoutCalculator.ApplyRotation(1920, 1080, 0));
    }

    [Fact]
    public void ThumbnailLayoutCalculatorClampsPopupLeftInsideViewport()
    {
        // Left edge clamp
        Assert.Equal(8.0, ThumbnailLayoutCalculator.CalculatePopupLeft(anchorX: 15.0, popupWidth: 200.0, viewportWidth: 1280.0, edgeMargin: 8.0));

        // Center un-clamped
        Assert.Equal(540.0, ThumbnailLayoutCalculator.CalculatePopupLeft(anchorX: 640.0, popupWidth: 200.0, viewportWidth: 1280.0, edgeMargin: 8.0));

        // Right edge clamp (1280 - 200 - 8 = 1072)
        Assert.Equal(1072.0, ThumbnailLayoutCalculator.CalculatePopupLeft(anchorX: 1270.0, popupWidth: 200.0, viewportWidth: 1280.0, edgeMargin: 8.0));

        // Narrow viewport fallback
        Assert.Equal(8.0, ThumbnailLayoutCalculator.CalculatePopupLeft(anchorX: 50.0, popupWidth: 200.0, viewportWidth: 180.0, edgeMargin: 8.0));
    }

    [Fact]
    public void MpvThumbnailOptionsAndSwRenderParamConstantsMatchLibMpvSpec()
    {
        IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildThumbnailOptions();

        Assert.Equal("libmpv", options["vo"]);
        Assert.Equal("no", options["hwdec"]);
        Assert.Equal("no", options["aid"]);
        Assert.Equal("no", options["sid"]);
        Assert.Equal("auto", options["vid"]);
        Assert.Equal("yes", options["pause"]);
        Assert.Equal("yes", options["keep-open"]);
        Assert.Equal("no", options["hr-seek"]);
        Assert.Equal("no", options["cache"]);
        Assert.Equal("no", options["osc"]);
        Assert.Equal("0", options["osd-level"]);

        Assert.Equal("sw", LibMpvNative.SwApiType);
        Assert.Equal(17, (int)MpvRenderParamType.SwSize);
        Assert.Equal(18, (int)MpvRenderParamType.SwFormat);
        Assert.Equal(19, (int)MpvRenderParamType.SwStride);
        Assert.Equal(20, (int)MpvRenderParamType.SwPointer);
    }

    [Fact]
    public async Task SeekbarThumbnailPreviewSettingDefaultsTrueAndPersistsRoundTrip()
    {
        Assert.True(AppSettings.Default.SeekbarThumbnailPreview);

        string tempDir = Path.Combine(Path.GetTempPath(), "AvioX.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            using JsonSettingsStore store = new(settingsPath);
            Assert.True(store.Current.SeekbarThumbnailPreview);

            await store.SaveAsync(store.Current with { SeekbarThumbnailPreview = false }, TestContext.Current.CancellationToken);

            using JsonSettingsStore reloaded = new(settingsPath);
            await reloaded.LoadAsync(TestContext.Current.CancellationToken);
            Assert.False(reloaded.Current.SeekbarThumbnailPreview);

            using SettingsViewModel vm = new(reloaded);
            Assert.False(vm.SeekbarThumbnailPreview);

            vm.SeekbarThumbnailPreview = true;
            await vm.SaveCurrentAsync(TestContext.Current.CancellationToken);

            using JsonSettingsStore reloadedAgain = new(settingsPath);
            await reloadedAgain.LoadAsync(TestContext.Current.CancellationToken);
            Assert.True(reloadedAgain.Current.SeekbarThumbnailPreview);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
