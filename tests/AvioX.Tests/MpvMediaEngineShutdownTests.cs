using System.Collections.Concurrent;
using AvioX.App.DesignSystem.Controls;
using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Core.Storage;
using AvioX.Media.Mpv;
using AvioX.Media.Mpv.Interop;
using Xunit;

namespace AvioX.Tests;

public sealed class MpvMediaEngineShutdownTests : IDisposable
{
    private readonly string _tempDir;

    public MpvMediaEngineShutdownTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"aviox-shutdown-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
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
            // Best-effort cleanup.
        }
    }

    [Fact]
    public async Task BeginShutdownAndDisposeAsyncCompleteWithoutDeadlockWhenFrameReadyActive()
    {
        CancellationToken testCt = TestContext.Current.CancellationToken;
        InMemorySettingsStore settingsStore = new(AppSettings.Default);
        MpvMediaEngine engine = new(settingsStore);

        int frameCountAfterShutdown = 0;
        bool shutdownStarted = false;

        engine.FrameReady += (_, _) =>
        {
            if (Volatile.Read(ref shutdownStarted))
            {
                Interlocked.Increment(ref frameCountAfterShutdown);
            }
        };

        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(testCt);
        Task redrawStorm = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                engine.RequestRedraw();
            }
        }, testCt);

        Volatile.Write(ref shutdownStarted, true);
        engine.BeginShutdown();
        engine.BeginShutdown(); // Idempotent

        await engine.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromMilliseconds(500), testCt);
        await engine.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromMilliseconds(500), testCt); // Idempotent

        await cts.CancelAsync();
        await redrawStorm;

        Assert.Equal(0, Volatile.Read(ref frameCountAfterShutdown));
    }

    [Fact]
    public async Task SaveResumePositionDoesNotDeadlockUnderSingleThreadedSynchronizationContext()
    {
        CancellationToken testCt = TestContext.Current.CancellationToken;
        string resumePath = Path.Combine(_tempDir, "resume.json");
        using JsonPlaybackResumeStore resumeStore = new(resumePath);
        InMemorySettingsStore settingsStore = new(AppSettings.Default with { ResumePlayback = ResumePlaybackMode.Ask });
        FakeMediaEngine fakeEngine = new(
            new LocalFileSource(Path.Combine(_tempDir, "movie.mkv")),
            position: TimeSpan.FromSeconds(125),
            duration: TimeSpan.FromSeconds(600));
        PlaylistController playlist = new(new EmptyDirectoryScanner());

        using MainWindowViewModel vm = new(settingsStore, fakeEngine, playlist, resumeStore);

        bool directCompleted = RunSynchronouslyOnSingleThreadedContext(
            () => vm.SaveCurrentPositionAsync(),
            TimeSpan.FromSeconds(2));
        Assert.True(directCompleted, "SaveCurrentPositionAsync deadlocked under a single-threaded SynchronizationContext.");

        ResumeEntry? snapshot = vm.TryCaptureResumeSnapshot();
        Assert.NotNull(snapshot);

        bool offloadedCompleted = RunSynchronouslyOnSingleThreadedContext(
            () => Task.Run(() => vm.SaveResumeSnapshotAsync(snapshot)),
            TimeSpan.FromSeconds(2));
        Assert.True(offloadedCompleted, "SaveResumeSnapshotAsync deadlocked when offloaded to Task.Run.");

        ResumeEntry? loaded = await resumeStore.GetAsync(fakeEngine.CurrentSource!.SourceKey, testCt);
        Assert.NotNull(loaded);
        Assert.Equal(125, Math.Round(loaded.Position.TotalSeconds));
    }

    [Fact]
    public void OverlayMenuAndPlaybackBlurDisableCleanlyWhenHiddenOrLiveBlurDisabled()
    {
        string resumePath = Path.Combine(_tempDir, "resume-blur.json");
        using JsonPlaybackResumeStore resumeStore = new(resumePath);
        InMemorySettingsStore settingsStore = new(AppSettings.Default with { GlassTransparency = GlassTransparencyMode.Default });
        FakeMediaEngine fakeEngine = new(
            new LocalFileSource(Path.Combine(_tempDir, "clip.mp4")),
            position: TimeSpan.FromSeconds(10),
            duration: TimeSpan.FromSeconds(120));
        PlaylistController playlist = new(new EmptyDirectoryScanner());

        using MainWindowViewModel vm = new(settingsStore, fakeEngine, playlist, resumeStore);

        Assert.False(vm.IsOverlayMenuOpen);
        Assert.False(vm.IsOverlayMenuBlurEnabled);
        Assert.False(vm.AutoHide.IsPopupOpen);

        vm.IsOverlayMenuOpen = true;
        Assert.True(vm.IsOverlayMenuBlurEnabled);
        Assert.True(vm.AutoHide.IsPopupOpen);

        vm.GlassTransparency = GlassTransparencyMode.Off;
        Assert.False(vm.IsOverlayMenuBlurEnabled);
        Assert.False(vm.IsPlaybackBlurEnabled);

        vm.GlassTransparency = GlassTransparencyMode.Frosted;
        Assert.True(vm.IsOverlayMenuBlurEnabled);

        vm.IsOverlayMenuOpen = false;
        Assert.False(vm.IsOverlayMenuBlurEnabled);
        Assert.False(vm.AutoHide.IsPopupOpen);
    }

    [Fact]
    public void UpdateActiveRenderingBackendUpdatesStatsOverlayLabelOnFallback()
    {
        RenderingBackend previous = AvioX.App.App.ActiveRenderingBackend;
        try
        {
            AvioX.App.App.ActiveRenderingBackend = RenderingBackend.D3D11;
            string resumePath = Path.Combine(_tempDir, "resume-backend-label.json");
            using JsonPlaybackResumeStore resumeStore = new(resumePath);
            InMemorySettingsStore settingsStore = new(AppSettings.Default);
            FakeMediaEngine fakeEngine = new(
                new LocalFileSource(Path.Combine(_tempDir, "clip.mp4")),
                position: TimeSpan.Zero,
                duration: TimeSpan.FromSeconds(60));
            PlaylistController playlist = new(new EmptyDirectoryScanner());

            using MainWindowViewModel vm = new(settingsStore, fakeEngine, playlist, resumeStore);

            Assert.Equal("D3D11", vm.ActiveBackendLabel);

            vm.UpdateActiveRenderingBackend(RenderingBackend.Angle);
            Assert.Equal("ANGLE", vm.ActiveBackendLabel);

            vm.UpdateActiveRenderingBackend(RenderingBackend.Wgl);
            Assert.Equal("WGL", vm.ActiveBackendLabel);
        }
        finally
        {
            AvioX.App.App.ActiveRenderingBackend = previous;
        }
    }

    [Theory]
    [InlineData("d3d11va", true)]
    [InlineData("d3d11va-copy", true)]
    [InlineData("dxva2", true)]
    [InlineData("nvdec", true)]
    [InlineData("no", false)]
    [InlineData("NO", false)]
    [InlineData("none", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void IsHardwareDecodingActiveValueMapsMpvHwdecCurrentCleanly(string? hwdecCurrent, bool expected)
    {
        Assert.Equal(expected, MpvOptionBuilder.IsHardwareDecodingActiveValue(hwdecCurrent));
    }

    [Fact]
    public void ShowPrevNextControlsAndHardwareDecodingLabelReflectPlaylistAndSettings()
    {
        string resumePath = Path.Combine(_tempDir, "resume-ui-state.json");
        using JsonPlaybackResumeStore resumeStore = new(resumePath);
        InMemorySettingsStore hwStore = new(AppSettings.Default with { HardwareDecodingMode = HardwareDecodingMode.AutoSafe });
        InMemorySettingsStore swStore = new(AppSettings.Default with { HardwareDecodingMode = HardwareDecodingMode.Software });
        FakeMediaEngine fakeEngine = new(null, TimeSpan.Zero, TimeSpan.Zero);
        PlaylistController playlist = new(new EmptyDirectoryScanner());

        using MainWindowViewModel hwVm = new(hwStore, fakeEngine, playlist, resumeStore);
        using MainWindowViewModel swVm = new(swStore, fakeEngine, playlist, resumeStore);

        Assert.True(hwVm.IsHardwareDecodingActive);
        Assert.Equal("HW", hwVm.HardwareDecodingLabel);
        Assert.False(swVm.IsHardwareDecodingActive);
        Assert.Equal("SW", swVm.HardwareDecodingLabel);

        // Idle state: all TitleBar badges stay hidden until media is active.
        Assert.False(hwVm.HasActiveMedia);
        Assert.False(hwVm.IsDecoderBadgeVisible);
        Assert.False(hwVm.IsSpeedBadgeVisible);
        Assert.False(hwVm.IsResolutionBadgeVisible);
        Assert.False(hwVm.IsHdrBadgeVisible);

        hwVm.PlaybackState = PlaybackState.Playing;
        hwVm.VideoWidth = 1920;
        hwVm.VideoHeight = 1080;
        hwVm.IsHdrContent = true;

        Assert.True(hwVm.HasActiveMedia);
        Assert.True(hwVm.IsDecoderBadgeVisible);
        Assert.True(hwVm.IsSpeedBadgeVisible);
        Assert.Equal("1x", hwVm.SpeedBadgeLabel);
        Assert.True(hwVm.IsResolutionBadgeVisible);
        Assert.Equal("FHD", hwVm.ResolutionBadgeLabel);
        Assert.True(hwVm.IsHdrBadgeVisible);

        Assert.False(hwVm.ShowPrevNextControls);

        hwVm.PlaylistItems.Add(new PlaylistRowViewModel(0, "video1.mkv", true));
        Assert.False(hwVm.ShowPrevNextControls);

        hwVm.PlaylistItems.Add(new PlaylistRowViewModel(1, "video2.mkv", false));
        Assert.True(hwVm.ShowPrevNextControls);
    }

    [Fact]
    public void DeferredBlurDetachPreservesBlurDuringFadeOutAndIsSettingsOpenHoldsAutoHide()
    {
        string resumePath = Path.Combine(_tempDir, "resume-blur-settings.json");
        using JsonPlaybackResumeStore resumeStore = new(resumePath);
        InMemorySettingsStore store = new(AppSettings.Default with { GlassTransparency = GlassTransparencyMode.Default });
        FakeMediaEngine fakeEngine = new(null, TimeSpan.Zero, TimeSpan.Zero);
        PlaylistController playlist = new(new EmptyDirectoryScanner());

        using MainWindowViewModel vm = new(store, fakeEngine, playlist, resumeStore);
        vm.PlaybackState = PlaybackState.Playing;

        Assert.True(vm.IsTitleBarBlurEnabled);
        Assert.True(vm.IsPlaybackBlurEnabled);

        // When controls start fading out, blur remains active until fade-out completes.
        vm.AreControlsVisible = false;
        Assert.True(vm.IsTitleBarBlurEnabled);
        Assert.True(vm.IsPlaybackBlurEnabled);

        // Once the post-fade timer detaches blur, both drop to false (zero hidden blur leak).
        vm.IsControlsBlurActive = false;
        Assert.False(vm.IsTitleBarBlurEnabled);
        Assert.False(vm.IsPlaybackBlurEnabled);

        // Re-showing controls immediately re-enables blur for fade-in.
        vm.AreControlsVisible = true;
        Assert.True(vm.IsControlsBlurActive);
        Assert.True(vm.IsTitleBarBlurEnabled);
        Assert.True(vm.IsPlaybackBlurEnabled);

        // Disabling Transparency in Settings detaches glass immediately.
        vm.GlassTransparency = GlassTransparencyMode.Off;
        Assert.False(vm.IsTitleBarBlurEnabled);
        Assert.False(vm.IsPlaybackBlurEnabled);

        // In-app Settings overlay holds AutoHideController.IsPopupOpen cleanly alongside overlay menus.
        Assert.False(vm.AutoHide.IsPopupOpen);
        vm.IsSettingsOpen = true;
        Assert.True(vm.AutoHide.IsPopupOpen);
        vm.IsOverlayMenuOpen = true;
        vm.IsSettingsOpen = false;
        Assert.True(vm.AutoHide.IsPopupOpen);
        vm.IsOverlayMenuOpen = false;
        Assert.False(vm.AutoHide.IsPopupOpen);
    }

    [Fact]
    public void MpvRenderParamTypeMatchesLibMpvRenderHeaderValues()
    {
        Assert.Equal(10, (int)MpvRenderParamType.AdvancedControl);
        Assert.Equal(11, (int)MpvRenderParamType.NextFrameInfo);
        Assert.Equal(12, (int)MpvRenderParamType.BlockForTargetTime);
        Assert.Equal(13, (int)MpvRenderParamType.SkipRendering);
    }

    [Theory]
    [InlineData(false, true, 20.0, 0.30, 1.00, -0.10, 0.30, 0.30, 0.40, 0.50)]
    [InlineData(true, true, 20.0, 0.30, 1.10, 0.00, 0.16, 0.20, 0.22, 0.30)]
    [InlineData(false, false, 0.0, 0.85, 1.00, 0.00, 0.00, 0.00, 0.00, 0.50)]
    [InlineData(true, false, 0.0, 0.91, 1.00, 0.00, 0.00, 0.00, 0.00, 0.30)]
    public void GlassSurfaceTokensReturnLockedFinalizedPresets(
        bool isLight,
        bool isBlurEnabled,
        double expectedBlurRadius,
        double expectedSurfaceOpacity,
        double expectedVibrancy,
        double expectedBackdropBrightness,
        double expectedRimLightIntensity,
        double expectedSheenGloss,
        double expectedEdgeRefraction,
        double expectedShadowDepth)
    {
        GlassSurfacePreset preset = GlassSurfaceTokens.GetPreset(isLight, isBlurEnabled);

        Assert.Equal(expectedBlurRadius, preset.BlurRadius);
        Assert.Equal(expectedSurfaceOpacity, preset.SurfaceOpacity);
        Assert.Equal(expectedVibrancy, preset.Vibrancy);
        Assert.Equal(expectedBackdropBrightness, preset.BackdropBrightness);
        Assert.Equal(expectedRimLightIntensity, preset.RimLightIntensity);
        Assert.Equal(expectedSheenGloss, preset.SheenGloss);
        Assert.Equal(expectedEdgeRefraction, preset.EdgeRefraction);
        Assert.Equal(expectedShadowDepth, preset.ShadowDepth);
    }

    private static bool RunSynchronouslyOnSingleThreadedContext(Func<Task> action, TimeSpan timeout)
    {
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        BlockingSingleThreadSyncContext syncContext = new();
        SynchronizationContext.SetSynchronizationContext(syncContext);
        try
        {
            return action().Wait(timeout);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private sealed class BlockingSingleThreadSyncContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            // Enqueues without pumping while the caller thread is blocked — any missing ConfigureAwait(false)
            // will reliably deadlock if waited synchronously.
            _queue.Enqueue((d, state));
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            d(state);
        }
    }

    private sealed class InMemorySettingsStore : ISettingsStore
    {
        private AppSettings _current;

        public InMemorySettingsStore(AppSettings initial)
        {
            _current = initial.Normalize();
        }

        public AppSettings Current => _current;

        public event EventHandler<AppSettings>? SettingsChanged;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_current);
        }

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            _current = settings.Normalize();
            SettingsChanged?.Invoke(this, _current);
            return Task.CompletedTask;
        }

        public Task<AppSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            _current = AppSettings.Default;
            SettingsChanged?.Invoke(this, _current);
            return Task.FromResult(_current);
        }
    }

    private sealed class EmptyDirectoryScanner : IMediaDirectoryScanner
    {
        public IReadOnlyList<string> GetSiblingVideoFiles(string filePath)
        {
            return [filePath];
        }
    }

    private sealed class FakeMediaEngine : IMediaEngine
    {
        public FakeMediaEngine(IMediaSource? source, TimeSpan position, TimeSpan duration)
        {
            CurrentSource = source;
            Position = position;
            Duration = duration;
        }

        public PlaybackState State => PlaybackState.Playing;
        public IMediaSource? CurrentSource { get; }
        public TimeSpan Position { get; }
        public TimeSpan Duration { get; }
        public double Volume => 100.0;
        public bool IsMuted => false;
        public double Speed => 1.0;
        public (int Width, int Height) VideoSize => (1920, 1080);
        public int VideoWidth => VideoSize.Width;
        public int VideoHeight => VideoSize.Height;
        public bool IsHdrContent => false;
        public string? MediaTitle => CurrentSource?.DisplayName;
        public bool IsHardwareDecodingActive => true;
        public string? EngineVersion => null;
        public bool IsSubtitleVisible => true;
        public IReadOnlyList<MediaTrack> Tracks => Array.Empty<MediaTrack>();
        public IReadOnlyList<ChapterInfo> Chapters => Array.Empty<ChapterInfo>();

        public event EventHandler<PlaybackState>? StateChanged { add { } remove { } }
        public event EventHandler<TimeSpan>? PositionChanged { add { } remove { } }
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

        public Task LoadAsync(IMediaSource source, TimeSpan? startPosition = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PlayAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PauseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetVolumeAsync(double volumePercent, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetMutedAsync(bool isMuted, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSpeedAsync(double speed, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SelectTrackAsync(TrackType trackType, int? trackId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddExternalSubtitleAsync(string filePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleScaleAsync(double scale, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitlePositionAsync(int position, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAbLoopAsync(TimeSpan? pointA, TimeSpan? pointB, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StepFrameAsync(bool forward, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetVideoTransformAsync(VideoTransformState transform, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SelectSecondarySubtitleTrackAsync(int? trackId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleVisibilityAsync(bool isVisible, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAudioDelayAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleMarginYAsync(int marginY, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ApplySettingsAsync(AppSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public PlaybackStatsSnapshot? GetPlaybackStats() => null;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
