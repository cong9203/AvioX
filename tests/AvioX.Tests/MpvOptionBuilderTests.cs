using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Media.Mpv;
using Xunit;

namespace AvioX.Tests;

public sealed class MpvOptionBuilderTests
{
    [Fact]
    public void BuildInitialOptionsDefaultSettingsProducesCoreLocalAndHdrDefaults()
    {
        IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildInitialOptions(AppSettings.Default);

        Assert.Equal("libmpv", options["vo"]);
        Assert.Equal("wasapi", options["ao"]);
        Assert.Equal("yes", options["keep-open"]);
        Assert.Equal("yes", options["idle"]);
        Assert.Equal("no", options["osc"]);
        Assert.Equal("0", options["osd-level"]);
        Assert.Equal("no", options["input-default-bindings"]);
        Assert.Equal("no", options["input-vo-keyboard"]);

        Assert.Equal("yes", options["gpu-shader-cache"]);
        Assert.Equal(MpvOptionBuilder.GetDefaultShaderCacheDirectory(), options["gpu-shader-cache-dir"]);
        Assert.EndsWith(Path.Combine("AvioX", "shader-cache"), options["gpu-shader-cache-dir"], StringComparison.OrdinalIgnoreCase);

        Assert.Equal("auto-safe", options["hwdec"]);
        Assert.Equal("bt.2390", options["tone-mapping"]);
        Assert.Equal("auto", options["hdr-compute-peak"]);
        Assert.Equal("bt.709", options["target-prim"]);
        Assert.Equal("srgb", options["target-trc"]);

        Assert.Equal("yes", options["sub-ass"]);
        Assert.False(options.ContainsKey("sub-ass-override"));
        Assert.Equal("yes", options["embeddedfonts"]);
        Assert.Equal("fuzzy", options["sub-auto"]);
        Assert.Equal("Inter", options["sub-font"]);
        Assert.Equal("1", options["sub-scale"]);
        Assert.Equal("36", options["sub-margin-y"]);

        Assert.Equal("100", options["volume-max"]);
        Assert.Equal("100", options["volume"]);
        Assert.Equal("no", options["mute"]);
        Assert.Equal("16MiB", options["demuxer-max-bytes"]);
        Assert.Equal("8MiB", options["demuxer-max-back-bytes"]);

        Assert.False(options.ContainsKey("alang"));
        Assert.False(options.ContainsKey("slang"));
        Assert.False(options.ContainsKey("af"));
    }

    [Fact]
    public void BuildInitialOptionsCustomSettingsMapsHardwareHdrSubtitlesLanguagesAndVolume()
    {
        AppSettings settings = new()
        {
            HardwareDecodingMode = HardwareDecodingMode.Software,
            HdrToneMapping = HdrToneMapping.Spline,
            HdrComputePeak = false,
            ExternalSubtitleAutoLoad = ExternalSubtitleAutoLoad.Exact,
            SubtitleFontFamily = "Segoe UI",
            SubtitleFontScalePercent = 125,
            SubtitleVerticalMarginPercent = 10,
            PreferredAudioLanguages = "jpn,eng",
            PreferredSubtitleLanguages = "vie,eng",
            VolumeBoostEnabled = true,
            EnableStableVolume = true,
            Volume = 135,
            IsMuted = true
        };

        IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildInitialOptions(settings);

        Assert.Equal("no", options["hwdec"]);
        Assert.Equal("spline", options["tone-mapping"]);
        Assert.Equal("no", options["hdr-compute-peak"]);
        Assert.Equal("exact", options["sub-auto"]);
        Assert.Equal("Segoe UI", options["sub-font"]);
        Assert.Equal("1.25", options["sub-scale"]);
        Assert.Equal("72", options["sub-margin-y"]);
        Assert.Equal("jpn,eng", options["alang"]);
        Assert.Equal("vie,eng", options["slang"]);
        Assert.Equal("150", options["volume-max"]);
        Assert.Equal("135", options["volume"]);
        Assert.Equal("yes", options["mute"]);
        Assert.Equal(MpvOptionBuilder.StableVolumeAudioFilter, options["af"]);
    }

    [Theory]
    [InlineData(HardwareDecodingMode.AutoSafe, RenderingBackend.Wgl, "d3d11va-copy")]
    [InlineData(HardwareDecodingMode.AutoSafe, RenderingBackend.Angle, "auto-safe")]
    [InlineData(HardwareDecodingMode.AutoSafe, RenderingBackend.D3D11, "auto-safe")]
    [InlineData(HardwareDecodingMode.Software, RenderingBackend.Wgl, "no")]
    [InlineData(HardwareDecodingMode.Software, RenderingBackend.Angle, "no")]
    [InlineData(HardwareDecodingMode.Software, RenderingBackend.D3D11, "no")]
    public void BuildInitialOptionsMapsHwdecByModeAndRenderingBackend(
        HardwareDecodingMode mode,
        RenderingBackend activeBackend,
        string expectedHwdec)
    {
        AppSettings settings = new()
        {
            HardwareDecodingMode = mode,
            RenderingBackend = activeBackend == RenderingBackend.Wgl
                ? RenderingBackend.Angle
                : RenderingBackend.Wgl
        };

        IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildInitialOptions(settings, activeBackend);

        Assert.Equal(expectedHwdec, options["hwdec"]);
        Assert.Equal(expectedHwdec, MpvOptionBuilder.ResolveHardwareDecodingOption(mode, activeBackend));
    }

    [Theory]
    [InlineData(HdrToneMapping.Bt2390, "bt.2390")]
    [InlineData(HdrToneMapping.Spline, "spline")]
    [InlineData(HdrToneMapping.Clip, "clip")]
    public void BuildInitialOptionsHdrToneMappingMapsAllEnumValues(HdrToneMapping mode, string expected)
    {
        AppSettings settings = new() { HdrToneMapping = mode };
        IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildInitialOptions(settings);
        Assert.Equal(expected, options["tone-mapping"]);
    }

    [Theory]
    [InlineData(ExternalSubtitleAutoLoad.Fuzzy, "fuzzy")]
    [InlineData(ExternalSubtitleAutoLoad.Exact, "exact")]
    [InlineData(ExternalSubtitleAutoLoad.Off, "no")]
    public void BuildInitialOptionsSubAutoMapsAllEnumValues(ExternalSubtitleAutoLoad mode, string expected)
    {
        AppSettings settings = new() { ExternalSubtitleAutoLoad = mode };
        IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildInitialOptions(settings);
        Assert.Equal(expected, options["sub-auto"]);
    }

    [Fact]
    public void BuildSourceOptionsLocalFileUsesCompactLocalDemuxerBudget()
    {
        LocalFileSource local = new(@"C:\Videos\sample.mkv");
        IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildSourceOptions(local);

        Assert.Equal("16MiB", options["demuxer-max-bytes"]);
        Assert.Equal("8MiB", options["demuxer-max-back-bytes"]);
        Assert.Equal("auto", options["cache"]);
    }

    [Fact]
    public void BuildSourceOptionsStreamUrlUsesExpandedStreamDemuxerBudget()
    {
        StreamUrlSource stream = new("https://example.com/live/stream.m3u8");
        IReadOnlyDictionary<string, string> options = MpvOptionBuilder.BuildSourceOptions(stream);

        Assert.Equal("128MiB", options["demuxer-max-bytes"]);
        Assert.Equal("32MiB", options["demuxer-max-back-bytes"]);
        Assert.Equal("yes", options["cache"]);
    }
}
