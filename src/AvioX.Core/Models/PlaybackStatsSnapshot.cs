namespace AvioX.Core.Models;

/// <summary>
/// On-demand playback diagnostics snapshot polled only while the Stats Overlay is visible.
/// </summary>
public sealed record PlaybackStatsSnapshot(
    string? VideoCodec,
    int VideoWidth,
    int VideoHeight,
    string? HardwareDecoder,
    bool IsHdr,
    string? VideoGamma,
    string? ToneMapping,
    bool HdrComputePeak,
    double? EstimatedFps,
    double? ContainerFps,
    long? DroppedFrames);
