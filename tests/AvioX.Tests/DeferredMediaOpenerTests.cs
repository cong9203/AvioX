using AvioX.App.Services;
using Xunit;

namespace AvioX.Tests;

public sealed class DeferredMediaOpenerTests
{
    [Fact]
    public void StartupPathsWaitUntilRenderHostIsInitializedBeforeDispatching()
    {
        bool renderHostInitialized = false;
        List<IReadOnlyList<string>> dispatched = [];

        DeferredMediaOpener opener = new(
            () => renderHostInitialized,
            paths => dispatched.Add(paths));

        opener.EnqueueOrOpen([@"C:\Videos\explorer-launch.mkv"]);

        // Must NOT invoke LoadAsync/OpenPathsAsync before OnOpenGlInit completes.
        Assert.Empty(dispatched);
        Assert.True(opener.HasPendingPaths);

        // Simulate MpvVideoView.OnOpenGlInit -> MpvMediaEngine.Initialize completing.
        renderHostInitialized = true;
        opener.MarkReady();

        IReadOnlyList<string> opened = Assert.Single(dispatched);
        Assert.Equal([@"C:\Videos\explorer-launch.mkv"], opened);
        Assert.False(opener.HasPendingPaths);

        // Subsequent MarkReady calls are idempotent and do not re-open the startup file.
        opener.MarkReady();
        Assert.Single(dispatched);
    }

    [Fact]
    public void AlreadyInitializedRenderHostDispatchesImmediatelyWithoutQueueing()
    {
        List<IReadOnlyList<string>> dispatched = [];

        DeferredMediaOpener opener = new(
            () => true,
            paths => dispatched.Add(paths));

        opener.EnqueueOrOpen([@"C:\Videos\second-instance.mp4"]);

        IReadOnlyList<string> opened = Assert.Single(dispatched);
        Assert.Equal([@"C:\Videos\second-instance.mp4"], opened);
        Assert.False(opener.HasPendingPaths);
    }

    [Fact]
    public void EarlyIpcPathsBeforeGlInitReplacePendingStartupAndDispatchOnceReady()
    {
        bool renderHostInitialized = false;
        List<IReadOnlyList<string>> dispatched = [];

        DeferredMediaOpener opener = new(
            () => renderHostInitialized,
            paths => dispatched.Add(paths));

        opener.EnqueueOrOpen([@"C:\Videos\first.mkv"]);
        opener.EnqueueOrOpen([@"C:\Videos\second.mkv"]);
        Assert.Empty(dispatched);

        renderHostInitialized = true;
        opener.MarkReady();

        IReadOnlyList<string> opened = Assert.Single(dispatched);
        Assert.Equal([@"C:\Videos\second.mkv"], opened);
    }
}
