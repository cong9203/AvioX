using System.Xml.Linq;
using AvioX.App.Controls;
using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Media.Mpv;
using Xunit;

namespace AvioX.Tests;

public sealed class PlaybackPerformanceInvariantsTests
{
    [Fact]
    public void D3D11SharedSurfacePoolUsesTripleBuffering()
    {
        Assert.Equal(3, D3D11SharedSurfacePool.DefaultRingSlotCount);
    }

    [Theory]
    [InlineData(true, "auto")]
    [InlineData(false, "no")]
    public void MpvOptionBuilderConfiguresDelayedPeakDetectAndPreservesBt2390AndD3D11Hwdec(
        bool hdrComputePeak,
        string expectedPeakOption)
    {
        AppSettings settings = AppSettings.Default with
        {
            RenderingBackend = RenderingBackend.D3D11,
            HardwareDecodingMode = HardwareDecodingMode.AutoSafe,
            HdrToneMapping = HdrToneMapping.Bt2390,
            HdrComputePeak = hdrComputePeak
        };

        IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildInitialOptions(
            settings,
            RenderingBackend.D3D11);

        Assert.Equal("auto-safe", options["hwdec"]);
        Assert.Equal("bt.2390", options["tone-mapping"]);
        Assert.Equal(expectedPeakOption, options["hdr-compute-peak"]);
        Assert.Equal("yes", options["allow-delayed-peak-detect"]);
    }

    [Fact]
    public void MainWindowXamlHidesIdleOverlayCanvasesAndPillsByDefault()
    {
        string repoRoot = LocateRepositoryRoot();
        string mainWindowXamlPath = Path.Combine(repoRoot, "src", "AvioX.App", "Views", "MainWindow.axaml");
        XDocument doc = XDocument.Load(mainWindowXamlPath);

        string[] hiddenByDefaultNames =
        [
            "SeekPreviewOverlayCanvas",
            "TooltipOverlayCanvas",
            "HoldSpeedPill",
            "ResumePromptPill"
        ];

        foreach (string elementName in hiddenByDefaultNames)
        {
            XElement? element = doc.Descendants()
                .FirstOrDefault(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == elementName));

            Assert.NotNull(element);
            string? isVisibleAttr = element!.Attribute("IsVisible")?.Value;
            Assert.Equal("False", isVisibleAttr);
        }
    }

    [Fact]
    public async Task VolumeOnlySettingsChangeDoesNotTriggerApplySettingsAsync()
    {
        FakeSettingsStore settingsStore = new();
        RecordingMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);

        await settingsStore.SaveAsync(
            settingsStore.Current with
            {
                Volume = 62,
                IsMuted = true
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, engine.ApplySettingsCallCount);

        await settingsStore.SaveAsync(
            settingsStore.Current with
            {
                HdrComputePeak = !settingsStore.Current.HdrComputePeak
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(1, engine.ApplySettingsCallCount);
    }

    [Fact]
    public void HiddenHudPositionTicksDoNotChurnTransportStateOrSubtitleMargin()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));
        FakeSettingsStore settingsStore = new();
        RecordingMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore, timeProvider: clock);
        vm.PlaybackState = PlaybackState.Playing;
        vm.DurationSeconds = 600.0;
        vm.AreControlsVisible = false;

        int transportNotifications = 0;
        vm.TransportStateChanged += (_, _) => transportNotifications++;
        int baselineMarginCalls = engine.SetSubtitleMarginYCallCount;

        for (int i = 1; i <= 120; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(50));
            engine.EmitPosition(TimeSpan.FromMilliseconds(i * 50));
        }

        Assert.Equal(0, transportNotifications);
        Assert.Equal(baselineMarginCalls, engine.SetSubtitleMarginYCallCount);
    }

    [Fact]
    public void RefreshPlaybackStatsHandlesDisposedEngineGracefully()
    {
        FakeSettingsStore settingsStore = new();
        RecordingMediaEngine engine = new()
        {
            ThrowObjectDisposedOnStats = true
        };
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);
        vm.PlaybackState = PlaybackState.Playing;

        vm.ToggleStatsOverlay();

        Assert.Equal("—", vm.StatsCodecResolution);
        Assert.Equal("—", vm.StatsHwdec);
        Assert.Equal("—", vm.StatsHdrToneMapping);
        Assert.Equal("—", vm.StatsFps);
        Assert.Equal("0", vm.StatsDroppedFrames);
    }

    private static string LocateRepositoryRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "AvioX.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate AvioX.sln from test base directory.");
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow += delta;
    }

    private sealed class FakeSettingsStore : ISettingsStore
    {
        public AppSettings Current { get; private set; } = AppSettings.Default;
        public event EventHandler<AppSettings>? SettingsChanged;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings.Normalize();
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }

        public async Task<AppSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            await SaveAsync(AppSettings.Default, cancellationToken);
            return Current;
        }
    }

    private sealed class EmptyDirectoryScanner : IMediaDirectoryScanner
    {
        public IReadOnlyList<string> GetSiblingVideoFiles(string referenceFilePath) => Array.Empty<string>();
    }

    private sealed class NoOpResumeStore : IResumeStore
    {
        public Task<ResumeEntry?> GetAsync(string mediaKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<ResumeEntry?>(null);

        public Task SaveAsync(ResumeEntry entry, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RemoveAsync(string mediaKey, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingMediaEngine : IMediaEngine
    {
        public PlaybackState State => PlaybackState.Playing;
        public IMediaSource? CurrentSource => null;
        public TimeSpan Position { get; private set; }
        public TimeSpan Duration => TimeSpan.FromSeconds(600.0);
        public double Volume => 100.0;
        public bool IsMuted => false;
        public double Speed => 1.0;
        public (int Width, int Height) VideoSize => (1920, 1080);
        public int VideoWidth => 1920;
        public int VideoHeight => 1080;
        public bool IsHdrContent => true;
        public string? MediaTitle => "Sample";
        public bool IsHardwareDecodingActive => true;
        public string? EngineVersion => "0.42.0";
        public bool IsSubtitleVisible => true;
        public IReadOnlyList<MediaTrack> Tracks => Array.Empty<MediaTrack>();
        public IReadOnlyList<ChapterInfo> Chapters => Array.Empty<ChapterInfo>();

        public int ApplySettingsCallCount { get; private set; }
        public int SetSubtitleMarginYCallCount { get; private set; }
        public bool ThrowObjectDisposedOnStats { get; set; }

        public event EventHandler<PlaybackState>? StateChanged { add { } remove { } }
        public event EventHandler<TimeSpan>? PositionChanged;
        public event EventHandler<TimeSpan>? DurationChanged { add { } remove { } }
        public event EventHandler<double>? VolumeChanged { add { } remove { } }
        public event EventHandler<bool>? MuteChanged { add { } remove { } }
        public event EventHandler<double>? SpeedChanged { add { } remove { } }
        public event EventHandler<IReadOnlyList<MediaTrack>>? TracksChanged { add { } remove { } }
        public event EventHandler<IReadOnlyList<ChapterInfo>>? ChaptersChanged { add { } remove { } }
        public event EventHandler<(int Width, int Height)>? VideoSizeChanged { add { } remove { } }
        public event EventHandler? VideoInfoChanged { add { } remove { } }
        public event EventHandler<string?>? MediaTitleChanged { add { } remove { } }
        public event EventHandler<bool>? HardwareDecodingChanged { add { } remove { } }
        public event EventHandler<bool>? SubtitleVisibilityChanged { add { } remove { } }
        public event EventHandler<string>? PlaybackError { add { } remove { } }

        public void EmitPosition(TimeSpan position)
        {
            Position = position;
            PositionChanged?.Invoke(this, position);
        }

        public Task LoadAsync(IMediaSource source, TimeSpan? startPosition = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PlayAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PauseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StepFrameAsync(bool forward, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetVolumeAsync(double volumePercent, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetMutedAsync(bool isMuted, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSpeedAsync(double speed, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SelectTrackAsync(TrackType trackType, int? trackId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SelectSecondarySubtitleTrackAsync(int? trackId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddExternalSubtitleAsync(string filePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleVisibilityAsync(bool isVisible, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleScaleAsync(double scale, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitlePositionAsync(int position, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAudioDelayAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleMarginYAsync(int marginY, CancellationToken cancellationToken = default)
        {
            SetSubtitleMarginYCallCount++;
            return Task.CompletedTask;
        }

        public Task SetVideoTransformAsync(VideoTransformState transform, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAbLoopAsync(TimeSpan? pointA, TimeSpan? pointB, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ApplySettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            ApplySettingsCallCount++;
            return Task.CompletedTask;
        }

        public PlaybackStatsSnapshot? GetPlaybackStats()
        {
            ObjectDisposedException.ThrowIf(ThrowObjectDisposedOnStats, this);
            return null;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
