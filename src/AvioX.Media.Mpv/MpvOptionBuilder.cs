using System.Globalization;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;

namespace AvioX.Media.Mpv;

public static class MpvOptionBuilder
{
    public const string LocalDemuxerMaxBytes = "16MiB";
    public const string LocalDemuxerMaxBackBytes = "8MiB";
    public const string StreamDemuxerMaxBytes = "128MiB";
    public const string StreamDemuxerMaxBackBytes = "32MiB";
    public const string StableVolumeFilterLabel = "@stablevol";
    public const string StableVolumeAudioFilter = "@stablevol:lavfi=[dynaudnorm=f=150:g=15]";

    public static string GetDefaultShaderCacheDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "AvioX", "shader-cache");
    }

    public static IReadOnlyDictionary<string, string> BuildInitialOptions(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AppSettings normalized = settings.Normalize();
        return BuildInitialOptions(normalized, normalized.RenderingBackend);
    }

    public static IReadOnlyDictionary<string, string> BuildInitialOptions(
        AppSettings settings,
        RenderingBackend activeBackend)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AppSettings normalized = settings.Normalize();

        Dictionary<string, string> options = new(StringComparer.Ordinal)
        {
            // Core headless libmpv host configuration
            ["vo"] = "libmpv",
            ["ao"] = "wasapi",
            ["keep-open"] = "yes",
            ["idle"] = "yes",
            ["osc"] = "no",
            ["osd-level"] = "0",
            ["input-default-bindings"] = "no",
            ["input-vo-keyboard"] = "no",

            // Disk shader cache (background, zero-config startup speedup)
            ["gpu-shader-cache"] = "yes",
            ["gpu-shader-cache-dir"] = GetDefaultShaderCacheDirectory(),

            // Hardware decoding (copy-back on WGL to avoid WGL_NV_DX_interop2 stalls; auto-safe zero-copy on D3D11/ANGLE)
            ["hwdec"] = ResolveHardwareDecodingOption(normalized.HardwareDecodingMode, activeBackend),

            // HDR-to-SDR tone mapping
            ["tone-mapping"] = normalized.HdrToneMapping switch
            {
                HdrToneMapping.Spline => "spline",
                HdrToneMapping.Clip => "clip",
                _ => "bt.2390"
            },
            ["hdr-compute-peak"] = normalized.HdrComputePeak ? "auto" : "no",
            ["target-prim"] = "bt.709",
            ["target-trc"] = "srgb",

            // Subtitles & ASS/SSA rendering
            ["sub-ass"] = "yes",
            ["embeddedfonts"] = "yes",
            ["sub-auto"] = normalized.ExternalSubtitleAutoLoad switch
            {
                ExternalSubtitleAutoLoad.Exact => "exact",
                ExternalSubtitleAutoLoad.Off => "no",
                _ => "fuzzy"
            },
            ["sub-font"] = normalized.SubtitleFontFamily,
            ["sub-scale"] = (normalized.SubtitleFontScalePercent / 100.0).ToString("0.##", CultureInfo.InvariantCulture),
            ["sub-margin-y"] = MapSubtitleMarginY(normalized.SubtitleVerticalMarginPercent).ToString(CultureInfo.InvariantCulture),

            // Audio volume ceiling & persisted audio state
            ["volume-max"] = normalized.EffectiveMaxVolumePercent.ToString(CultureInfo.InvariantCulture),
            ["volume"] = normalized.Volume.ToString(CultureInfo.InvariantCulture),
            ["mute"] = normalized.IsMuted ? "yes" : "no",

            // Local-first RAM optimization defaults
            ["demuxer-max-bytes"] = LocalDemuxerMaxBytes,
            ["demuxer-max-back-bytes"] = LocalDemuxerMaxBackBytes
        };

        if (!string.IsNullOrWhiteSpace(normalized.PreferredAudioLanguages))
        {
            options["alang"] = normalized.PreferredAudioLanguages;
        }

        if (!string.IsNullOrWhiteSpace(normalized.PreferredSubtitleLanguages))
        {
            options["slang"] = normalized.PreferredSubtitleLanguages;
        }

        if (normalized.EnableStableVolume)
        {
            options["af"] = StableVolumeAudioFilter;
        }

        return options;
    }

    /// <summary>
    /// Builds the subset of libmpv properties that can be safely updated at runtime without restarting playback.
    /// </summary>
    public static IReadOnlyDictionary<string, string> BuildRuntimeProperties(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AppSettings normalized = settings.Normalize();
        return BuildRuntimeProperties(normalized, normalized.RenderingBackend);
    }

    /// <summary>
    /// Builds the subset of libmpv properties that can be safely updated at runtime for the active rendering backend.
    /// </summary>
    public static IReadOnlyDictionary<string, string> BuildRuntimeProperties(
        AppSettings settings,
        RenderingBackend activeBackend)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AppSettings normalized = settings.Normalize();

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["hwdec"] = ResolveHardwareDecodingOption(normalized.HardwareDecodingMode, activeBackend),
            ["tone-mapping"] = normalized.HdrToneMapping switch
            {
                HdrToneMapping.Spline => "spline",
                HdrToneMapping.Clip => "clip",
                _ => "bt.2390"
            },
            ["hdr-compute-peak"] = normalized.HdrComputePeak ? "auto" : "no",
            ["sub-auto"] = normalized.ExternalSubtitleAutoLoad switch
            {
                ExternalSubtitleAutoLoad.Exact => "exact",
                ExternalSubtitleAutoLoad.Off => "no",
                _ => "fuzzy"
            },
            ["sub-font"] = normalized.SubtitleFontFamily,
            ["sub-scale"] = (normalized.SubtitleFontScalePercent / 100.0).ToString("0.##", CultureInfo.InvariantCulture),
            ["sub-margin-y"] = MapSubtitleMarginY(normalized.SubtitleVerticalMarginPercent).ToString(CultureInfo.InvariantCulture),
            ["alang"] = normalized.PreferredAudioLanguages,
            ["slang"] = normalized.PreferredSubtitleLanguages,
            ["volume-max"] = normalized.EffectiveMaxVolumePercent.ToString(CultureInfo.InvariantCulture)
        };
    }

    public static string[] BuildStableVolumeCommandArgs(bool enableStableVolume)
    {
        return enableStableVolume
            ? ["af", "add", StableVolumeAudioFilter]
            : ["af", "remove", StableVolumeFilterLabel];
    }

    public static IReadOnlyDictionary<string, string> BuildSourceOptions(IMediaSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source.IsLocalFile)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["demuxer-max-bytes"] = LocalDemuxerMaxBytes,
                ["demuxer-max-back-bytes"] = LocalDemuxerMaxBackBytes,
                ["cache"] = "auto"
            };
        }

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["demuxer-max-bytes"] = StreamDemuxerMaxBytes,
            ["demuxer-max-back-bytes"] = StreamDemuxerMaxBackBytes,
            ["cache"] = "yes"
        };
    }

    /// <summary>
    /// Maps UI subtitle vertical margin percentage (0..25%) into libmpv's sub-margin-y coordinate space (0..180).
    /// </summary>
    public static int MapSubtitleMarginY(int verticalMarginPercent)
    {
        int clamped = Math.Clamp(
            verticalMarginPercent,
            AppSettings.MinSubtitleVerticalMarginPercent,
            AppSettings.MaxSubtitleVerticalMarginPercent);

        return (int)Math.Round(clamped * 7.2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Resolves the libmpv <c>hwdec</c> option string for the requested decoding mode and active rendering backend.
    /// </summary>
    public static string ResolveHardwareDecodingOption(HardwareDecodingMode mode, RenderingBackend activeBackend)
    {
        if (mode == HardwareDecodingMode.Software)
        {
            return "no";
        }

        return activeBackend is RenderingBackend.D3D11 or RenderingBackend.Angle
            ? "auto-safe"
            : "d3d11va-copy";
    }

    /// <summary>
    /// Evaluates libmpv's observed <c>hwdec-current</c> property string to determine whether hardware decoding is active.
    /// </summary>
    public static bool IsHardwareDecodingActiveValue(string? hwdecCurrent)
    {
        if (string.IsNullOrWhiteSpace(hwdecCurrent))
        {
            return false;
        }

        string trimmed = hwdecCurrent.Trim();
        return !string.Equals(trimmed, "no", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase);
    }
}
