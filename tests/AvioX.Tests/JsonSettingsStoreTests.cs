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
    public async Task SaveAndLoadRoundTripsAllTwentyProperties()
    {
        string path = Path.Combine(_tempDir, "settings.json");
        JsonSettingsStore store = new(path);

        AppSettings custom = new()
        {
            AutoResumeEnabled = false,
            AutoLoadFolderToPlaylist = false,
            SeekStepSeconds = 15,
            EndOfPlaybackAction = EndOfPlaybackAction.Repeat,
            PauseOnMinimize = false,
            RenderingBackend = RenderingBackend.Angle,
            HardwareDecodingMode = HardwareDecodingMode.Software,
            HdrToneMapping = HdrToneMapping.Spline,
            PreferredAudioLanguages = "jpn,eng",
            MaxVolumePercent = 150,
            PreferredSubtitleLanguages = "eng,vie",
            ExternalSubtitleAutoLoad = ExternalSubtitleAutoLoad.Exact,
            SubtitleFontFamily = "JetBrains Mono",
            SubtitleFontScalePercent = 125,
            SubtitleVerticalMarginPercent = 12,
            AppTheme = AppTheme.Light,
            EnableLiveBlur = false,
            ControlsAutoHideSeconds = 4.0,
            ShowChapterMarkers = false,
            WindowResizeBehavior = WindowResizeBehavior.FitVideoAspectRatio
        };

        AppSettings? changedEventPayload = null;
        store.SettingsChanged += (_, updated) => changedEventPayload = updated;

        await store.SaveAsync(custom, TestContext.Current.CancellationToken);

        Assert.Equal(custom, changedEventPayload);
        Assert.Equal(custom, store.Current);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        string rawJson = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        Assert.Contains("\"RenderingBackend\": \"Angle\"", rawJson, StringComparison.Ordinal);
        Assert.Contains("\"HdrToneMapping\": \"Spline\"", rawJson, StringComparison.Ordinal);

        JsonSettingsStore reloadedStore = new(path);
        AppSettings reloaded = await reloadedStore.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(custom, reloaded);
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

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
