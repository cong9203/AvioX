using AvioX.Core.Abstractions;
using Xunit;

namespace AvioX.Tests;

public sealed class MediaSourceTests
{
    [Fact]
    public void LocalFileSourceNormalizesPathAndSetsMetadata()
    {
        string samplePath = Path.Combine(Path.GetTempPath(), "AvioXSample", "movie.mkv");
        LocalFileSource source = new(samplePath);

        Assert.True(source.IsLocalFile);
        Assert.Equal("movie.mkv", source.DisplayName);
        Assert.Equal(Path.GetFullPath(samplePath), source.FilePath);
        Assert.Equal(Path.GetFullPath(samplePath).ToUpperInvariant(), source.SourceKey);
        Assert.True(source.Uri.IsFile);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void LocalFileSourceRejectsBlankPaths(string invalidPath)
    {
        Assert.Throws<ArgumentException>(() => new LocalFileSource(invalidPath));
    }

    [Fact]
    public void LocalFileSourceRejectsDirectoryPathWithTrailingSeparator()
    {
        string dirPath = Path.GetTempPath();
        Assert.Throws<ArgumentException>(() => new LocalFileSource(dirPath));
    }

    [Theory]
    [InlineData("https://example.com/media/trailer.mp4", "trailer.mp4")]
    [InlineData("http://localhost:8080/live/stream.m3u8", "stream.m3u8")]
    [InlineData("rtsp://127.0.0.1:554/camera1", "camera1")]
    [InlineData("rtmp://live.example.com/app/key", "key")]
    public void StreamUrlSourceAcceptsSupportedSchemes(string url, string expectedDisplayName)
    {
        StreamUrlSource source = new(url);

        Assert.False(source.IsLocalFile);
        Assert.Equal(expectedDisplayName, source.DisplayName);
        Assert.Equal(new Uri(url).AbsoluteUri, source.SourceKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-uri")]
    [InlineData("file:///C:/video.mkv")]
    [InlineData("ftp://example.com/video.mkv")]
    public void StreamUrlSourceRejectsInvalidOrUnsupportedUrls(string invalidUrl)
    {
        Assert.Throws<ArgumentException>(() => new StreamUrlSource(invalidUrl));
    }
}
