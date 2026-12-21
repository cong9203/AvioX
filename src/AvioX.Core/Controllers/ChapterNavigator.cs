using AvioX.Core.Models;

namespace AvioX.Core.Controllers;

public static class ChapterNavigator
{
    public const double PreviousChapterRestartToleranceSeconds = 1.5;
    private const double BoundaryEpsilonSeconds = 0.05;

    public static ChapterInfo? GetPreviousChapter(
        IReadOnlyList<ChapterInfo> chapters,
        TimeSpan currentPosition)
    {
        if (chapters is null || chapters.Count == 0)
        {
            return null;
        }

        double currentSeconds = Math.Max(0.0, currentPosition.TotalSeconds);
        int currentIndex = FindCurrentChapterIndex(chapters, currentSeconds);

        if (currentIndex <= 0)
        {
            return chapters[0];
        }

        double currentStart = chapters[currentIndex].StartTime.TotalSeconds;
        if (currentSeconds - currentStart > PreviousChapterRestartToleranceSeconds)
        {
            return chapters[currentIndex];
        }

        return chapters[currentIndex - 1];
    }

    public static ChapterInfo? GetNextChapter(
        IReadOnlyList<ChapterInfo> chapters,
        TimeSpan currentPosition)
    {
        if (chapters is null || chapters.Count == 0)
        {
            return null;
        }

        double currentSeconds = Math.Max(0.0, currentPosition.TotalSeconds);
        for (int i = 0; i < chapters.Count; i++)
        {
            if (chapters[i].StartTime.TotalSeconds > currentSeconds + BoundaryEpsilonSeconds)
            {
                return chapters[i];
            }
        }

        return null;
    }

    private static int FindCurrentChapterIndex(IReadOnlyList<ChapterInfo> chapters, double positionSeconds)
    {
        int matchedIndex = -1;
        for (int i = 0; i < chapters.Count; i++)
        {
            if (chapters[i].StartTime.TotalSeconds <= positionSeconds + BoundaryEpsilonSeconds)
            {
                matchedIndex = i;
            }
            else
            {
                break;
            }
        }

        return matchedIndex;
    }
}
