using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Controllers;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Core.Storage;
using Xunit;

namespace AvioX.Tests;

public sealed class ResumePromptAndMigrationTests : IDisposable
{
    private readonly string _tempDir;

    public ResumePromptAndMigrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AvioX_ResumePrompt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData(ResumePlaybackMode.Off)]
    [InlineData(ResumePlaybackMode.Ask)]
    [InlineData(ResumePlaybackMode.Auto)]
    public async Task JsonSettingsStoreRoundTripsAllResumePlaybackModes(ResumePlaybackMode mode)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string path = Path.Combine(_tempDir, $"resume-{mode}.json");
        using JsonSettingsStore store = new(path);

        await store.SaveAsync(AppSettings.Default with { ResumePlayback = mode }, ct);

        string json = await File.ReadAllTextAsync(path, ct);
        Assert.Contains($"\"ResumePlayback\": \"{mode}\"", json, StringComparison.Ordinal);

        using JsonSettingsStore reload = new(path);
        AppSettings loadedAsync = await reload.LoadAsync(ct);
        AppSettings loadedSync = reload.LoadSync();

        Assert.Equal(mode, loadedAsync.ResumePlayback);
        Assert.Equal(mode, loadedSync.ResumePlayback);
    }

    [Theory]
    [InlineData("{ \"ResumePlayback\": false }", ResumePlaybackMode.Off)]
    [InlineData("{ \"ResumePlayback\": true }", ResumePlaybackMode.Ask)]
    [InlineData("{ \"AutoResumeEnabled\": false }", ResumePlaybackMode.Off)]
    [InlineData("{ \"AutoResumeEnabled\": true }", ResumePlaybackMode.Ask)]
    [InlineData("{ \"ResumePlayback\": \"off\" }", ResumePlaybackMode.Off)]
    [InlineData("{ \"ResumePlayback\": \"ask\" }", ResumePlaybackMode.Ask)]
    [InlineData("{ \"ResumePlayback\": \"AUTO\" }", ResumePlaybackMode.Auto)]
    [InlineData("{ \"ResumePlayback\": \"UnknownValue\" }", ResumePlaybackMode.Ask)]
    [InlineData("{ \"AutoResumeEnabled\": false, \"ResumePlayback\": \"Auto\" }", ResumePlaybackMode.Auto)]
    [InlineData("{ \"AutoResumeEnabled\": true, \"ResumePlayback\": \"Off\" }", ResumePlaybackMode.Off)]
    public async Task JsonSettingsStoreMigratesLegacyBooleansAndCaseInsensitiveStrings(
        string json,
        ResumePlaybackMode expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string path = Path.Combine(_tempDir, $"migrate-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, json, ct);

        using JsonSettingsStore store = new(path);
        AppSettings loadedAsync = await store.LoadAsync(ct);
        AppSettings loadedSync = store.LoadSync();

        Assert.Equal(expected, loadedAsync.ResumePlayback);
        Assert.Equal(expected, loadedSync.ResumePlayback);
    }

    [Fact]
    public void ControllerHandlesOffAskAutoAndIneligiblePositions()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero));
        ResumePromptController controller = new(clock);

        TimeSpan duration = TimeSpan.FromMinutes(30);
        TimeSpan saved = TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(12);

        // Off -> start from beginning, no prompt
        ResumeLoadDecision offDecision = controller.EvaluateOnMediaLoad(ResumePlaybackMode.Off, saved, duration);
        Assert.Equal(ResumeLoadAction.StartFromBeginning, offDecision.Action);
        Assert.Null(offDecision.TargetPosition);
        Assert.False(controller.IsVisible);

        // Auto -> auto-seek, no prompt
        ResumeLoadDecision autoDecision = controller.EvaluateOnMediaLoad(ResumePlaybackMode.Auto, saved, duration);
        Assert.Equal(ResumeLoadAction.AutoSeek, autoDecision.Action);
        Assert.Equal(saved, autoDecision.TargetPosition);
        Assert.False(controller.IsVisible);

        // Ask -> prompt visible, formatted MM:SS
        ResumeLoadDecision askDecision = controller.EvaluateOnMediaLoad(ResumePlaybackMode.Ask, saved, duration);
        Assert.Equal(ResumeLoadAction.PromptUser, askDecision.Action);
        Assert.Equal(saved, askDecision.TargetPosition);
        Assert.True(controller.IsVisible);
        Assert.Equal("05:12", controller.FormattedTargetTime);
        Assert.Equal("Resume from 05:12?", controller.PromptMessage);

        // Ask with >= 1 hour -> H:MM:SS
        TimeSpan longSaved = new(1, 7, 9);
        controller.EvaluateOnMediaLoad(ResumePlaybackMode.Ask, longSaved, TimeSpan.FromHours(2));
        Assert.Equal("1:07:09", controller.FormattedTargetTime);
        Assert.Equal("Resume from 1:07:09?", controller.PromptMessage);

        // Ineligible (< 5s or >= 95%) -> StartFromBeginning & hides previous prompt
        ResumeLoadDecision tooShort = controller.EvaluateOnMediaLoad(ResumePlaybackMode.Ask, TimeSpan.FromSeconds(3), duration);
        Assert.Equal(ResumeLoadAction.StartFromBeginning, tooShort.Action);
        Assert.False(controller.IsVisible);
    }

    [Fact]
    public void ControllerAutoHidesAfterSevenSecondsAndPausesTimerWhileHovered()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero));
        ResumePromptController controller = new(clock);

        controller.EvaluateOnMediaLoad(ResumePlaybackMode.Ask, TimeSpan.FromSeconds(90), TimeSpan.FromMinutes(20));
        Assert.True(controller.IsVisible);

        // Advance 3s -> still visible (4s left)
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.False(controller.Tick());
        Assert.True(controller.IsVisible);
        Assert.Equal(TimeSpan.FromSeconds(4), controller.RemainingDuration);

        // Hover pauses timer even across 15s elapsed
        controller.SetPointerHovered(true);
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.False(controller.Tick());
        Assert.True(controller.IsVisible);
        Assert.Equal(TimeSpan.FromSeconds(4), controller.RemainingDuration);

        // Leave hover resumes remaining 4s
        controller.SetPointerHovered(false);
        clock.Advance(TimeSpan.FromSeconds(3.5));
        Assert.False(controller.Tick());
        Assert.True(controller.IsVisible);

        clock.Advance(TimeSpan.FromSeconds(0.5));
        Assert.True(controller.Tick());
        Assert.False(controller.IsVisible);
    }

    [Fact]
    public void ControllerDismissesImmediatelyOnAcceptManualSeekOrMediaSwitch()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero));
        ResumePromptController controller = new(clock);

        TimeSpan saved = TimeSpan.FromSeconds(180);
        controller.EvaluateOnMediaLoad(ResumePlaybackMode.Ask, saved, TimeSpan.FromMinutes(20));
        TimeSpan? accepted = controller.AcceptResume();
        Assert.Equal(saved, accepted);
        Assert.False(controller.IsVisible);
        Assert.Null(controller.AcceptResume());

        controller.EvaluateOnMediaLoad(ResumePlaybackMode.Ask, saved, TimeSpan.FromMinutes(20));
        controller.NotifyManualSeek();
        Assert.False(controller.IsVisible);

        controller.EvaluateOnMediaLoad(ResumePlaybackMode.Ask, saved, TimeSpan.FromMinutes(20));
        controller.NotifyMediaChanged();
        Assert.False(controller.IsVisible);
    }

    [Fact]
    public async Task ViewModelStartsAtZeroAndShowsPromptInAskModeThenSeeksOnAcceptOrDismissesOnManualSeek()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string videoPath = Path.Combine(_tempDir, "episode01.mkv");
        await File.WriteAllBytesAsync(videoPath, [0x01], ct);

        string resumePath = Path.Combine(_tempDir, "resume.json");
        using JsonPlaybackResumeStore resumeStore = new(resumePath);
        LocalFileSource source = new(videoPath);
        await resumeStore.SaveAsync(
            new ResumeEntry(source.SourceKey, TimeSpan.FromSeconds(245), TimeSpan.FromMinutes(30), DateTimeOffset.UtcNow),
            ct);

        InMemorySettingsStore settingsStore = new(AppSettings.Default with
        {
            ResumePlayback = ResumePlaybackMode.Ask,
            AutoLoadFolderToPlaylist = false
        });
        RecordingMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore, timeProvider: clock);

        await vm.OpenSingleVideoAsync(videoPath);
        vm.PlaybackState = PlaybackState.Playing;
        vm.DurationSeconds = 1800;

        // Ask mode: playback starts from 0:00 (null startPosition) and shows prompt
        Assert.Null(engine.LastStartPosition);
        Assert.True(vm.IsResumePromptVisible);
        Assert.Equal("Resume from 04:05?", vm.ResumePromptMessage);

        // Clicking Resume seeks to 04:05 and dismisses the pill
        await vm.AcceptResumePromptAsync();
        Assert.Equal(TimeSpan.FromSeconds(245), engine.LastSeekTarget);
        Assert.False(vm.IsResumePromptVisible);

        // Reopen and manually seek -> dismisses prompt immediately
        await vm.OpenSingleVideoAsync(videoPath);
        Assert.True(vm.IsResumePromptVisible);
        await vm.SeekToSecondsAsync(60);
        Assert.False(vm.IsResumePromptVisible);

        // Restore saved 04:05 entry, then switch to Auto mode -> passes startPosition directly without showing prompt
        await resumeStore.SaveAsync(
            new ResumeEntry(source.SourceKey, TimeSpan.FromSeconds(245), TimeSpan.FromMinutes(30), DateTimeOffset.UtcNow),
            ct);
        engine.ResetPosition(TimeSpan.FromSeconds(245));
        await settingsStore.SaveAsync(settingsStore.Current with { ResumePlayback = ResumePlaybackMode.Auto }, ct);
        await vm.OpenSingleVideoAsync(videoPath);
        Assert.Equal(TimeSpan.FromSeconds(245), engine.LastStartPosition);
        Assert.False(vm.IsResumePromptVisible);

        // Switch to Off mode -> starts from 0:00 without showing prompt
        await settingsStore.SaveAsync(settingsStore.Current with { ResumePlayback = ResumePlaybackMode.Off }, ct);
        await vm.OpenSingleVideoAsync(videoPath);
        Assert.Null(engine.LastStartPosition);
        Assert.False(vm.IsResumePromptVisible);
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

    private sealed class FakeTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = startUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow += delta;
    }

    private sealed class EmptyDirectoryScanner : IMediaDirectoryScanner
    {
        public IReadOnlyList<string> GetSiblingVideoFiles(string filePath) => [filePath];
    }

    private sealed class InMemorySettingsStore(AppSettings initial) : ISettingsStore
    {
        public AppSettings Current { get; private set; } = initial.Normalize();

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

    private sealed class RecordingMediaEngine : IMediaEngine
    {
        public PlaybackState State { get; private set; } = PlaybackState.Idle;
        public IMediaSource? CurrentSource { get; private set; }
        public TimeSpan Position { get; private set; } = TimeSpan.Zero;
        public TimeSpan Duration => TimeSpan.FromMinutes(30);
        public double Volume => 100.0;
        public bool IsMuted => false;
        public double Speed => 1.0;
        public (int Width, int Height) VideoSize => (1920, 1080);
        public int VideoWidth => 1920;
        public int VideoHeight => 1080;
        public bool IsHdrContent => false;
        public string? MediaTitle => CurrentSource?.DisplayName;
        public bool IsHardwareDecodingActive => true;
        public string? EngineVersion => "0.42.0";
        public bool IsSubtitleVisible => true;
        public IReadOnlyList<MediaTrack> Tracks => Array.Empty<MediaTrack>();
        public IReadOnlyList<ChapterInfo> Chapters => Array.Empty<ChapterInfo>();

        public TimeSpan? LastStartPosition { get; private set; }
        public TimeSpan? LastSeekTarget { get; private set; }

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

        public void ResetPosition(TimeSpan position) => Position = position;

        public Task LoadAsync(IMediaSource source, TimeSpan? startPosition = null, CancellationToken cancellationToken = default)
        {
            CurrentSource = source;
            LastStartPosition = startPosition;
            Position = startPosition ?? TimeSpan.Zero;
            State = PlaybackState.Playing;
            return Task.CompletedTask;
        }

        public Task PlayAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PauseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
        {
            Position = position;
            LastSeekTarget = position;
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
        public PlaybackStatsSnapshot? GetPlaybackStats() => null;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
