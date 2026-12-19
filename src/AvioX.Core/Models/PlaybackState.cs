namespace AvioX.Core.Models;

public enum PlaybackState
{
    Idle = 0,
    Loading = 1,
    Playing = 2,
    Paused = 3,
    Buffering = 4,
    Ended = 5,
    Error = 6
}
