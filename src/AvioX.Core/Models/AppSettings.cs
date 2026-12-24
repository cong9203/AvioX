using System.Text.Json.Serialization;

namespace AvioX.Core.Models;

public sealed record AppSettings
{
    public const int StandardMaxVolumePercent = 100;
    public const int BoostedMaxVolumePercent = 150;
    public const int MinSubtitleFontScalePercent = 80;
    public const int MaxSubtitleFontScalePercent = 150;
    public const int MinPerVideoSubtitleScalePercent = 50;
    public const int MaxPerVideoSubtitleScalePercent = 200;
    public const int MinSubtitleVerticalMarginPercent = 0;
    public const int MaxSubtitleVerticalMarginPercent = 25;
    public const int MinSubtitlePosition = 0;
    public const int MaxSubtitlePosition = 110;
    public const int DefaultSubtitlePosition = 100;

    // Playback (7)
    public ResumePlaybackMode ResumePlayback { get; init; } = ResumePlaybackMode.Ask;
    public bool AutoLoadFolderToPlaylist { get; init; } = true;
    public int SeekStepSeconds { get; init; } = 5;
    public EndOfPlaybackAction EndOfPlaybackAction { get; init; } = EndOfPlaybackAction.PlayNext;
    public bool PauseOnMinimize { get; init; } = true;
    public bool SmartAutoPause { get; init; } = true;
    public bool SeekbarThumbnailPreview { get; init; } = true;

    // Video & Audio (9)
    public RenderingBackend RenderingBackend { get; init; } = RenderingBackend.D3D11;
    public HardwareDecodingMode HardwareDecodingMode { get; init; } = HardwareDecodingMode.AutoSafe;
    public HdrToneMapping HdrToneMapping { get; init; } = HdrToneMapping.Bt2390;
    public bool HdrComputePeak { get; init; } = true;
    public string PreferredAudioLanguages { get; init; } = string.Empty;
    public bool VolumeBoostEnabled { get; init; }
    public bool EnableStableVolume { get; init; }
    public int Volume { get; init; } = StandardMaxVolumePercent;
    public bool IsMuted { get; init; }

    [JsonIgnore]
    public int EffectiveMaxVolumePercent => VolumeBoostEnabled
        ? BoostedMaxVolumePercent
        : StandardMaxVolumePercent;

    // Subtitles (5)
    public string PreferredSubtitleLanguages { get; init; } = string.Empty;
    public ExternalSubtitleAutoLoad ExternalSubtitleAutoLoad { get; init; } = ExternalSubtitleAutoLoad.Fuzzy;
    public string SubtitleFontFamily { get; init; } = "Inter";
    public int SubtitleFontScalePercent { get; init; } = 100;
    public int SubtitleVerticalMarginPercent { get; init; } = 5;

    // Appearance (5)
    public AppTheme AppTheme { get; init; } = AppTheme.Dark;
    public GlassTransparencyMode GlassTransparency { get; init; } = GlassTransparencyMode.Default;
    public double ControlsAutoHideSeconds { get; init; } = 2.5;
    public bool ShowChapterMarkers { get; init; } = true;
    public WindowResizeBehavior WindowResizeBehavior { get; init; } = WindowResizeBehavior.KeepCurrentSize;

    // Title Bar Badges (3)
    public bool ShowSpeedBadge { get; init; } = true;
    public bool ShowResolutionBadge { get; init; } = true;
    public bool ShowHdrBadge { get; init; } = true;

    // Updates (1)
    public bool AutoCheckForUpdates { get; init; } = true;

    public static AppSettings Default => new();

    public AppSettings Normalize()
    {
        int normalizedSeekStep = SeekStepSeconds switch
        {
            5 or 10 or 15 => SeekStepSeconds,
            <= 7 => 5,
            <= 12 => 10,
            _ => 15
        };

        int normalizedSubtitleScale = Math.Clamp(
            SubtitleFontScalePercent,
            MinSubtitleFontScalePercent,
            MaxSubtitleFontScalePercent);

        int normalizedSubtitleMargin = Math.Clamp(
            SubtitleVerticalMarginPercent,
            MinSubtitleVerticalMarginPercent,
            MaxSubtitleVerticalMarginPercent);

        double normalizedAutoHide = NormalizeControlsAutoHideSeconds(ControlsAutoHideSeconds);
        int maxVolume = VolumeBoostEnabled
            ? BoostedMaxVolumePercent
            : StandardMaxVolumePercent;
        int normalizedVolume = Math.Clamp(Volume, 0, maxVolume);

        return this with
        {
            ResumePlayback = Enum.IsDefined(ResumePlayback)
                ? ResumePlayback
                : ResumePlaybackMode.Ask,
            SeekStepSeconds = normalizedSeekStep,
            EndOfPlaybackAction = Enum.IsDefined(EndOfPlaybackAction)
                ? EndOfPlaybackAction
                : EndOfPlaybackAction.PlayNext,
            RenderingBackend = Enum.IsDefined(RenderingBackend)
                ? RenderingBackend
                : RenderingBackend.D3D11,
            HardwareDecodingMode = Enum.IsDefined(HardwareDecodingMode)
                ? HardwareDecodingMode
                : HardwareDecodingMode.AutoSafe,
            HdrToneMapping = Enum.IsDefined(HdrToneMapping)
                ? HdrToneMapping
                : HdrToneMapping.Bt2390,
            PreferredAudioLanguages = (PreferredAudioLanguages ?? string.Empty).Trim(),
            Volume = normalizedVolume,
            PreferredSubtitleLanguages = (PreferredSubtitleLanguages ?? string.Empty).Trim(),
            ExternalSubtitleAutoLoad = Enum.IsDefined(ExternalSubtitleAutoLoad)
                ? ExternalSubtitleAutoLoad
                : ExternalSubtitleAutoLoad.Fuzzy,
            SubtitleFontFamily = string.IsNullOrWhiteSpace(SubtitleFontFamily)
                ? "Inter"
                : SubtitleFontFamily.Trim(),
            SubtitleFontScalePercent = normalizedSubtitleScale,
            SubtitleVerticalMarginPercent = normalizedSubtitleMargin,
            AppTheme = Enum.IsDefined(AppTheme)
                ? AppTheme
                : AppTheme.Dark,
            GlassTransparency = Enum.IsDefined(GlassTransparency)
                ? GlassTransparency
                : GlassTransparencyMode.Default,
            ControlsAutoHideSeconds = normalizedAutoHide,
            WindowResizeBehavior = Enum.IsDefined(WindowResizeBehavior)
                ? WindowResizeBehavior
                : WindowResizeBehavior.KeepCurrentSize
        };
    }

    private static double NormalizeControlsAutoHideSeconds(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return 2.5;
        }

        if (value <= 0)
        {
            return 0;
        }

        double[] allowed = [1.5, 2.5, 4.0];
        double closest = allowed[0];
        double smallestDiff = Math.Abs(value - closest);

        for (int i = 1; i < allowed.Length; i++)
        {
            double diff = Math.Abs(value - allowed[i]);
            if (diff < smallestDiff)
            {
                smallestDiff = diff;
                closest = allowed[i];
            }
        }

        return closest;
    }
}
