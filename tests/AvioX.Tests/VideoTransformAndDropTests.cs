using AvioX.Core.Formatting;
using AvioX.Core.Models;
using AvioX.Media.Mpv;
using Xunit;

namespace AvioX.Tests;

public sealed class VideoTransformAndDropTests
{
    [Fact]
    public void RotateClockwise90CyclesThroughAllCardinalAnglesAndWrapsToDefault()
    {
        VideoTransformState state = VideoTransformState.Default;
        Assert.True(state.IsDefault);
        Assert.Equal("0°", state.FormatRotationLabel());
        Assert.Equal("Default", state.FormatSummary());

        state = state.RotateClockwise90();
        Assert.Equal(90, state.RotationDegrees);
        Assert.Equal("90°", state.FormatRotationLabel());
        Assert.False(state.IsDefault);

        state = state.RotateClockwise90();
        Assert.Equal(180, state.RotationDegrees);

        state = state.RotateClockwise90();
        Assert.Equal(270, state.RotationDegrees);

        state = state.RotateClockwise90();
        Assert.Equal(0, state.RotationDegrees);
        Assert.True(state.IsDefault);
    }

    [Fact]
    public void VideoTransformStateNormalizesTogglesAspectRatioZoomAndSummary()
    {
        VideoTransformState raw = new(RotationDegrees: -90, IsHorizontallyFlipped: true);
        VideoTransformState normalized = raw.Normalize();
        Assert.Equal(270, normalized.RotationDegrees);
        Assert.True(normalized.IsHorizontallyFlipped);

        VideoTransformState transformed = VideoTransformState.Default
            .RotateClockwise90()
            .ToggleHorizontalFlip()
            .WithAspectRatio(VideoAspectRatioPreset.Ratio21x9)
            .WithZoomMode(VideoZoomMode.Fill);

        Assert.False(transformed.IsDefault);
        Assert.Equal("90° · Mirror · 21:9 · Fill", transformed.FormatSummary());
        Assert.Equal("21:9", VideoTransformState.ToMpvAspectRatioOverride(VideoAspectRatioPreset.Ratio21x9));
        Assert.Equal("16:9", VideoTransformState.ToMpvAspectRatioOverride(VideoAspectRatioPreset.Ratio16x9));
        Assert.Equal("4:3", VideoTransformState.ToMpvAspectRatioOverride(VideoAspectRatioPreset.Ratio4x3));
        Assert.Equal("no", VideoTransformState.ToMpvAspectRatioOverride(VideoAspectRatioPreset.Auto));
        Assert.Equal(1.0, VideoTransformState.ToMpvPanscan(VideoZoomMode.Fill));
        Assert.Equal(0.0, VideoTransformState.ToMpvPanscan(VideoZoomMode.Fit));
    }

    [Fact]
    public void MpvHorizontalFlipShaderAndFrameStepCommandsAreGpuSafeAndArgvOnly()
    {
        Assert.Contains("//!HOOK MAIN", MpvOptionBuilder.HorizontalFlipShaderSource, StringComparison.Ordinal);
        Assert.Contains("//!BIND HOOKED", MpvOptionBuilder.HorizontalFlipShaderSource, StringComparison.Ordinal);
        Assert.Contains("1.0 - HOOKED_pos.x", MpvOptionBuilder.HorizontalFlipShaderSource, StringComparison.Ordinal);

        string shaderPath = @"C:\Temp\hflip.glsl";
        Assert.Equal(
            ["change-list", "glsl-shaders", "append", shaderPath],
            MpvOptionBuilder.BuildHorizontalFlipShaderCommandArgs(true, shaderPath));
        Assert.Equal(
            ["change-list", "glsl-shaders", "remove", shaderPath],
            MpvOptionBuilder.BuildHorizontalFlipShaderCommandArgs(false, shaderPath));
        Assert.Equal(["frame-step"], MpvOptionBuilder.BuildFrameStepCommandArgs(forward: true));
        Assert.Equal(["frame-back-step"], MpvOptionBuilder.BuildFrameStepCommandArgs(forward: false));
    }

    [Theory]
    [InlineData(@"D:\Subs\movie.srt")]
    [InlineData(@"D:\Subs\movie.ASS")]
    [InlineData(@"D:\Subs\movie.ssa")]
    [InlineData(@"D:\Subs\movie.vtt")]
    [InlineData(@"D:\Subs\movie.sub")]
    public void DroppedMediaClassifierDetectsSubtitlesOnlyDropsCaseInsensitively(string subtitlePath)
    {
        DroppedMediaClassification result = DroppedMediaClassifier.Classify([subtitlePath]);

        Assert.True(result.IsSubtitlesOnly);
        Assert.False(result.HasMedia);
        Assert.False(result.IsMixed);
        Assert.Single(result.SubtitlePaths);
    }

    [Fact]
    public void DroppedMediaClassifierHandlesMixedAndDuplicatePathsAndFormatsOsd()
    {
        DroppedMediaClassification result = DroppedMediaClassifier.Classify(
        [
            @"D:\Movies\film.mkv",
            @"D:\Movies\film.en.srt",
            @"D:\Movies\FILM.EN.SRT",
            @"D:\Movies\film.vi.ass",
            null,
            "   "
        ]);

        Assert.True(result.IsMixed);
        Assert.Single(result.MediaPaths);
        Assert.Equal(2, result.SubtitlePaths.Count);
        Assert.Equal(
            "Subtitle loaded: film.en.srt (+1)",
            DroppedMediaClassifier.FormatLoadedSubtitlesOsd(result.SubtitlePaths));
        Assert.Equal(
            "Subtitle loaded: film.en.srt",
            DroppedMediaClassifier.FormatLoadedSubtitlesOsd([@"D:\Movies\film.en.srt"]));
    }
}
