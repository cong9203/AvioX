namespace AvioX.Core.Controllers;

public readonly record struct ThumbnailBucket(int Index, double Seconds, double IntervalSeconds);

public static class ThumbnailBucketQuantizer
{
    public const double ShortClipThresholdSeconds = 600.0;      // 10 minutes
    public const double MediumVideoThresholdSeconds = 2700.0;   // 45 minutes
    public const double LongMovieThresholdSeconds = 5400.0;     // 90 minutes

    public static double GetBucketIntervalSeconds(double durationSeconds)
    {
        if (double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds) || durationSeconds <= 0.0)
        {
            return 1.0;
        }

        if (durationSeconds < ShortClipThresholdSeconds)
        {
            return 1.0;
        }

        if (durationSeconds < MediumVideoThresholdSeconds)
        {
            return 2.0;
        }

        if (durationSeconds < LongMovieThresholdSeconds)
        {
            return 3.0;
        }

        return 5.0;
    }

    public static ThumbnailBucket Quantize(double timestampSeconds, double durationSeconds)
    {
        if (double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds) || durationSeconds <= 0.0)
        {
            return new ThumbnailBucket(0, 0.0, 1.0);
        }

        double interval = GetBucketIntervalSeconds(durationSeconds);
        double clamped = double.IsNaN(timestampSeconds) || double.IsInfinity(timestampSeconds)
            ? 0.0
            : Math.Clamp(timestampSeconds, 0.0, durationSeconds);

        int index = (int)Math.Floor(clamped / interval);
        double bucketSeconds = Math.Min(index * interval, durationSeconds);
        return new ThumbnailBucket(index, bucketSeconds, interval);
    }
}
