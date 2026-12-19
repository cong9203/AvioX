using AvioX.Core.Abstractions;

namespace AvioX.Core.Models;

public sealed record PlaylistItem(
    IMediaSource Source,
    string DisplayName,
    TimeSpan? Duration = null);
