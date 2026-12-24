using AvioX.Core.Models;

namespace AvioX.Core.Abstractions;

public enum SystemMediaPlaybackStatus
{
    Closed = 0,
    Stopped = 1,
    Playing = 2,
    Paused = 3
}

public enum SystemMediaCommand
{
    Play = 0,
    Pause = 1,
    TogglePlayPause = 2,
    Stop = 3,
    Next = 4,
    Previous = 5
}

public sealed record SystemMediaTransportState(
    bool IsActive,
    string Title,
    SystemMediaPlaybackStatus Status,
    bool CanPlay,
    bool CanPause,
    bool CanNext,
    bool CanPrevious)
{
    public static SystemMediaTransportState Inactive { get; } = new(
        IsActive: false,
        Title: string.Empty,
        Status: SystemMediaPlaybackStatus.Closed,
        CanPlay: false,
        CanPause: false,
        CanNext: false,
        CanPrevious: false);

    public bool IsPlaying => Status == SystemMediaPlaybackStatus.Playing;

    public static SystemMediaTransportState FromPlayback(
        PlaybackState playbackState,
        string? mediaTitle,
        IMediaSource? source,
        bool hasNextTrack,
        bool hasPreviousTrack,
        bool isMpvMissing = false)
    {
        if (isMpvMissing || playbackState == PlaybackState.Idle || source is null)
        {
            return Inactive;
        }

        SystemMediaPlaybackStatus status = playbackState switch
        {
            PlaybackState.Playing or PlaybackState.Buffering => SystemMediaPlaybackStatus.Playing,
            PlaybackState.Paused => SystemMediaPlaybackStatus.Paused,
            PlaybackState.Ended => SystemMediaPlaybackStatus.Stopped,
            _ => SystemMediaPlaybackStatus.Closed
        };

        string cleanTitle = ResolveCleanTitle(mediaTitle, source);

        return new SystemMediaTransportState(
            IsActive: true,
            Title: cleanTitle,
            Status: status,
            CanPlay: true,
            CanPause: playbackState != PlaybackState.Ended,
            CanNext: hasNextTrack,
            CanPrevious: hasPreviousTrack);
    }

    public static string ResolveCleanTitle(string? mediaTitle, IMediaSource? source)
    {
        string trimmedTitle = (mediaTitle ?? string.Empty).Trim();

        if (source is LocalFileSource localFile)
        {
            if (!string.IsNullOrWhiteSpace(trimmedTitle) &&
                !string.Equals(trimmedTitle, localFile.DisplayName, StringComparison.OrdinalIgnoreCase))
            {
                return trimmedTitle;
            }

            string withoutExt = Path.GetFileNameWithoutExtension(localFile.FilePath);
            return string.IsNullOrWhiteSpace(withoutExt) ? localFile.DisplayName : withoutExt;
        }

        if (!string.IsNullOrWhiteSpace(trimmedTitle))
        {
            return trimmedTitle;
        }

        if (source is not null)
        {
            string withoutExt = Path.GetFileNameWithoutExtension(source.DisplayName);
            return string.IsNullOrWhiteSpace(withoutExt) ? source.DisplayName : withoutExt;
        }

        return string.Empty;
    }
}

public interface ISystemMediaTransportService : IDisposable
{
    event EventHandler<SystemMediaCommand>? CommandReceived;

    void Attach(nint windowHandle);
    void UpdateState(SystemMediaTransportState state);
    void Clear();
}
