using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using Xunit;

namespace AvioX.Tests;

public sealed class MainWindowViewModelPositionThrottleTests
{
    [Fact]
    public void PositionChangedThrottlesUiUpdatesWhileHudIsHiddenAndSyncsImmediatelyWhenShown()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        FakeSettingsStore settingsStore = new();
        ControllableMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore, timeProvider: clock);
        vm.PlaybackState = PlaybackState.Playing;
        vm.DurationSeconds = 300.0;

        int positionChangedNotifications = 0;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainWindowViewModel.PositionSeconds))
            {
                positionChangedNotifications++;
            }
        };

        // HUD visible: every position event applies immediately.
        vm.AreControlsVisible = true;
        engine.EmitPosition(TimeSpan.FromSeconds(10.0));
        clock.Advance(TimeSpan.FromMilliseconds(50));
        engine.EmitPosition(TimeSpan.FromSeconds(10.05));
        Assert.Equal(10.05, vm.PositionSeconds, precision: 3);
        Assert.Equal(2, positionChangedNotifications);

        // Hide HUD: rapid updates within 1s throttle interval are suppressed on UI/VM.
        vm.AreControlsVisible = false;
        clock.Advance(TimeSpan.FromMilliseconds(100));
        engine.EmitPosition(TimeSpan.FromSeconds(10.15));
        clock.Advance(TimeSpan.FromMilliseconds(200));
        engine.EmitPosition(TimeSpan.FromSeconds(10.35));
        clock.Advance(TimeSpan.FromMilliseconds(300));
        engine.EmitPosition(TimeSpan.FromSeconds(10.65));

        Assert.Equal(10.05, vm.PositionSeconds, precision: 3);
        Assert.Equal(2, positionChangedNotifications);

        // Advancing past HiddenHudPositionThrottleInterval (1s) allows one throttled update through.
        clock.Advance(TimeSpan.FromMilliseconds(500)); // total 1.1s since last update
        engine.EmitPosition(TimeSpan.FromSeconds(11.15));
        Assert.Equal(11.15, vm.PositionSeconds, precision: 3);
        Assert.Equal(3, positionChangedNotifications);

        // Another sub-second update while hidden is throttled...
        clock.Advance(TimeSpan.FromMilliseconds(250));
        engine.EmitPosition(TimeSpan.FromSeconds(11.40));
        Assert.Equal(11.15, vm.PositionSeconds, precision: 3);

        // ...and showing the HUD synchronizes immediately without waiting for another engine event.
        vm.AreControlsVisible = true;
        Assert.Equal(11.40, vm.PositionSeconds, precision: 3);
        Assert.Equal(4, positionChangedNotifications);
    }

    [Fact]
    public async Task SeekWhileHudIsHiddenSynchronizesImmediatelyFromLatestEnginePosition()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        FakeSettingsStore settingsStore = new();
        ControllableMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore, timeProvider: clock);
        vm.PlaybackState = PlaybackState.Playing;
        vm.DurationSeconds = 300.0;
        vm.AreControlsVisible = true;

        engine.EmitPosition(TimeSpan.FromSeconds(20.0));
        Assert.Equal(20.0, vm.PositionSeconds, precision: 3);

        vm.AreControlsVisible = false;
        clock.Advance(TimeSpan.FromMilliseconds(400));
        engine.EmitPosition(TimeSpan.FromSeconds(20.4));
        Assert.Equal(20.0, vm.PositionSeconds, precision: 3); // throttled

        // SeekRelativeAsync(+5) while hidden must base off latest engine position (20.4) and sync immediately.
        await vm.SeekRelativeAsync(5.0);
        Assert.Equal(25.4, vm.PositionSeconds, precision: 3);
        Assert.Equal(TimeSpan.FromSeconds(25.4), engine.LastSeekTarget);
    }

    [Fact]
    public void StatsOverlayPollsEngineOnlyWhileVisibleAndFormatsReadouts()
    {
        FakeSettingsStore settingsStore = new();
        ControllableMediaEngine engine = new()
        {
            StatsSnapshot = new PlaybackStatsSnapshot(
                VideoCodec: "hevc",
                VideoWidth: 3840,
                VideoHeight: 2160,
                HardwareDecoder: "d3d11va",
                IsHdr: true,
                VideoGamma: "pq",
                ToneMapping: "bt.2390",
                HdrComputePeak: true,
                EstimatedFps: 23.976,
                ContainerFps: 23.976,
                DroppedFrames: 2)
        };
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);
        vm.PlaybackState = PlaybackState.Playing;

        // Closed by default: zero calls even if RefreshPlaybackStats is invoked.
        Assert.False(vm.IsStatsOverlayVisible);
        vm.RefreshPlaybackStats();
        Assert.Equal(0, engine.StatsQueryCount);

        // Toggling open queries immediately and formats all readouts.
        vm.ToggleStatsOverlay();
        Assert.True(vm.IsStatsOverlayVisible);
        Assert.Equal(1, engine.StatsQueryCount);
        Assert.Equal("HEVC · 3840×2160", vm.StatsCodecResolution);
        Assert.Equal("d3d11va", vm.StatsHwdec);
        Assert.Equal("PQ · bt.2390 · peak", vm.StatsHdrToneMapping);
        Assert.Equal("23.98 / 23.98", vm.StatsFps);
        Assert.Equal("2", vm.StatsDroppedFrames);

        // Toggling closed stops further queries.
        vm.ToggleStatsOverlay();
        Assert.False(vm.IsStatsOverlayVisible);
        vm.RefreshPlaybackStats();
        Assert.Equal(1, engine.StatsQueryCount);
    }

    [Fact]
    public async Task IsPlayingRemainsTrueDuringSeekBufferingAndFalseWhenPaused()
    {
        FakeSettingsStore settingsStore = new();
        ControllableMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);

        vm.PlaybackState = PlaybackState.Playing;
        Assert.True(vm.IsPlaying);

        // Seeking while playing causes libmpv to briefly enter core-idle (Buffering);
        // IsPlaying must stay true so the transport icon never flickers to Play.
        vm.PlaybackState = PlaybackState.Buffering;
        Assert.True(vm.IsPlaying);

        // Toggling play/pause while buffering pauses rather than issuing a redundant play.
        await vm.TogglePlayPauseAsync();
        Assert.Equal(1, engine.PauseCallCount);
        Assert.Equal(0, engine.PlayCallCount);

        vm.PlaybackState = PlaybackState.Paused;
        Assert.False(vm.IsPlaying);

        await vm.TogglePlayPauseAsync();
        Assert.Equal(1, engine.PlayCallCount);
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

    private sealed class ControllableMediaEngine : IMediaEngine
    {
        public PlaybackState State => PlaybackState.Playing;
        public IMediaSource? CurrentSource => null;
        public TimeSpan Position { get; private set; }
        public TimeSpan Duration => TimeSpan.FromSeconds(300.0);
        public double Volume => 100.0;
        public bool IsMuted => false;
        public double Speed => 1.0;
        public (int Width, int Height) VideoSize => (3840, 2160);
        public int VideoWidth => 3840;
        public int VideoHeight => 2160;
        public bool IsHdrContent => true;
        public string? MediaTitle => "Sample";
        public bool IsHardwareDecodingActive => true;
        public string? EngineVersion => "0.39.0";
        public bool IsSubtitleVisible => true;
        public IReadOnlyList<MediaTrack> Tracks => Array.Empty<MediaTrack>();
        public IReadOnlyList<ChapterInfo> Chapters => Array.Empty<ChapterInfo>();

        public TimeSpan? LastSeekTarget { get; private set; }
        public PlaybackStatsSnapshot? StatsSnapshot { get; set; }
        public int StatsQueryCount { get; private set; }
        public int PlayCallCount { get; private set; }
        public int PauseCallCount { get; private set; }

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
        public Task PlayAsync(CancellationToken cancellationToken = default)
        {
            PlayCallCount++;
            return Task.CompletedTask;
        }

        public Task PauseAsync(CancellationToken cancellationToken = default)
        {
            PauseCallCount++;
            return Task.CompletedTask;
        }
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
        {
            LastSeekTarget = position;
            Position = position;
            return Task.CompletedTask;
        }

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

        public PlaybackStatsSnapshot? GetPlaybackStats()
        {
            StatsQueryCount++;
            return StatsSnapshot;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
