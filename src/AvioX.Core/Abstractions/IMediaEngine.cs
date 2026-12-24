using AvioX.Core.Models;

namespace AvioX.Core.Abstractions;

public interface IMediaEngine : IAsyncDisposable
{
    PlaybackState State { get; }
    IMediaSource? CurrentSource { get; }
    TimeSpan Position { get; }
    TimeSpan Duration { get; }
    double Volume { get; }
    bool IsMuted { get; }
    double Speed { get; }
    (int Width, int Height) VideoSize { get; }
    (int Width, int Height) VideoDisplaySize => VideoSize;
    int VideoWidth { get; }
    int VideoHeight { get; }
    bool IsHdrContent { get; }
    string? MediaTitle { get; }
    bool IsHardwareDecodingActive { get; }
    string? EngineVersion { get; }
    bool IsSubtitleVisible { get; }
    IReadOnlyList<MediaTrack> Tracks { get; }
    IReadOnlyList<ChapterInfo> Chapters { get; }

    event EventHandler<PlaybackState>? StateChanged;
    event EventHandler<TimeSpan>? PositionChanged;
    event EventHandler<TimeSpan>? DurationChanged;
    event EventHandler<double>? VolumeChanged;
    event EventHandler<bool>? MuteChanged;
    event EventHandler<double>? SpeedChanged;
    event EventHandler<IReadOnlyList<MediaTrack>>? TracksChanged;
    event EventHandler<IReadOnlyList<ChapterInfo>>? ChaptersChanged;
    event EventHandler<(int Width, int Height)>? VideoSizeChanged;
    event EventHandler? VideoInfoChanged;
    event EventHandler<string?>? MediaTitleChanged;
    event EventHandler<bool>? HardwareDecodingChanged;
    event EventHandler<bool>? SubtitleVisibilityChanged;
    event EventHandler<string>? PlaybackError;

    Task LoadAsync(IMediaSource source, TimeSpan? startPosition = null, CancellationToken cancellationToken = default);
    Task PlayAsync(CancellationToken cancellationToken = default);
    Task PauseAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default);
    Task SetVolumeAsync(double volumePercent, CancellationToken cancellationToken = default);
    Task SetMutedAsync(bool isMuted, CancellationToken cancellationToken = default);
    Task SetSpeedAsync(double speed, CancellationToken cancellationToken = default);
    Task SelectTrackAsync(TrackType trackType, int? trackId, CancellationToken cancellationToken = default);
    Task AddExternalSubtitleAsync(string filePath, CancellationToken cancellationToken = default);
    Task SetSubtitleScaleAsync(double scale, CancellationToken cancellationToken = default);
    Task SetSubtitlePositionAsync(int position, CancellationToken cancellationToken = default);
    Task SetAbLoopAsync(TimeSpan? pointA, TimeSpan? pointB, CancellationToken cancellationToken = default);
    Task StepFrameAsync(bool forward, CancellationToken cancellationToken = default);
    Task SetVideoTransformAsync(VideoTransformState transform, CancellationToken cancellationToken = default);
    Task SelectSecondarySubtitleTrackAsync(int? trackId, CancellationToken cancellationToken = default);
    Task SetSubtitleVisibilityAsync(bool isVisible, CancellationToken cancellationToken = default);
    Task SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken = default);
    Task SetAudioDelayAsync(double seconds, CancellationToken cancellationToken = default);
    Task SetSubtitleMarginYAsync(int marginY, CancellationToken cancellationToken = default);
    Task ApplySettingsAsync(AppSettings settings, CancellationToken cancellationToken = default);
    PlaybackStatsSnapshot? GetPlaybackStats();
}
