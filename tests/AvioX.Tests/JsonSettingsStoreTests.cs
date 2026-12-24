using AvioX.Core.Models;
using AvioX.Core.Storage;
using Xunit;

namespace AvioX.Tests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _tempDir;

    public JsonSettingsStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AvioX.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task LoadAsyncReturnsDefaultsWhenFileDoesNotExist()
    {
        string path = Path.Combine(_tempDir, "missing", "settings.json");
        JsonSettingsStore store = new(path);

        AppSettings loaded = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(AppSettings.Default, loaded);
        Assert.Equal(AppSettings.Default, store.Current);
    }

    [Fact]
    public async Task SaveAndLoadRoundTripsAllTwentyThreeProperties()
    {
        string path = Path.Combine(_tempDir, "settings.json");
        JsonSettingsStore store = new(path);

        AppSettings custom = new()
        {
            ResumePlayback = ResumePlaybackMode.Off,
            AutoLoadFolderToPlaylist = false,
            SeekStepSeconds = 15,
            EndOfPlaybackAction = EndOfPlaybackAction.Repeat,
            PauseOnMinimize = false,
            SmartAutoPause = false,
            RenderingBackend = RenderingBackend.D3D11,
            HardwareDecodingMode = HardwareDecodingMode.Software,
            HdrToneMapping = HdrToneMapping.Spline,
            HdrComputePeak = false,
            PreferredAudioLanguages = "jpn,eng",
            VolumeBoostEnabled = true,
            EnableStableVolume = true,
            Volume = 135,
            IsMuted = true,
            PreferredSubtitleLanguages = "eng,vie",
            ExternalSubtitleAutoLoad = ExternalSubtitleAutoLoad.Exact,
            SubtitleFontFamily = "JetBrains Mono",
            SubtitleFontScalePercent = 125,
            SubtitleVerticalMarginPercent = 12,
            AppTheme = AppTheme.Light,
            GlassTransparency = GlassTransparencyMode.Frosted,
            ControlsAutoHideSeconds = 4.0,
            ShowChapterMarkers = false,
            WindowResizeBehavior = WindowResizeBehavior.FitVideoAspectRatio,
            ShowSpeedBadge = false,
            ShowResolutionBadge = false,
            ShowHdrBadge = false,
            AutoCheckForUpdates = false
        };

        AppSettings? changedEventPayload = null;
        store.SettingsChanged += (_, updated) => changedEventPayload = updated;

        await store.SaveAsync(custom, TestContext.Current.CancellationToken);

        Assert.Equal(custom, changedEventPayload);
        Assert.Equal(custom, store.Current);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        string rawJson = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        Assert.Contains("\"RenderingBackend\": \"D3D11\"", rawJson, StringComparison.Ordinal);
        Assert.Contains("\"HdrToneMapping\": \"Spline\"", rawJson, StringComparison.Ordinal);
        Assert.Contains("\"HdrComputePeak\": false", rawJson, StringComparison.Ordinal);
        Assert.Contains("\"GlassTransparency\": \"Frosted\"", rawJson, StringComparison.Ordinal);
        Assert.Contains("\"AutoCheckForUpdates\": false", rawJson, StringComparison.Ordinal);

        JsonSettingsStore reloadedStore = new(path);
        AppSettings reloaded = await reloadedStore.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(custom, reloaded);
    }

    [Fact]
    public async Task LoadAsyncIsBackwardCompatibleWithLegacyTwentyPropertyJson()
    {
        string path = Path.Combine(_tempDir, "legacy-settings.json");
        const string legacyJson = """
            {
              "AutoResumeEnabled": false,
              "AutoLoadFolderToPlaylist": true,
              "SeekStepSeconds": 10,
              "EndOfPlaybackAction": "Pause",
              "PauseOnMinimize": false,
              "RenderingBackend": "Angle",
              "HardwareDecodingMode": "Software",
              "HdrToneMapping": "Spline",
              "PreferredAudioLanguages": "jpn",
              "MaxVolumePercent": 150,
              "PreferredSubtitleLanguages": "eng",
              "ExternalSubtitleAutoLoad": "Exact",
              "SubtitleFontFamily": "Inter",
              "SubtitleFontScalePercent": 110,
              "SubtitleVerticalMarginPercent": 8,
              "AppTheme": "Light",
              "EnableLiveBlur": false,
              "ControlsAutoHideSeconds": 4.0,
              "ShowChapterMarkers": false,
              "WindowResizeBehavior": "FitVideoAspectRatio"
            }
            """;
        await File.WriteAllTextAsync(path, legacyJson, TestContext.Current.CancellationToken);

        JsonSettingsStore store = new(path);
        AppSettings loaded = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(RenderingBackend.D3D11, loaded.RenderingBackend);
        Assert.Equal(ResumePlaybackMode.Off, loaded.ResumePlayback);
        Assert.True(loaded.SmartAutoPause);
        Assert.Equal(100, loaded.Volume);
        Assert.False(loaded.IsMuted);
        Assert.Equal(AppTheme.Light, loaded.AppTheme);
        Assert.Equal(GlassTransparencyMode.Off, loaded.GlassTransparency);
        Assert.True(loaded.VolumeBoostEnabled);
        Assert.Equal(150, loaded.EffectiveMaxVolumePercent);
        Assert.False(loaded.EnableStableVolume);
        Assert.True(loaded.ShowSpeedBadge);
        Assert.True(loaded.ShowResolutionBadge);
        Assert.True(loaded.ShowHdrBadge);
        Assert.True(loaded.AutoCheckForUpdates);
    }

    [Fact]
    public async Task LoadAsyncIsBackwardCompatibleWithV010TwentyThreePropertyJson()
    {
        string path = Path.Combine(_tempDir, "v010-settings.json");
        const string v010Json = """
            {
              "AutoResumeEnabled": true,
              "AutoLoadFolderToPlaylist": true,
              "SeekStepSeconds": 5,
              "EndOfPlaybackAction": "PlayNext",
              "PauseOnMinimize": true,
              "RenderingBackend": "Wgl",
              "HardwareDecodingMode": "AutoSafe",
              "HdrToneMapping": "Bt2390",
              "PreferredAudioLanguages": "eng",
              "MaxVolumePercent": 100,
              "PreferredSubtitleLanguages": "vie",
              "ExternalSubtitleAutoLoad": "Fuzzy",
              "SubtitleFontFamily": "Inter",
              "SubtitleFontScalePercent": 100,
              "SubtitleVerticalMarginPercent": 5,
              "AppTheme": "Dark",
              "GlassStyle": "Liquid",
              "EnableLiveBlur": true,
              "ControlsAutoHideSeconds": 2.5,
              "ShowChapterMarkers": true,
              "WindowResizeBehavior": "KeepCurrentSize",
              "ShowSpeedBadge": false,
              "ShowResolutionBadge": true,
              "ShowHdrBadge": false
            }
            """;
        await File.WriteAllTextAsync(path, v010Json, TestContext.Current.CancellationToken);

        JsonSettingsStore store = new(path);
        AppSettings loaded = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.False(loaded.VolumeBoostEnabled);
        Assert.Equal(100, loaded.EffectiveMaxVolumePercent);
        Assert.Equal(100, loaded.Volume);
        Assert.False(loaded.IsMuted);
        Assert.Equal(ResumePlaybackMode.Ask, loaded.ResumePlayback);
        Assert.True(loaded.SmartAutoPause);
        Assert.False(loaded.EnableStableVolume);
        Assert.Equal(RenderingBackend.D3D11, loaded.RenderingBackend);
        Assert.True(loaded.HdrComputePeak);
        Assert.Equal(AppTheme.Dark, loaded.AppTheme);
        Assert.Equal(GlassTransparencyMode.Default, loaded.GlassTransparency);
        Assert.False(loaded.ShowSpeedBadge);
        Assert.True(loaded.ShowResolutionBadge);
        Assert.False(loaded.ShowHdrBadge);
        Assert.Equal("eng", loaded.PreferredAudioLanguages);
        Assert.Equal("vie", loaded.PreferredSubtitleLanguages);
    }

    [Fact]
    public async Task LoadAsyncRecoversCleanlyFromCorruptedJson()
    {
        string path = Path.Combine(_tempDir, "corrupt.json");
        await File.WriteAllTextAsync(path, "{ \"RenderingBackend\": \"Wgl\", truncated...", TestContext.Current.CancellationToken);

        JsonSettingsStore store = new(path);
        AppSettings loaded = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(AppSettings.Default, loaded);
        Assert.Equal(AppSettings.Default, store.Current);
    }

    [Fact]
    public void LoadSyncRecoversCleanlyFromEmptyFile()
    {
        string path = Path.Combine(_tempDir, "empty.json");
        File.WriteAllText(path, string.Empty);

        JsonSettingsStore store = new(path);
        AppSettings loaded = store.LoadSync();

        Assert.Equal(AppSettings.Default, loaded);
    }

    [Theory]
    [InlineData(GlassTransparencyMode.Off)]
    [InlineData(GlassTransparencyMode.Clear)]
    [InlineData(GlassTransparencyMode.Default)]
    [InlineData(GlassTransparencyMode.Frosted)]
    public async Task SaveAndLoadRoundTripsAllGlassTransparencyModesAsStrings(GlassTransparencyMode mode)
    {
        string path = Path.Combine(_tempDir, $"transparency-{mode}.json");
        using JsonSettingsStore store = new(path);

        AppSettings expected = AppSettings.Default with { GlassTransparency = mode };
        await store.SaveAsync(expected, TestContext.Current.CancellationToken);

        string rawJson = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        Assert.Contains($"\"GlassTransparency\": \"{mode}\"", rawJson, StringComparison.Ordinal);

        using JsonSettingsStore asyncReloadStore = new(path);
        AppSettings asyncLoaded = await asyncReloadStore.LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(mode, asyncLoaded.GlassTransparency);

        using JsonSettingsStore syncReloadStore = new(path);
        AppSettings syncLoaded = syncReloadStore.LoadSync();
        Assert.Equal(mode, syncLoaded.GlassTransparency);
    }

    [Theory]
    [InlineData("{ \"AppTheme\": \"Light\" }")]
    [InlineData("{ \"AppTheme\": \"Light\", \"GlassTransparency\": \"UnknownFutureMode\" }")]
    [InlineData("{ \"AppTheme\": \"Light\", \"GlassTransparency\": 999 }")]
    public async Task LoadFallsBackToDefaultGlassTransparencyWhenMissingOrUnknown(string json)
    {
        string path = Path.Combine(_tempDir, $"fallback-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, json, TestContext.Current.CancellationToken);

        using JsonSettingsStore store = new(path);
        AppSettings asyncLoaded = await store.LoadAsync(TestContext.Current.CancellationToken);
        AppSettings syncLoaded = store.LoadSync();

        Assert.Equal(GlassTransparencyMode.Default, asyncLoaded.GlassTransparency);
        Assert.Equal(AppTheme.Light, asyncLoaded.AppTheme);
        Assert.Equal(GlassTransparencyMode.Default, syncLoaded.GlassTransparency);
        Assert.Equal(AppTheme.Light, syncLoaded.AppTheme);
    }

    [Fact]
    public async Task ExplicitGlassTransparencyTakesPrecedenceOverLegacyEnableLiveBlurFalse()
    {
        string path = Path.Combine(_tempDir, "precedence.json");
        const string json = """
            {
              "EnableLiveBlur": false,
              "GlassTransparency": "Transparent"
            }
            """;
        await File.WriteAllTextAsync(path, json, TestContext.Current.CancellationToken);

        using JsonSettingsStore store = new(path);
        AppSettings asyncLoaded = await store.LoadAsync(TestContext.Current.CancellationToken);
        AppSettings syncLoaded = store.LoadSync();

        Assert.Equal(GlassTransparencyMode.Clear, asyncLoaded.GlassTransparency);
        Assert.Equal(GlassTransparencyMode.Clear, syncLoaded.GlassTransparency);
    }

    [Theory]
    [InlineData("{ \"GlassTransparency\": \"Transparent\" }")]
    [InlineData("{ \"GlassTransparency\": \"transparent\" }")]
    [InlineData("{ \"GlassTransparency\": \"Clear\" }")]
    [InlineData("{ \"GlassTransparency\": 1 }")]
    public async Task LoadMapsLegacyTransparentAndClearToGlassTransparencyClear(string json)
    {
        string path = Path.Combine(_tempDir, $"legacy-clear-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, json, TestContext.Current.CancellationToken);

        using JsonSettingsStore store = new(path);
        AppSettings asyncLoaded = await store.LoadAsync(TestContext.Current.CancellationToken);
        AppSettings syncLoaded = store.LoadSync();

        Assert.Equal(GlassTransparencyMode.Clear, asyncLoaded.GlassTransparency);
        Assert.Equal(GlassTransparencyMode.Clear, syncLoaded.GlassTransparency);
    }

    [Fact]
    public async Task ExplicitVolumeBoostFalseTakesPrecedenceOverLegacyMaxVolume150()
    {
        string path = Path.Combine(_tempDir, "volume-boost-precedence.json");
        const string json = """
            {
              "MaxVolumePercent": 150,
              "VolumeBoostEnabled": false
            }
            """;
        await File.WriteAllTextAsync(path, json, TestContext.Current.CancellationToken);

        using JsonSettingsStore store = new(path);
        AppSettings asyncLoaded = await store.LoadAsync(TestContext.Current.CancellationToken);
        AppSettings syncLoaded = store.LoadSync();

        Assert.False(asyncLoaded.VolumeBoostEnabled);
        Assert.Equal(100, asyncLoaded.EffectiveMaxVolumePercent);
        Assert.False(syncLoaded.VolumeBoostEnabled);
        Assert.Equal(100, syncLoaded.EffectiveMaxVolumePercent);
    }

    [Theory]
    [InlineData("{ \"RenderingBackend\": \"Wgl\" }")]
    [InlineData("{ \"RenderingBackend\": \"wgl\" }")]
    [InlineData("{ \"RenderingBackend\": 0 }")]
    [InlineData("{ \"RenderingBackend\": \"Angle\" }")]
    [InlineData("{ \"RenderingBackend\": \"angle\" }")]
    [InlineData("{ \"RenderingBackend\": 1 }")]
    public async Task LoadMigratesLegacyWglAndAngleRenderingBackendsToD3D11(string json)
    {
        string path = Path.Combine(_tempDir, $"migrate-backend-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, json, TestContext.Current.CancellationToken);

        using JsonSettingsStore store = new(path);
        AppSettings asyncLoaded = await store.LoadAsync(TestContext.Current.CancellationToken);
        AppSettings syncLoaded = store.LoadSync();

        Assert.Equal(RenderingBackend.D3D11, asyncLoaded.RenderingBackend);
        Assert.Equal(RenderingBackend.D3D11, syncLoaded.RenderingBackend);
    }

    [Fact]
    public async Task SaveAndLoadRoundTripsD3D11RenderingBackend()
    {
        string path = Path.Combine(_tempDir, "backend-d3d11.json");
        using JsonSettingsStore store = new(path);

        AppSettings expected = AppSettings.Default with { RenderingBackend = RenderingBackend.D3D11 };
        await store.SaveAsync(expected, TestContext.Current.CancellationToken);

        string rawJson = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        Assert.Contains("\"RenderingBackend\": \"D3D11\"", rawJson, StringComparison.Ordinal);

        using JsonSettingsStore reloadStore = new(path);
        AppSettings asyncLoaded = await reloadStore.LoadAsync(TestContext.Current.CancellationToken);
        AppSettings syncLoaded = reloadStore.LoadSync();

        Assert.Equal(RenderingBackend.D3D11, asyncLoaded.RenderingBackend);
        Assert.Equal(RenderingBackend.D3D11, syncLoaded.RenderingBackend);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
