namespace AvioX.Core.Models;

public sealed record ChapterInfo(
    int Index,
    string Title,
    TimeSpan StartTime,
    TimeSpan? EndTime = null);
