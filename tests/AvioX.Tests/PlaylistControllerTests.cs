using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using Xunit;

namespace AvioX.Tests;

public sealed class PlaylistControllerTests
{
    [Fact]
    public void LoadFromFileAutoScansAndSortsSiblingsNaturally()
    {
        FakeDirectoryScanner scanner = new(
        [
            @"C:\Videos\Ep 10.mkv",
            @"C:\Videos\Ep 2.mkv",
            @"C:\Videos\Ep 1.mkv"
        ]);
        PlaylistController controller = new(scanner);

        PlaylistItem? active = controller.LoadFromFile(@"C:\Videos\Ep 2.mkv", autoLoadFolder: true);

        Assert.NotNull(active);
        Assert.Equal("Ep 2.mkv", active.DisplayName);
        Assert.Equal(1, controller.CurrentIndex);
        Assert.Equal(3, controller.Items.Count);
        Assert.Equal(["Ep 1.mkv", "Ep 2.mkv", "Ep 10.mkv"], controller.Items.Select(i => i.DisplayName).ToArray());
    }

    [Fact]
    public void MoveNextAndPreviousRespectRepeatModes()
    {
        PlaylistController controller = new();
        controller.SetItems(
        [
            new LocalFileSource(@"C:\Videos\a.mkv"),
            new LocalFileSource(@"C:\Videos\b.mkv"),
            new LocalFileSource(@"C:\Videos\c.mkv")
        ]);

        // RepeatMode.Off
        Assert.Equal("b.mkv", controller.MoveNext()?.DisplayName);
        Assert.Equal("c.mkv", controller.MoveNext()?.DisplayName);
        Assert.Null(controller.MoveNext(isAutoAdvance: true));
        Assert.Equal("b.mkv", controller.MovePrevious()?.DisplayName);

        // RepeatMode.RepeatAll
        controller.CycleRepeatMode();
        Assert.Equal(RepeatMode.RepeatAll, controller.RepeatMode);
        Assert.Equal("c.mkv", controller.MoveNext()?.DisplayName);
        Assert.Equal("a.mkv", controller.MoveNext(isAutoAdvance: true)?.DisplayName);
        Assert.Equal("c.mkv", controller.MovePrevious()?.DisplayName);

        // RepeatMode.RepeatOne
        controller.CycleRepeatMode();
        Assert.Equal(RepeatMode.RepeatOne, controller.RepeatMode);
        Assert.Equal("c.mkv", controller.MoveNext(isAutoAdvance: true)?.DisplayName);
        Assert.Equal(2, controller.CurrentIndex);
    }

    [Fact]
    public void ToggleShuffleVisitsEveryTrackWithoutRepeatsStartingFromActive()
    {
        PlaylistController controller = new(random: new Random(42));
        controller.SetItems(
        [
            new LocalFileSource(@"C:\Videos\1.mkv"),
            new LocalFileSource(@"C:\Videos\2.mkv"),
            new LocalFileSource(@"C:\Videos\3.mkv"),
            new LocalFileSource(@"C:\Videos\4.mkv"),
            new LocalFileSource(@"C:\Videos\5.mkv")
        ], activeIndex: 2);

        controller.ToggleShuffle();
        Assert.True(controller.IsShuffleEnabled);

        List<string> visited = [controller.CurrentItem!.DisplayName];
        while (controller.MoveNext(isAutoAdvance: true) is { } next)
        {
            visited.Add(next.DisplayName);
        }

        Assert.Equal(5, visited.Count);
        Assert.Equal("3.mkv", visited[0]);
        Assert.Equal(5, visited.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void RemoveAtAdjustsCurrentIndexForBeforeActiveAndActiveItems()
    {
        PlaylistController controller = new();
        controller.SetItems(
        [
            new LocalFileSource(@"C:\Videos\1.mkv"),
            new LocalFileSource(@"C:\Videos\2.mkv"),
            new LocalFileSource(@"C:\Videos\3.mkv")
        ], activeIndex: 1);

        // Remove item before active -> active index shifts from 1 to 0, same item stays active.
        controller.RemoveAt(0);
        Assert.Equal(0, controller.CurrentIndex);
        Assert.Equal("2.mkv", controller.CurrentItem?.DisplayName);

        // Remove active item -> next item becomes active.
        controller.RemoveAt(0);
        Assert.Equal(0, controller.CurrentIndex);
        Assert.Equal("3.mkv", controller.CurrentItem?.DisplayName);

        // Remove last remaining item -> CurrentIndex becomes -1.
        controller.RemoveAt(0);
        Assert.Equal(-1, controller.CurrentIndex);
        Assert.Null(controller.CurrentItem);
    }

    private sealed class FakeDirectoryScanner(IReadOnlyList<string> paths) : IMediaDirectoryScanner
    {
        public IReadOnlyList<string> GetSiblingVideoFiles(string filePath) => paths;
    }
}
