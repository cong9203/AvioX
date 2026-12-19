namespace AvioX.Core.Models;

public sealed record ResumeEntry(
    string SourceKey,
    TimeSpan Position,
    TimeSpan Duration,
    DateTimeOffset UpdatedAtUtc);
