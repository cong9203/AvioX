using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Controllers;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using Xunit;

namespace AvioX.Tests;

public sealed class SubtitleSyncAndAutoLiftTests
{
    [Fact]
    public void SyncDelayStateStepsWithoutDriftClampsAndFormatsCorrectly()
    {
        SyncDelayState state = SyncDelayState.Zero;
        Assert.False(state.HasAnyDelay);
        Assert.Equal("0.0s", SyncDelayState.FormatSubtitleDelay(state.SubtitleDelayMs));
        Assert.Equal("0ms", SyncDelayState.FormatAudioDelay(state.AudioDelayMs));

        state = state.StepSubtitle(3);
        Assert.Equal(300, state.SubtitleDelayMs);
        Assert.Equal(0.3, state.SubtitleDelaySeconds, precision: 6);
        Assert.Equal("+0.3s", SyncDelayState.FormatSubtitleDelay(state.SubtitleDelayMs));
        Assert.True(state.HasSubtitleDelay);
        Assert.True(state.HasAnyDelay);

        state = state.StepSubtitle(-5);
        Assert.Equal(-200, state.SubtitleDelayMs);
        Assert.Equal("-0.2s", SyncDelayState.FormatSubtitleDelay(state.SubtitleDelayMs));

        state = state.StepAudio(2);
        Assert.Equal(100, state.AudioDelayMs);
        Assert.Equal("+100ms", SyncDelayState.FormatAudioDelay(state.AudioDelayMs));
        Assert.True(state.HasAudioDelay);

        state = state.StepAudio(-3);
        Assert.Equal(-50, state.AudioDelayMs);
        Assert.Equal("-50ms", SyncDelayState.FormatAudioDelay(state.AudioDelayMs));

        // Clamp bounds
        Assert.Equal(
            SyncDelayState.MaxSubtitleDelayMilliseconds,
            state.StepSubtitle(10_000).SubtitleDelayMs);
        Assert.Equal(
            SyncDelayState.MinSubtitleDelayMilliseconds,
            state.StepSubtitle(-10_000).SubtitleDelayMs);
        Assert.Equal(
            SyncDelayState.MaxAudioDelayMilliseconds,
            state.StepAudio(10_000).AudioDelayMs);
        Assert.Equal(
            SyncDelayState.MinAudioDelayMilliseconds,
            state.StepAudio(-10_000).AudioDelayMs);

        Assert.False(state.ResetSubtitle().HasSubtitleDelay);
        Assert.True(state.ResetSubtitle().HasAudioDelay);
        Assert.False(state.ResetAudio().HasAudioDelay);
        Assert.False(SyncDelayState.ResetAll().HasAnyDelay);
    }

    [Fact]
    public void SubtitleAutoLiftCalculatorPreservesBaselineAndScalesForWindowedAndFullscreen()
    {
        int baseline = SubtitleAutoLiftCalculator.MapBaseMarginPercentToMpvUnits(5);
        Assert.Equal(36, baseline);

        // HUD hidden always restores exact baseline.
        Assert.Equal(
            baseline,
            SubtitleAutoLiftCalculator.CalculateEffectiveMarginY(5, isHudVisible: false, 720, isFullscreen: false));
        Assert.Equal(
            baseline,
            SubtitleAutoLiftCalculator.CalculateEffectiveMarginY(5, isHudVisible: false, 1080, isFullscreen: true));

        // HUD visible lifts above bottom controls.
        int windowed720 = SubtitleAutoLiftCalculator.CalculateEffectiveMarginY(5, isHudVisible: true, 720, isFullscreen: false);
        int fullscreen1080 = SubtitleAutoLiftCalculator.CalculateEffectiveMarginY(5, isHudVisible: true, 1080, isFullscreen: true);
        int tinyWindow360 = SubtitleAutoLiftCalculator.CalculateEffectiveMarginY(5, isHudVisible: true, 360, isFullscreen: false);

        Assert.Equal(96, windowed720);
        Assert.True(fullscreen1080 > baseline);
        Assert.True(tinyWindow360 > windowed720);
        Assert.InRange(tinyWindow360, baseline, SubtitleAutoLiftCalculator.MaxAutoLiftMarginY);

        // High user baseline is never lowered when HUD is shown.
        int highBaseline = SubtitleAutoLiftCalculator.MapBaseMarginPercentToMpvUnits(25);
        Assert.Equal(
            highBaseline,
            SubtitleAutoLiftCalculator.CalculateEffectiveMarginY(25, isHudVisible: true, 1080, isFullscreen: true));

        // Degenerate viewport heights fall back cleanly without NaN/exceptions.
        Assert.True(
            SubtitleAutoLiftCalculator.CalculateEffectiveMarginY(5, isHudVisible: true, 0, isFullscreen: false) >= baseline);
    }

    [Fact]
    public async Task ViewModelRoutesFrameStepPercentageJumpAndDismissesSmartResume()
    {
        FakeSettingsStore settingsStore = new();
        RecordingMediaEngine engine = new();
        await engine.LoadAsync(
            new LocalFileSource(@"D:\Movies\sample.mkv"),
            cancellationToken: TestContext.Current.CancellationToken);
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);
        vm.PlaybackState = PlaybackState.Playing;
        vm.DurationSeconds = 600.0;
        vm.ResumePrompt.EvaluateOnMediaLoad(
            ResumePlaybackMode.Ask,
            savedPosition: TimeSpan.FromSeconds(120),
            duration: TimeSpan.FromSeconds(600),
            respectResume: true);
        Assert.True(vm.IsResumePromptVisible);

        string? osd = await vm.SeekToPercentageDigitAsync(5);
        Assert.Equal("50% • 05:00", osd);
        Assert.Equal(TimeSpan.FromSeconds(300), engine.LastSeekTarget);
        Assert.False(vm.IsResumePromptVisible);

        SystemMediaTransportState? lastTransport = null;
        vm.TransportStateChanged += (_, state) => lastTransport = state;

        await vm.StepFrameAsync(forward: true);
        await vm.StepFrameAsync(forward: false);

        Assert.Equal([true, false], engine.FrameSteps);
        Assert.Equal(PlaybackState.Paused, vm.PlaybackState);
        Assert.NotNull(lastTransport);
        Assert.Equal(SystemMediaPlaybackStatus.Paused, lastTransport.Status);
    }

    [Fact]
    public async Task ViewModelManagesSubtitleVisibilityDualSubtitlesAndExternalSubtitleDrops()
    {
        FakeSettingsStore settingsStore = new();
        RecordingMediaEngine engine = new();
        await engine.LoadAsync(
            new LocalFileSource(@"D:\Movies\sample.mkv"),
            cancellationToken: TestContext.Current.CancellationToken);
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);
        vm.PlaybackState = PlaybackState.Playing;

        MediaTrack sub1 = new(1, TrackType.Subtitle, "English", "eng", "subrip", true, false, IsSelected: true);
        MediaTrack sub2 = new(2, TrackType.Subtitle, "Vietnamese", "vie", "ass", false, false, IsSelected: false, IsSecondarySelected: true);
        engine.EmitTracks([sub1, sub2]);

        Assert.Equal(1, vm.PrimarySubtitleTrackId);
        Assert.Equal(2, vm.SecondarySubtitleTrackId);

        // Toggle visibility preserves selected primary & secondary tracks.
        await vm.ToggleSubtitleVisibilityAsync();
        Assert.False(vm.IsSubtitleVisible);
        Assert.Equal(false, engine.LastSubtitleVisibility);
        Assert.Equal(1, vm.PrimarySubtitleTrackId);
        Assert.Equal(2, vm.SecondarySubtitleTrackId);

        // Selecting secondary equal to primary is rejected/cleared.
        await vm.SelectSecondarySubtitleTrackAsync(1);
        Assert.Null(vm.SecondarySubtitleTrackId);
        Assert.Null(engine.LastSecondarySubtitleId);

        // Select secondary = 2, then switch primary to 2 -> secondary clears cleanly.
        await vm.SelectSecondarySubtitleTrackAsync(2);
        Assert.Equal(2, vm.SecondarySubtitleTrackId);
        await vm.SelectSubtitleTrackAsync(2);
        Assert.Equal(2, vm.PrimarySubtitleTrackId);
        Assert.Null(vm.SecondarySubtitleTrackId);

        // Subtitles-only drop attaches without replacing playlist and restores visibility.
        string? loadedOsd = null;
        vm.ExternalSubtitleLoaded += (_, message) => loadedOsd = message;
        await vm.OpenPathsAsync([@"D:\Subs\movie.vi.srt"]);

        Assert.Equal([@"D:\Subs\movie.vi.srt"], engine.AddedSubtitles);
        Assert.True(vm.IsSubtitleVisible);
        Assert.Equal("Subtitle loaded: movie.vi.srt", loadedOsd);
    }

    [Fact]
    public async Task AutoLiftNeverMutatesPersistedSettingsAndReappliesAfterSettingsChange()
    {
        FakeSettingsStore settingsStore = new(AppSettings.Default with { SubtitleVerticalMarginPercent = 5 });
        RecordingMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        NoOpResumeStore resumeStore = new();

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);
        vm.UpdateViewportHeight(720);
        vm.PlaybackState = PlaybackState.Playing;
        vm.AreControlsVisible = true;

        int lifted = engine.LastSubtitleMarginY ?? -1;
        Assert.Equal(96, lifted);
        Assert.Equal(0, settingsStore.SaveCallCount);
        Assert.Equal(5, settingsStore.Current.SubtitleVerticalMarginPercent);

        vm.AreControlsVisible = false;
        Assert.Equal(36, engine.LastSubtitleMarginY);
        Assert.Equal(0, settingsStore.SaveCallCount);

        vm.AreControlsVisible = true;
        Assert.Equal(96, engine.LastSubtitleMarginY);

        // Live settings change preserves active Auto-Lift offset.
        await settingsStore.SaveAsync(
            settingsStore.Current with { SubtitleFontScalePercent = 115 },
            TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(96, engine.LastSubtitleMarginY);
        Assert.Equal(5, settingsStore.Current.SubtitleVerticalMarginPercent);
    }

    [Fact]
    public void SettingsShortcutsListDocumentsAllBatch2Shortcuts()
    {
        FakeSettingsStore settingsStore = new();
        using SettingsViewModel vm = new(settingsStore);

        Assert.Contains(vm.Shortcuts, s => s.Keys.Contains("Hold Left-Click", StringComparison.Ordinal));
        Assert.Contains(vm.Shortcuts, s => s.Keys.Contains("0 – 9", StringComparison.Ordinal));
        Assert.Contains(vm.Shortcuts, s => s.Keys.Contains(". / ,", StringComparison.Ordinal));
        Assert.Contains(vm.Shortcuts, s => s.Keys == "V");
        Assert.Contains(vm.Shortcuts, s => s.Keys.Contains("Z / X", StringComparison.Ordinal));
        Assert.Contains(vm.Shortcuts, s => s.Keys.Contains("Shift + Z / X", StringComparison.Ordinal));
    }

    private sealed class FakeSettingsStore(AppSettings? initial = null) : ISettingsStore
    {
        public AppSettings Current { get; private set; } = (initial ?? AppSettings.Default).Normalize();
        public int SaveCallCount { get; private set; }
        public event EventHandler<AppSettings>? SettingsChanged;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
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
        public PlaybackState State { get; private set; } = PlaybackState.Playing;
        public IMediaSource? CurrentSource { get; private set; }
        public TimeSpan Position { get; private set; }
        public TimeSpan Duration => TimeSpan.FromSeconds(600);
        public double Volume => 100.0;
        public bool IsMuted => false;
        public double Speed => 1.0;
        public (int Width, int Height) VideoSize => (1920, 1080);
        public int VideoWidth => 1920;
        public int VideoHeight => 1080;
        public bool IsHdrContent => false;
        public string? MediaTitle => "Sample";
        public bool IsHardwareDecodingActive => true;
        public string? EngineVersion => "0.42.0";
        public bool IsSubtitleVisible { get; private set; } = true;
        public IReadOnlyList<MediaTrack> Tracks { get; private set; } = Array.Empty<MediaTrack>();
        public IReadOnlyList<ChapterInfo> Chapters => Array.Empty<ChapterInfo>();

        public TimeSpan? LastSeekTarget { get; private set; }
        public List<bool> FrameSteps { get; } = [];
        public List<string> AddedSubtitles { get; } = [];
        public int? LastSecondarySubtitleId { get; private set; } = -1;
        public bool? LastSubtitleVisibility { get; private set; }
        public int? LastSubtitleMarginY { get; private set; }

        public event EventHandler<PlaybackState>? StateChanged { add { } remove { } }
        public event EventHandler<TimeSpan>? PositionChanged { add { } remove { } }
        public event EventHandler<TimeSpan>? DurationChanged { add { } remove { } }
        public event EventHandler<double>? VolumeChanged { add { } remove { } }
        public event EventHandler<bool>? MuteChanged { add { } remove { } }
        public event EventHandler<double>? SpeedChanged { add { } remove { } }
        public event EventHandler<IReadOnlyList<MediaTrack>>? TracksChanged;
        public event EventHandler<IReadOnlyList<ChapterInfo>>? ChaptersChanged { add { } remove { } }
        public event EventHandler<(int Width, int Height)>? VideoSizeChanged { add { } remove { } }
        public event EventHandler? VideoInfoChanged { add { } remove { } }
        public event EventHandler<string?>? MediaTitleChanged { add { } remove { } }
        public event EventHandler<bool>? HardwareDecodingChanged { add { } remove { } }
        public event EventHandler<bool>? SubtitleVisibilityChanged;
        public event EventHandler<string>? PlaybackError { add { } remove { } }

        public void EmitTracks(IReadOnlyList<MediaTrack> tracks)
        {
            Tracks = tracks;
            TracksChanged?.Invoke(this, tracks);
        }

        public Task LoadAsync(IMediaSource source, TimeSpan? startPosition = null, CancellationToken cancellationToken = default)
        {
            CurrentSource = source;
            State = PlaybackState.Playing;
            return Task.CompletedTask;
        }

        public Task PlayAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PauseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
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

        public Task AddExternalSubtitleAsync(string filePath, CancellationToken cancellationToken = default)
        {
            AddedSubtitles.Add(filePath);
            return Task.CompletedTask;
        }

        public Task SetSubtitleScaleAsync(double scale, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitlePositionAsync(int position, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAbLoopAsync(TimeSpan? pointA, TimeSpan? pointB, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task StepFrameAsync(bool forward, CancellationToken cancellationToken = default)
        {
            FrameSteps.Add(forward);
            State = PlaybackState.Paused;
            return Task.CompletedTask;
        }

        public Task SetVideoTransformAsync(VideoTransformState transform, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SelectSecondarySubtitleTrackAsync(int? trackId, CancellationToken cancellationToken = default)
        {
            LastSecondarySubtitleId = trackId;
            return Task.CompletedTask;
        }

        public Task SetSubtitleVisibilityAsync(bool isVisible, CancellationToken cancellationToken = default)
        {
            IsSubtitleVisible = isVisible;
            LastSubtitleVisibility = isVisible;
            SubtitleVisibilityChanged?.Invoke(this, isVisible);
            return Task.CompletedTask;
        }

        public Task SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAudioDelayAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetSubtitleMarginYAsync(int marginY, CancellationToken cancellationToken = default)
        {
            LastSubtitleMarginY = marginY;
            return Task.CompletedTask;
        }

        public Task ApplySettingsAsync(AppSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public PlaybackStatsSnapshot? GetPlaybackStats() => null;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
