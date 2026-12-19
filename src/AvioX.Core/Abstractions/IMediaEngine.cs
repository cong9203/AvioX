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
    IReadOnlyList<MediaTrack> Tracks { get; }
    IReadOnlyList<ChapterInfo> Chapters { get; }

    event EventHandler<PlaybackState>? StateChanged;
    event EventHandler<TimeSpan>? PositionChanged;
    event EventHandler<TimeSpan>? DurationChanged;

    Task LoadAsync(IMediaSource source, TimeSpan? startPosition = null, CancellationToken cancellationToken = default);
    Task PlayAsync(CancellationToken cancellationToken = default);
    Task PauseAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
    Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default);
    Task SetVolumeAsync(double volumePercent, CancellationToken cancellationToken = default);
    Task SetMutedAsync(bool isMuted, CancellationToken cancellationToken = default);
    Task SelectTrackAsync(TrackType trackType, int? trackId, CancellationToken cancellationToken = default);
}
