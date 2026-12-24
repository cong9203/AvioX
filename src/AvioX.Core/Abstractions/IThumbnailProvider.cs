namespace AvioX.Core.Abstractions;

public sealed record ThumbnailFrame(
    int Width,
    int Height,
    int Stride,
    byte[] BgraPixels);

public sealed class ThumbnailReadyEventArgs(
    string mediaPath,
    int bucketIndex,
    double bucketSeconds,
    ThumbnailFrame frame) : EventArgs
{
    public string MediaPath { get; } = mediaPath;
    public int BucketIndex { get; } = bucketIndex;
    public double BucketSeconds { get; } = bucketSeconds;
    public ThumbnailFrame Frame { get; } = frame;
}

public interface IThumbnailProvider : IAsyncDisposable
{
    event EventHandler<ThumbnailReadyEventArgs>? ThumbnailReady;

    void SetMedia(string? filePath, double durationSeconds, int displayWidth, int displayHeight);

    void ClearMedia();

    bool TryGetCached(double timestampSeconds, out ThumbnailFrame? frame);

    bool TryGetNearestCached(double timestampSeconds, out ThumbnailFrame? frame);

    void RequestThumbnail(double timestampSeconds);
}
