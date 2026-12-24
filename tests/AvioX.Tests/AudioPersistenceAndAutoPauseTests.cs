using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Controllers;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Core.Storage;
using Xunit;

namespace AvioX.Tests;

public sealed class AudioPersistenceAndAutoPauseTests : IDisposable
{
    private readonly string _tempDir;

    public AudioPersistenceAndAutoPauseTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AvioX_AudioAutoPause_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task VolumeWithAndWithoutBoostIsMutedAndSmartAutoPauseRoundTripThroughJsonStore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string path = Path.Combine(_tempDir, "audio-settings.json");

        using (JsonSettingsStore store = new(path))
        {
            await store.SaveAsync(
                AppSettings.Default with
                {
                    VolumeBoostEnabled = true,
                    Volume = 142,
                    IsMuted = true,
                    SmartAutoPause = false
                },
                ct);
        }

        using (JsonSettingsStore reload = new(path))
        {
            AppSettings loaded = await reload.LoadAsync(ct);
            Assert.True(loaded.VolumeBoostEnabled);
            Assert.Equal(142, loaded.Volume);
            Assert.True(loaded.IsMuted);
            Assert.False(loaded.SmartAutoPause);
        }

        // Clamped to 0..100 when VolumeBoostEnabled is false
        string clampedPath = Path.Combine(_tempDir, "audio-clamped.json");
        await File.WriteAllTextAsync(
            clampedPath,
            """
            {
              "VolumeBoostEnabled": false,
              "Volume": 142,
              "IsMuted": false,
              "SmartAutoPause": true
            }
            """,
            ct);

        using JsonSettingsStore clampedStore = new(clampedPath);
        AppSettings clamped = await clampedStore.LoadAsync(ct);
        Assert.False(clamped.VolumeBoostEnabled);
        Assert.Equal(100, clamped.Volume);
        Assert.False(clamped.IsMuted);
        Assert.True(clamped.SmartAutoPause);
    }

    [Fact]
    public async Task ViewModelRestoresSavedAudioStateDebouncesWritesAndClampsLiveWhenSettingsDisablesBoost()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualTimerTimeProvider clock = new(new DateTimeOffset(2026, 12, 24, 14, 0, 0, TimeSpan.Zero));
        InMemorySettingsStore settingsStore = new(AppSettings.Default with
        {
            VolumeBoostEnabled = true,
            Volume = 135,
            IsMuted = true
        });
        RecordingMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        using JsonPlaybackResumeStore resumeStore = new(Path.Combine(_tempDir, "resume.json"));

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore, timeProvider: clock);

        // Restored immediately on startup
        Assert.True(vm.VolumeBoostEnabled);
        Assert.Equal(150.0, vm.MaxVolume);
        Assert.Equal(135.0, vm.Volume);
        Assert.True(vm.IsMuted);

        // Continuous volume slider drags coalesce without saving until debounce expires or flush runs
        int savesBefore = settingsStore.SaveCount;
        await vm.SetVolumeAsync(120);
        await vm.SetVolumeAsync(128);
        await vm.SetVolumeAsync(145);
        await vm.ToggleMuteAsync(); // unmute -> false
        Assert.Equal(savesBefore, settingsStore.SaveCount);
        Assert.False(vm.IsMuted);

        // Flush on close persists the coalesced final state in a single write
        await vm.FlushPendingAudioStateAsync(ct);
        Assert.Equal(savesBefore + 1, settingsStore.SaveCount);
        Assert.Equal(145, settingsStore.Current.Volume);
        Assert.False(settingsStore.Current.IsMuted);

        // Debounced audio save must NOT trigger redundant engine ApplySettingsAsync
        Assert.Equal(0, engine.ApplySettingsCallCount);

        // Saving unrelated setting via SettingsViewModel preserves Volume=145 & IsMuted=false
        using SettingsViewModel settingsVm = new(settingsStore);
        settingsVm.SeekStepSeconds = 10;
        await settingsVm.SaveCurrentAsync(ct);
        Assert.Equal(145, settingsStore.Current.Volume);
        Assert.False(settingsStore.Current.IsMuted);

        // Disabling VolumeBoostEnabled from Settings UI immediately clamps live UI slider, libmpv, AND persisted Volume to 100%
        settingsVm.VolumeBoostEnabled = false;
        await settingsVm.SaveCurrentAsync(ct);

        Assert.False(vm.VolumeBoostEnabled);
        Assert.Equal(100.0, vm.MaxVolume);
        Assert.Equal(100.0, vm.Volume);
        Assert.Equal(100.0, engine.LastSetVolume);
        Assert.Equal(100, settingsStore.Current.Volume);
        Assert.True(engine.ApplySettingsCallCount >= 1);
    }

    [Fact]
    public void AudioDisconnectDetectorPausesOnlyOnActiveOutputLossNeverOnNewDevicePlugin()
    {
        ManualTimerTimeProvider clock = new(new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero));
        AudioDeviceDisconnectDetector detector = new(clock);

        const string speakersId = "{0.0.0.00000000}.{speakers}";
        const string headphonesId = "{0.0.0.00000000}.{headphones}";
        const string unusedMonitorId = "{0.0.0.00000000}.{hdmi-monitor}";

        detector.InitializeActiveDevice(speakersId);

        // 1. Plugging in headphones (becomes active + new default) must NOT pause playback
        Assert.False(detector.OnDeviceStateChanged(headphonesId, isActive: true));
        Assert.False(detector.OnDefaultDeviceChanged(isRender: true, isRelevantRole: true, headphonesId));
        Assert.Equal(headphonesId, detector.ActiveRenderDeviceId);

        // 2. Unplugging an unrelated secondary HDMI output must NOT pause playback
        Assert.False(detector.OnDeviceStateChanged(unusedMonitorId, isActive: false));
        Assert.False(detector.OnDeviceRemoved(unusedMonitorId));

        // 3. Capture device changes (microphone) must NOT pause playback
        Assert.False(detector.OnDefaultDeviceChanged(isRender: false, isRelevantRole: true, null));

        // 4. Unplugging active headphones where OnDeviceStateChanged fires BEFORE OnDefaultDeviceChanged -> PAUSE!
        Assert.True(detector.OnDeviceStateChanged(headphonesId, isActive: false));
        Assert.False(detector.OnDefaultDeviceChanged(isRender: true, isRelevantRole: true, speakersId));
        Assert.Equal(speakersId, detector.ActiveRenderDeviceId);

        // 5. Plugging headphones back in -> no pause
        Assert.False(detector.OnDeviceStateChanged(headphonesId, isActive: true));
        Assert.False(detector.OnDefaultDeviceChanged(isRender: true, isRelevantRole: true, headphonesId));

        // 6. Reverse driver order: Windows switches default to speakers FIRST, then marks headphones UNPLUGGED 150ms later -> PAUSE!
        Assert.False(detector.OnDefaultDeviceChanged(isRender: true, isRelevantRole: true, speakersId));
        clock.Advance(TimeSpan.FromMilliseconds(150));
        Assert.True(detector.OnDeviceStateChanged(headphonesId, isActive: false));

        // 7. Manual switch between two active devices -> old device removed much later (>2s) does NOT trigger stale pause
        Assert.False(detector.OnDefaultDeviceChanged(isRender: true, isRelevantRole: true, headphonesId));
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.False(detector.OnDeviceStateChanged(speakersId, isActive: false));

        // 8. Removing the last remaining output device (newDefault == null) -> PAUSE immediately!
        Assert.True(detector.OnDefaultDeviceChanged(isRender: true, isRelevantRole: true, null));
        Assert.Null(detector.ActiveRenderDeviceId);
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

    private sealed class ManualTimerTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = startUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow += delta;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            return new NoOpTimer();
        }

        private sealed class NoOpTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class EmptyDirectoryScanner : IMediaDirectoryScanner
    {
        public IReadOnlyList<string> GetSiblingVideoFiles(string filePath) => [filePath];
    }

    private sealed class InMemorySettingsStore(AppSettings initial) : ISettingsStore
    {
        public AppSettings Current { get; private set; } = initial.Normalize();

        public int SaveCount { get; private set; }

        public event EventHandler<AppSettings>? SettingsChanged;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            SaveCount++;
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

    private sealed class RecordingMediaEngine : IMediaEngine
    {
        public PlaybackState State => PlaybackState.Playing;
        public IMediaSource? CurrentSource => null;
        public TimeSpan Position => TimeSpan.Zero;
        public TimeSpan Duration => TimeSpan.FromMinutes(10);
        public double Volume { get; private set; } = 135.0;
        public bool IsMuted { get; private set; } = true;
        public double Speed => 1.0;
        public (int Width, int Height) VideoSize => (1920, 1080);
        public int VideoWidth => 1920;
        public int VideoHeight => 1080;
        public bool IsHdrContent => false;
        public string? MediaTitle => null;
        public bool IsHardwareDecodingActive => true;
        public string? EngineVersion => "0.42.0";
        public bool IsSubtitleVisible => true;
        public IReadOnlyList<MediaTrack> Tracks => Array.Empty<MediaTrack>();
        public IReadOnlyList<ChapterInfo> Chapters => Array.Empty<ChapterInfo>();

        public double? LastSetVolume { get; private set; }
        public bool? LastSetMuted { get; private set; }
        public int ApplySettingsCallCount { get; private set; }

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

        public Task SetVolumeAsync(double volumePercent, CancellationToken cancellationToken = default)
        {
            Volume = volumePercent;
            LastSetVolume = volumePercent;
            return Task.CompletedTask;
        }

        public Task SetMutedAsync(bool isMuted, CancellationToken cancellationToken = default)
        {
            IsMuted = isMuted;
            LastSetMuted = isMuted;
            return Task.CompletedTask;
        }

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

        public Task ApplySettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            ApplySettingsCallCount++;
            return Task.CompletedTask;
        }

        public PlaybackStatsSnapshot? GetPlaybackStats() => null;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
