using AvioX.App.Services;
using Xunit;

namespace AvioX.Tests;

public sealed class SingleInstanceIpcTests
{
    [Fact]
    public async Task LoopbackPipeForwardsArgumentsAndDisposesCleanly()
    {
        string testPipeName = $"AvioX.TestPipe.{Guid.NewGuid():N}";
        TaskCompletionSource<IReadOnlyList<string>> receivedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using SingleInstanceIpcService server = new(testPipeName);
        server.ArgumentsReceived += (_, args) => receivedTcs.TrySetResult(args);
        server.StartListening();

        string[] expectedPaths = [@"C:\Videos\demo.mkv", @"C:\Videos\demo.srt"];
        bool forwarded = await SingleInstanceIpcService.TryForwardToPrimaryAsync(
            expectedPaths,
            pipeName: testPipeName,
            connectTimeoutMs: 1000,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(forwarded);

        IReadOnlyList<string> received = await receivedTcs.Task.WaitAsync(
            TimeSpan.FromSeconds(2),
            TestContext.Current.CancellationToken);

        Assert.Equal(expectedPaths, received);
    }
}
