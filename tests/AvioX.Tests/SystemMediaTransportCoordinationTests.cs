using AvioX.App.Services;
using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Core.Storage;
using Xunit;

namespace AvioX.Tests;

public sealed class SystemMediaTransportCoordinationTests : IDisposable
{
    private readonly string _tempDir;

    public SystemMediaTransportCoordinationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AvioX_SmtcTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void TransportStateMapsPlaybackStatusesCleanTitleAndNavigationFlags()
    {
        LocalFileSource localSource = new(Path.Combine(_tempDir, "Dune.Part.Two.2160p.mkv"));

        // Idle -> Inactive
        SystemMediaTransportState idle = SystemMediaTransportState.FromPlayback(
            PlaybackState.Idle, null, localSource, hasNextTrack: true, hasPreviousTrack: true);
        Assert.Equal(SystemMediaTransportState.Inactive, idle);

        // Playing with filename-only title -> strips .mkv extension cleanly
        SystemMediaTransportState playing = SystemMediaTransportState.FromPlayback(
            PlaybackState.Playing, localSource.DisplayName, localSource, hasNextTrack: true, hasPreviousTrack: false);
        Assert.True(playing.IsActive);
        Assert.Equal("Dune.Part.Two.2160p", playing.Title);
        Assert.Equal(SystemMediaPlaybackStatus.Playing, playing.Status);
        Assert.True(playing.IsPlaying);
        Assert.True(playing.CanPlay);
        Assert.True(playing.CanPause);
        Assert.True(playing.CanNext);
        Assert.False(playing.CanPrevious);

        // Paused with embedded container media-title -> preserves media title
        SystemMediaTransportState paused = SystemMediaTransportState.FromPlayback(
            PlaybackState.Paused, "Dune: Part Two", localSource, hasNextTrack: false, hasPreviousTrack: true);
        Assert.Equal("Dune: Part Two", paused.Title);
        Assert.Equal(SystemMediaPlaybackStatus.Paused, paused.Status);
        Assert.False(paused.IsPlaying);
        Assert.True(paused.CanPlay);
        Assert.True(paused.CanPause);
        Assert.False(paused.CanNext);
        Assert.True(paused.CanPrevious);

        // Ended -> Stopped, CanPlay=true, CanPause=false
        SystemMediaTransportState ended = SystemMediaTransportState.FromPlayback(
            PlaybackState.Ended, null, localSource, hasNextTrack: false, hasPreviousTrack: false);
        Assert.Equal(SystemMediaPlaybackStatus.Stopped, ended.Status);
        Assert.True(ended.CanPlay);
        Assert.False(ended.CanPause);
    }

    [Fact]
    public async Task ViewModelRoutesExplicitSmtcAndTaskbarCommandsWithoutAccidentalToggles()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string video1 = Path.Combine(_tempDir, "01-intro.mkv");
        string video2 = Path.Combine(_tempDir, "02-main.mkv");
        await File.WriteAllBytesAsync(video1, [0x01], ct);
        await File.WriteAllBytesAsync(video2, [0x02], ct);

        InMemorySettingsStore settingsStore = new(AppSettings.Default with { AutoLoadFolderToPlaylist = false });
        RecordingMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        using JsonPlaybackResumeStore resumeStore = new(Path.Combine(_tempDir, "resume.json"));

        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);

        List<SystemMediaTransportState> emittedStates = [];
        vm.TransportStateChanged += (_, state) => emittedStates.Add(state);

        await vm.OpenVideoListAsync([video1, video2]);
        vm.PlaybackState = PlaybackState.Playing;
        vm.HasNextTrack = true;
        vm.HasPreviousTrack = false;

        // Play while already playing is a safe no-op (does not pause)
        await vm.HandleSystemMediaCommandAsync(SystemMediaCommand.Play);
        Assert.Equal(0, engine.PlayCalls);
        Assert.Equal(0, engine.PauseCalls);

        // Pause while playing pauses once; Pause again while paused is a safe no-op
        await vm.HandleSystemMediaCommandAsync(SystemMediaCommand.Pause);
        Assert.Equal(1, engine.PauseCalls);
        vm.PlaybackState = PlaybackState.Paused;

        await vm.HandleSystemMediaCommandAsync(SystemMediaCommand.Pause);
        Assert.Equal(1, engine.PauseCalls);

        // Play while paused resumes playback
        await vm.HandleSystemMediaCommandAsync(SystemMediaCommand.Play);
        Assert.Equal(1, engine.PlayCalls);

        // Ended + Play restarts from 0:00 and plays
        vm.PlaybackState = PlaybackState.Ended;
        await vm.HandleSystemMediaCommandAsync(SystemMediaCommand.Play);
        Assert.Equal(TimeSpan.Zero, engine.LastSeekTarget);
        Assert.Equal(2, engine.PlayCalls);

        // Next navigates to track 2; Previous navigates back to track 1
        await vm.HandleSystemMediaCommandAsync(SystemMediaCommand.Next);
        Assert.Equal(new LocalFileSource(video2).SourceKey, engine.CurrentSource?.SourceKey);

        vm.HasPreviousTrack = true;
        await vm.HandleSystemMediaCommandAsync(SystemMediaCommand.Previous);
        Assert.Equal(new LocalFileSource(video1).SourceKey, engine.CurrentSource?.SourceKey);

        Assert.NotEmpty(emittedStates);
        SystemMediaTransportState snapshot = vm.BuildTransportState();
        Assert.True(snapshot.IsActive);
        Assert.Equal("01-intro", snapshot.Title);
    }

    [Fact]
    public void Win32ThumbButtonStructMatchesSdkPack8Layout()
    {
        int expectedSize = Environment.Is64BitProcess ? 552 : 540;
        Assert.Equal(expectedSize, WindowsTaskbarToolbarService.ThumbButtonStructSize);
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
        public TimeSpan Position => TimeSpan.Zero;
        public TimeSpan Duration => TimeSpan.FromMinutes(10);
        public double Volume => 100.0;
        public bool IsMuted => false;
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

        public int PlayCalls { get; private set; }
        public int PauseCalls { get; private set; }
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

        public Task LoadAsync(IMediaSource source, TimeSpan? startPosition = null, CancellationToken cancellationToken = default)
        {
            CurrentSource = source;
            State = PlaybackState.Playing;
            return Task.CompletedTask;
        }

        public Task PlayAsync(CancellationToken cancellationToken = default)
        {
            PlayCalls++;
            State = PlaybackState.Playing;
            return Task.CompletedTask;
        }

        public Task PauseAsync(CancellationToken cancellationToken = default)
        {
            PauseCalls++;
            State = PlaybackState.Paused;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            State = PlaybackState.Idle;
            CurrentSource = null;
            return Task.CompletedTask;
        }

        public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
        {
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
