using AvioX.Core.Models;
using Xunit;

namespace AvioX.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void DefaultSettingsMatchSpecificationForAllTwentyThreeProperties()
    {
        AppSettings settings = AppSettings.Default;

        // Playback (6)
        Assert.Equal(ResumePlaybackMode.Ask, settings.ResumePlayback);
        Assert.True(settings.AutoLoadFolderToPlaylist);
        Assert.Equal(5, settings.SeekStepSeconds);
        Assert.Equal(EndOfPlaybackAction.PlayNext, settings.EndOfPlaybackAction);
        Assert.True(settings.PauseOnMinimize);
        Assert.True(settings.SmartAutoPause);

        // Video & Audio (9)
        Assert.Equal(RenderingBackend.D3D11, settings.RenderingBackend);
        Assert.Equal(HardwareDecodingMode.AutoSafe, settings.HardwareDecodingMode);
        Assert.Equal(HdrToneMapping.Bt2390, settings.HdrToneMapping);
        Assert.True(settings.HdrComputePeak);
        Assert.Equal(string.Empty, settings.PreferredAudioLanguages);
        Assert.False(settings.VolumeBoostEnabled);
        Assert.Equal(100, settings.EffectiveMaxVolumePercent);
        Assert.False(settings.EnableStableVolume);
        Assert.Equal(100, settings.Volume);
        Assert.False(settings.IsMuted);

        // Subtitles (5)
        Assert.Equal(string.Empty, settings.PreferredSubtitleLanguages);
        Assert.Equal(ExternalSubtitleAutoLoad.Fuzzy, settings.ExternalSubtitleAutoLoad);
        Assert.Equal("Inter", settings.SubtitleFontFamily);
        Assert.Equal(100, settings.SubtitleFontScalePercent);
        Assert.Equal(5, settings.SubtitleVerticalMarginPercent);

        // Appearance (5)
        Assert.Equal(AppTheme.Dark, settings.AppTheme);
        Assert.Equal(GlassTransparencyMode.Default, settings.GlassTransparency);
        Assert.Equal(2.5, settings.ControlsAutoHideSeconds);
        Assert.True(settings.ShowChapterMarkers);
        Assert.Equal(WindowResizeBehavior.KeepCurrentSize, settings.WindowResizeBehavior);

        // Title Bar Badges (3)
        Assert.True(settings.ShowSpeedBadge);
        Assert.True(settings.ShowResolutionBadge);
        Assert.True(settings.ShowHdrBadge);

        // Updates (1)
        Assert.True(settings.AutoCheckForUpdates);
    }

    [Fact]
    public void NormalizeClampsAndSnapsOutOfRangeValues()
    {
        AppSettings invalid = new()
        {
            ResumePlayback = (ResumePlaybackMode)99,
            SeekStepSeconds = 99,
            VolumeBoostEnabled = true,
            Volume = 200,
            SubtitleFontFamily = "   ",
            SubtitleFontScalePercent = 300,
            SubtitleVerticalMarginPercent = -10,
            ControlsAutoHideSeconds = -5,
            GlassTransparency = (GlassTransparencyMode)99,
            RenderingBackend = (RenderingBackend)99,
            PreferredAudioLanguages = "  eng,jpn  ",
            PreferredSubtitleLanguages = "  vie,eng  "
        };

        AppSettings normalized = invalid.Normalize();

        Assert.Equal(ResumePlaybackMode.Ask, normalized.ResumePlayback);
        Assert.Equal(15, normalized.SeekStepSeconds);
        Assert.True(normalized.VolumeBoostEnabled);
        Assert.Equal(150, normalized.EffectiveMaxVolumePercent);
        Assert.Equal(150, normalized.Volume);
        Assert.Equal("Inter", normalized.SubtitleFontFamily);
        Assert.Equal(AppSettings.MaxSubtitleFontScalePercent, normalized.SubtitleFontScalePercent);
        Assert.Equal(AppSettings.MinSubtitleVerticalMarginPercent, normalized.SubtitleVerticalMarginPercent);
        Assert.Equal(0, normalized.ControlsAutoHideSeconds);
        Assert.Equal(GlassTransparencyMode.Default, normalized.GlassTransparency);
        Assert.Equal(RenderingBackend.D3D11, normalized.RenderingBackend);
        Assert.Equal("eng,jpn", normalized.PreferredAudioLanguages);
        Assert.Equal("vie,eng", normalized.PreferredSubtitleLanguages);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(5, 5)]
    [InlineData(9, 10)]
    [InlineData(10, 10)]
    [InlineData(14, 15)]
    [InlineData(15, 15)]
    public void NormalizeSnapsSeekStepToAllowedValues(int input, int expected)
    {
        AppSettings normalized = (AppSettings.Default with { SeekStepSeconds = input }).Normalize();
        Assert.Equal(expected, normalized.SeekStepSeconds);
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(1.2, 1.5)]
    [InlineData(2.5, 2.5)]
    [InlineData(3.8, 4.0)]
    [InlineData(double.NaN, 2.5)]
    public void NormalizeSnapsControlsAutoHideSeconds(double input, double expected)
    {
        AppSettings normalized = (AppSettings.Default with { ControlsAutoHideSeconds = input }).Normalize();
        Assert.Equal(expected, normalized.ControlsAutoHideSeconds);
    }
}
