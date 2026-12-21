using AvioX.Core.Controllers;
using AvioX.Core.Models;
using Xunit;

namespace AvioX.Tests;

public sealed class ChapterNavigatorTests
{
    private static readonly IReadOnlyList<ChapterInfo> SampleChapters =
    [
        new(0, "Opening", TimeSpan.FromSeconds(0)),
        new(1, "Act I", TimeSpan.FromSeconds(60)),
        new(2, "Act II", TimeSpan.FromSeconds(180)),
        new(3, "Ending", TimeSpan.FromSeconds(300))
    ];

    [Fact]
    public void ReturnsNullWhenChapterListIsEmpty()
    {
        IReadOnlyList<ChapterInfo> empty = Array.Empty<ChapterInfo>();
        Assert.Null(ChapterNavigator.GetPreviousChapter(empty, TimeSpan.FromSeconds(30)));
        Assert.Null(ChapterNavigator.GetNextChapter(empty, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void GetPreviousChapterHandlesStartToleranceAndChapterBoundary()
    {
        // Before / on first chapter stays at chapter 0
        ChapterInfo? atStart = ChapterNavigator.GetPreviousChapter(SampleChapters, TimeSpan.FromSeconds(0));
        Assert.Equal(0, atStart?.Index);

        // Near start of chapter 2 (within 1.5s tolerance) jumps back to chapter 1
        ChapterInfo? justPastAct2 = ChapterNavigator.GetPreviousChapter(SampleChapters, TimeSpan.FromSeconds(181.0));
        Assert.Equal(1, justPastAct2?.Index);

        // Well into chapter 2 restarts chapter 2
        ChapterInfo? midAct2 = ChapterNavigator.GetPreviousChapter(SampleChapters, TimeSpan.FromSeconds(210.0));
        Assert.Equal(2, midAct2?.Index);
    }

    [Fact]
    public void GetNextChapterReturnsNextOrNullPastLastChapter()
    {
        ChapterInfo? fromStart = ChapterNavigator.GetNextChapter(SampleChapters, TimeSpan.FromSeconds(0));
        Assert.Equal(1, fromStart?.Index);

        ChapterInfo? fromAct1 = ChapterNavigator.GetNextChapter(SampleChapters, TimeSpan.FromSeconds(60));
        Assert.Equal(2, fromAct1?.Index);

        ChapterInfo? fromLast = ChapterNavigator.GetNextChapter(SampleChapters, TimeSpan.FromSeconds(300));
        Assert.Null(fromLast);

        ChapterInfo? pastLast = ChapterNavigator.GetNextChapter(SampleChapters, TimeSpan.FromSeconds(450));
        Assert.Null(pastLast);
    }
}
