using System.Globalization;

namespace AvioX.Core.Controllers;

/// <summary>
/// Integer-millisecond subtitle and audio sync delay state preventing floating-point drift.
/// </summary>
public readonly record struct SyncDelayState(int SubtitleDelayMs = 0, int AudioDelayMs = 0)
{
    public const int SubtitleStepMilliseconds = 100;
    public const int MinSubtitleDelayMilliseconds = -60_000;
    public const int MaxSubtitleDelayMilliseconds = 60_000;

    public const int AudioStepMilliseconds = 50;
    public const int MinAudioDelayMilliseconds = -10_000;
    public const int MaxAudioDelayMilliseconds = 10_000;

    public static SyncDelayState Zero => default;

    public double SubtitleDelaySeconds => SubtitleDelayMs / 1000.0;

    public double AudioDelaySeconds => AudioDelayMs / 1000.0;

    public bool HasSubtitleDelay => SubtitleDelayMs != 0;

    public bool HasAudioDelay => AudioDelayMs != 0;

    public bool HasAnyDelay => SubtitleDelayMs != 0 || AudioDelayMs != 0;

    public SyncDelayState StepSubtitle(int steps)
    {
        long next = (long)SubtitleDelayMs + ((long)steps * SubtitleStepMilliseconds);
        int clamped = (int)Math.Clamp(next, MinSubtitleDelayMilliseconds, MaxSubtitleDelayMilliseconds);
        return this with { SubtitleDelayMs = clamped };
    }

    public SyncDelayState StepAudio(int steps)
    {
        long next = (long)AudioDelayMs + ((long)steps * AudioStepMilliseconds);
        int clamped = (int)Math.Clamp(next, MinAudioDelayMilliseconds, MaxAudioDelayMilliseconds);
        return this with { AudioDelayMs = clamped };
    }

    public SyncDelayState ResetSubtitle() => this with { SubtitleDelayMs = 0 };

    public SyncDelayState ResetAudio() => this with { AudioDelayMs = 0 };

    public static SyncDelayState ResetAll() => Zero;

    public static string FormatSubtitleDelay(int delayMs)
    {
        int clamped = Math.Clamp(delayMs, MinSubtitleDelayMilliseconds, MaxSubtitleDelayMilliseconds);
        if (clamped == 0)
        {
            return "0.0s";
        }

        double seconds = clamped / 1000.0;
        return seconds > 0
            ? string.Create(CultureInfo.InvariantCulture, $"+{seconds:0.0}s")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds:0.0}s");
    }

    public static string FormatAudioDelay(int delayMs)
    {
        int clamped = Math.Clamp(delayMs, MinAudioDelayMilliseconds, MaxAudioDelayMilliseconds);
        if (clamped == 0)
        {
            return "0ms";
        }

        return clamped > 0
            ? string.Create(CultureInfo.InvariantCulture, $"+{clamped}ms")
            : string.Create(CultureInfo.InvariantCulture, $"{clamped}ms");
    }
}
