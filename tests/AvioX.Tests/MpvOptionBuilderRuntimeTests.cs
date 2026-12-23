using AvioX.Core.Models;
using AvioX.Media.Mpv;
using Xunit;

namespace AvioX.Tests;

public sealed class MpvOptionBuilderRuntimeTests
{
    [Fact]
    public void BuildRuntimePropertiesMapsAllLiveUpdatableMpvProperties()
    {
        AppSettings settings = new()
        {
            HardwareDecodingMode = HardwareDecodingMode.Software,
            HdrToneMapping = HdrToneMapping.Clip,
            HdrComputePeak = false,
            ExternalSubtitleAutoLoad = ExternalSubtitleAutoLoad.Off,
            SubtitleFontFamily = "Cascadia Mono",
            SubtitleFontScalePercent = 135,
            SubtitleVerticalMarginPercent = 15,
            PreferredAudioLanguages = "eng,jpn",
            PreferredSubtitleLanguages = "vie",
            VolumeBoostEnabled = true
        };

        IReadOnlyDictionary<string, string> props = MpvOptionBuilder.BuildRuntimeProperties(settings);

        Assert.Equal(10, props.Count);
        Assert.Equal("no", props["hwdec"]);
        Assert.Equal("clip", props["tone-mapping"]);
        Assert.Equal("no", props["hdr-compute-peak"]);
        Assert.Equal("no", props["sub-auto"]);
        Assert.Equal("Cascadia Mono", props["sub-font"]);
        Assert.Equal("1.35", props["sub-scale"]);
        Assert.Equal("108", props["sub-margin-y"]);
        Assert.Equal("eng,jpn", props["alang"]);
        Assert.Equal("vie", props["slang"]);
        Assert.Equal("150", props["volume-max"]);
    }

    [Fact]
    public void BuildRuntimePropertiesEmitsEmptyLanguageStringsWhenCleared()
    {
        IReadOnlyDictionary<string, string> props = MpvOptionBuilder.BuildRuntimeProperties(AppSettings.Default);

        Assert.True(props.ContainsKey("alang"));
        Assert.True(props.ContainsKey("slang"));
        Assert.Equal(string.Empty, props["alang"]);
        Assert.Equal(string.Empty, props["slang"]);
        Assert.Equal("auto", props["hdr-compute-peak"]);
        Assert.False(props.ContainsKey("af"));
    }

    [Theory]
    [InlineData(HardwareDecodingMode.AutoSafe, RenderingBackend.Wgl, "d3d11va-copy")]
    [InlineData(HardwareDecodingMode.AutoSafe, RenderingBackend.Angle, "auto-safe")]
    [InlineData(HardwareDecodingMode.AutoSafe, RenderingBackend.D3D11, "auto-safe")]
    [InlineData(HardwareDecodingMode.Software, RenderingBackend.Wgl, "no")]
    [InlineData(HardwareDecodingMode.Software, RenderingBackend.Angle, "no")]
    [InlineData(HardwareDecodingMode.Software, RenderingBackend.D3D11, "no")]
    public void BuildRuntimePropertiesMapsHwdecByModeAndRenderingBackend(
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

        IReadOnlyDictionary<string, string> props = MpvOptionBuilder.BuildRuntimeProperties(settings, activeBackend);

        Assert.Equal(expectedHwdec, props["hwdec"]);
    }

    [Fact]
    public void BuildStableVolumeCommandArgsAddsAndRemovesLabeledFilter()
    {
        string[] addArgs = MpvOptionBuilder.BuildStableVolumeCommandArgs(enableStableVolume: true);
        Assert.Equal(["af", "add", MpvOptionBuilder.StableVolumeAudioFilter], addArgs);

        string[] removeArgs = MpvOptionBuilder.BuildStableVolumeCommandArgs(enableStableVolume: false);
        Assert.Equal(["af", "remove", MpvOptionBuilder.StableVolumeFilterLabel], removeArgs);
    }
}
