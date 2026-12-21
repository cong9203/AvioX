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
            ExternalSubtitleAutoLoad = ExternalSubtitleAutoLoad.Off,
            SubtitleFontFamily = "Cascadia Mono",
            SubtitleFontScalePercent = 135,
            SubtitleVerticalMarginPercent = 15,
            PreferredAudioLanguages = "eng,jpn",
            PreferredSubtitleLanguages = "vie",
            MaxVolumePercent = 150
        };

        IReadOnlyDictionary<string, string> props = MpvOptionBuilder.BuildRuntimeProperties(settings);

        Assert.Equal(9, props.Count);
        Assert.Equal("no", props["hwdec"]);
        Assert.Equal("clip", props["tone-mapping"]);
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
        Assert.False(props.ContainsKey("af"));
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
