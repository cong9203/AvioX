using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Core.Storage;
using Xunit;

namespace AvioX.Tests;

public sealed class VolumeBoostAndSubtitlePersistenceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _resumePath;

    public VolumeBoostAndSubtitlePersistenceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AvioX_VmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _resumePath = Path.Combine(_tempDir, "resume.json");
    }

    [Fact]
    public async Task DisablingVolumeBoostClampsCurrentVolumeToOneHundredPercentImmediately()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        InMemorySettingsStore settingsStore = new(AppSettings.Default with { VolumeBoostEnabled = true });
        RecordingMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        using JsonPlaybackResumeStore resumeStore = new(_resumePath);
        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);

        Assert.True(vm.VolumeBoostEnabled);
        Assert.Equal(150.0, vm.MaxVolume);

        await vm.SetVolumeAsync(135.0);
        Assert.Equal(135.0, vm.Volume);
        Assert.Equal(135.0, engine.LastSetVolume);

        await vm.SetVolumeBoostAsync(false);

        Assert.False(vm.VolumeBoostEnabled);
        Assert.Equal(100.0, vm.MaxVolume);
        Assert.Equal(100.0, vm.Volume);
        Assert.Equal(100.0, engine.LastSetVolume);
        Assert.False(settingsStore.Current.VolumeBoostEnabled);

        _ = ct;
    }

    [Fact]
    public async Task PerVideoSubtitleScaleAndPositionPersistRestoreAndResetPerVideo()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string videoA = Path.Combine(_tempDir, "video-a.mkv");
        string videoB = Path.Combine(_tempDir, "video-b.mkv");
        await File.WriteAllBytesAsync(videoA, [0x01], ct);
        await File.WriteAllBytesAsync(videoB, [0x02], ct);

        InMemorySettingsStore settingsStore = new(AppSettings.Default with { AutoLoadFolderToPlaylist = false });
        RecordingMediaEngine engine = new();
        PlaylistController playlist = new(new EmptyDirectoryScanner());
        using JsonPlaybackResumeStore resumeStore = new(_resumePath);
        using MainWindowViewModel vm = new(settingsStore, engine, playlist, resumeStore);

        // Open Video A -> defaults (100%, pos 100)
        await vm.OpenSingleVideoAsync(videoA);
        engine.EmitState(PlaybackState.Playing);
        vm.PlaybackState = PlaybackState.Playing;

        Assert.Equal(100, vm.ActiveSubtitleScalePercent);
        Assert.Equal(100, vm.ActiveSubtitlePosition);
        Assert.False(vm.HasPerVideoSubtitleOverride);

        // Adjust Font Size (+15%) and Vertical Position (-8 => moved up to 92%)
        await vm.StepActiveSubtitleScaleAsync(15);
        await vm.StepActiveSubtitlePositionAsync(-8);

        Assert.Equal(115, vm.ActiveSubtitleScalePercent);
        Assert.Equal(92, vm.ActiveSubtitlePosition);
        Assert.True(vm.HasPerVideoSubtitleOverride);
        Assert.Equal(1.15, engine.LastSubtitleScale!.Value, precision: 3);
        Assert.Equal(92, engine.LastSubtitlePosition);

        // Open Video B (no saved overrides) -> resets to defaults (100%, pos 100)
        await vm.OpenSingleVideoAsync(videoB);
        Assert.Equal(100, vm.ActiveSubtitleScalePercent);
        Assert.Equal(100, vm.ActiveSubtitlePosition);
        Assert.False(vm.HasPerVideoSubtitleOverride);
        Assert.Equal(1.0, engine.LastSubtitleScale!.Value, precision: 3);
        Assert.Equal(100, engine.LastSubtitlePosition);

        // Reopen Video A -> restores saved overrides (115%, pos 92)
        await vm.OpenSingleVideoAsync(videoA);
        Assert.Equal(115, vm.ActiveSubtitleScalePercent);
        Assert.Equal(92, vm.ActiveSubtitlePosition);
        Assert.True(vm.HasPerVideoSubtitleOverride);
        Assert.Equal(1.15, engine.LastSubtitleScale!.Value, precision: 3);
        Assert.Equal(92, engine.LastSubtitlePosition);

        // Reset Video A -> restores defaults and clears persisted override
        await vm.ResetActiveSubtitleAppearanceAsync();
        Assert.Equal(100, vm.ActiveSubtitleScalePercent);
        Assert.Equal(100, vm.ActiveSubtitlePosition);
        Assert.False(vm.HasPerVideoSubtitleOverride);
        Assert.Equal(1.0, engine.LastSubtitleScale!.Value, precision: 3);
        Assert.Equal(100, engine.LastSubtitlePosition);

        ResumeEntry? afterReset = await resumeStore.GetAsync(videoA, ct);
        Assert.True(afterReset is null || !afterReset.HasSubtitleOverride);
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
            // Best-effort temp cleanup.
        }
    }

    private sealed class EmptyDirectoryScanner : IMediaDirectoryScanner
    {
        public IReadOnlyList<string> GetSiblingVideoFiles(string filePath) => [filePath];
    }

    private sealed class InMemorySettingsStore : ISettingsStore
    {
        public InMemorySettingsStore(AppSettings? initial = null)
        {
            Current = (initial ?? AppSettings.Default).Normalize();
        }

        public AppSettings Current { get; private set; }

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
        public TimeSpan Position => TimeSpan.FromSeconds(120);
        public TimeSpan Duration => TimeSpan.FromSeconds(1200);
        public double Volume { get; private set; } = 100.0;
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

        public double? LastSetVolume { get; private set; }
        public double? LastSubtitleScale { get; private set; }
        public int? LastSubtitlePosition { get; private set; }

        public event EventHandler<PlaybackState>? StateChanged;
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

        public void EmitState(PlaybackState state)
        {
            State = state;
            StateChanged?.Invoke(this, state);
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
        public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetVolumeAsync(double volumePercent, CancellationToken cancellationToken = default)
        {
            Volume = volumePercent;
            LastSetVolume = volumePercent;
            return Task.CompletedTask;
        }

        public Task SetMutedAsync(bool isMuted, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSpeedAsync(double speed, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SelectTrackAsync(TrackType trackType, int? trackId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddExternalSubtitleAsync(string filePath, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetSubtitleScaleAsync(double scale, CancellationToken cancellationToken = default)
        {
            LastSubtitleScale = scale;
            return Task.CompletedTask;
        }

        public Task SetSubtitlePositionAsync(int position, CancellationToken cancellationToken = default)
        {
            LastSubtitlePosition = position;
            return Task.CompletedTask;
        }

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
