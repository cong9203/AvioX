namespace AvioX.Core.Models;

public sealed record ResumeEntry(
    string SourceKey,
    TimeSpan Position,
    TimeSpan Duration,
    DateTimeOffset UpdatedAtUtc,
    int? SubtitleScalePercent = null,
    int? SubtitlePosition = null)
{
    public bool HasSubtitleOverride => SubtitleScalePercent.HasValue || SubtitlePosition.HasValue;
}
