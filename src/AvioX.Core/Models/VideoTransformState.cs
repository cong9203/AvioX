namespace AvioX.Core.Models;

public enum VideoAspectRatioPreset
{
    Auto,
    Ratio16x9,
    Ratio4x3,
    Ratio21x9
}

public enum VideoZoomMode
{
    Fit,
    Fill
}

/// <summary>
/// Per-video frame transform state (rotation, horizontal mirror, aspect ratio override, and zoom/panscan).
/// </summary>
public sealed record VideoTransformState(
    int RotationDegrees = 0,
    bool IsHorizontallyFlipped = false,
    VideoAspectRatioPreset AspectRatio = VideoAspectRatioPreset.Auto,
    VideoZoomMode ZoomMode = VideoZoomMode.Fit)
{
    public static VideoTransformState Default { get; } = new();

    public bool IsDefault =>
        RotationDegrees == 0 &&
        !IsHorizontallyFlipped &&
        AspectRatio == VideoAspectRatioPreset.Auto &&
        ZoomMode == VideoZoomMode.Fit;

    public VideoTransformState Normalize()
    {
        int wrapped = ((RotationDegrees % 360) + 360) % 360;
        int snapped = ((int)Math.Round(wrapped / 90.0, MidpointRounding.AwayFromZero) * 90) % 360;
        VideoAspectRatioPreset normalizedAspect = Enum.IsDefined(AspectRatio)
            ? AspectRatio
            : VideoAspectRatioPreset.Auto;
        VideoZoomMode normalizedZoom = Enum.IsDefined(ZoomMode)
            ? ZoomMode
            : VideoZoomMode.Fit;

        return new VideoTransformState(
            RotationDegrees: snapped,
            IsHorizontallyFlipped: IsHorizontallyFlipped,
            AspectRatio: normalizedAspect,
            ZoomMode: normalizedZoom);
    }

    public VideoTransformState RotateClockwise90()
    {
        VideoTransformState normalized = Normalize();
        return normalized with { RotationDegrees = (normalized.RotationDegrees + 90) % 360 };
    }

    public VideoTransformState ToggleHorizontalFlip()
    {
        return Normalize() with { IsHorizontallyFlipped = !IsHorizontallyFlipped };
    }

    public VideoTransformState WithAspectRatio(VideoAspectRatioPreset preset)
    {
        VideoAspectRatioPreset normalizedAspect = Enum.IsDefined(preset)
            ? preset
            : VideoAspectRatioPreset.Auto;
        return Normalize() with { AspectRatio = normalizedAspect };
    }

    public VideoTransformState WithZoomMode(VideoZoomMode mode)
    {
        VideoZoomMode normalizedZoom = Enum.IsDefined(mode)
            ? mode
            : VideoZoomMode.Fit;
        return Normalize() with { ZoomMode = normalizedZoom };
    }

    public string FormatRotationLabel() => $"{Normalize().RotationDegrees}°";

    public static string FormatAspectRatioLabel(VideoAspectRatioPreset preset) => preset switch
    {
        VideoAspectRatioPreset.Ratio16x9 => "16:9",
        VideoAspectRatioPreset.Ratio4x3 => "4:3",
        VideoAspectRatioPreset.Ratio21x9 => "21:9",
        _ => "Auto"
    };

    public static string ToMpvAspectRatioOverride(VideoAspectRatioPreset preset) => preset switch
    {
        VideoAspectRatioPreset.Ratio16x9 => "16:9",
        VideoAspectRatioPreset.Ratio4x3 => "4:3",
        VideoAspectRatioPreset.Ratio21x9 => "21:9",
        _ => "no"
    };

    public static double ToMpvPanscan(VideoZoomMode mode) => mode == VideoZoomMode.Fill ? 1.0 : 0.0;

    public string FormatSummary()
    {
        VideoTransformState normalized = Normalize();
        if (normalized.IsDefault)
        {
            return "Default";
        }

        List<string> parts = [];
        if (normalized.RotationDegrees != 0)
        {
            parts.Add($"{normalized.RotationDegrees}°");
        }

        if (normalized.IsHorizontallyFlipped)
        {
            parts.Add("Mirror");
        }

        if (normalized.AspectRatio != VideoAspectRatioPreset.Auto)
        {
            parts.Add(FormatAspectRatioLabel(normalized.AspectRatio));
        }

        if (normalized.ZoomMode == VideoZoomMode.Fill)
        {
            parts.Add("Fill");
        }

        return string.Join(" · ", parts);
    }
}
