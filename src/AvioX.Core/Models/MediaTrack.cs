namespace AvioX.Core.Models;

public sealed record MediaTrack(
    int Id,
    TrackType Type,
    string? Title,
    string? Language,
    string? Codec,
    bool IsDefault,
    bool IsExternal,
    bool IsSelected,
    bool IsSecondarySelected = false);
