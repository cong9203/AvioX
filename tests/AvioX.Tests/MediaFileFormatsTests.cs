using AvioX.Core.Formatting;
using Xunit;

namespace AvioX.Tests;

public sealed class MediaFileFormatsTests
{
    [Theory]
    [InlineData("movie.srt", true)]
    [InlineData("anime.ASS", true)]
    [InlineData("subtitles.vtt", true)]
    [InlineData("video.mkv", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSubtitleFileClassifiesExtensions(string? path, bool expected)
    {
        Assert.Equal(expected, MediaFileFormats.IsSubtitleFile(path));
    }

    [Theory]
    [InlineData("movie.mkv", true)]
    [InlineData("clip.MP4", true)]
    [InlineData("stream.webm", true)]
    [InlineData("notes.txt", false)]
    [InlineData("movie.srt", false)]
    public void IsVideoFileClassifiesExtensions(string? path, bool expected)
    {
        Assert.Equal(expected, MediaFileFormats.IsVideoFile(path));
    }
}
