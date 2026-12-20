using System.Globalization;
using AvioX.Core.Playlist;
using Xunit;

namespace AvioX.Tests;

public sealed class NaturalStringComparerTests
{
    [Fact]
    public void CompareOrdersNumericSegmentsNaturally()
    {
        string[] input =
        [
            "Episode 10.mkv",
            "Episode 2.mkv",
            "Episode 1.mkv",
            "Episode 20.mkv",
            "Episode 3.mkv"
        ];

        Array.Sort(input, NaturalStringComparer.Instance);

        Assert.Equal(
            ["Episode 1.mkv", "Episode 2.mkv", "Episode 3.mkv", "Episode 10.mkv", "Episode 20.mkv"],
            input);
    }

    [Fact]
    public void CompareHandlesLeadingZerosAndCaseInsensitivity()
    {
        NaturalStringComparer comparer = new(CultureInfo.InvariantCulture);
        string[] input =
        [
            "video_010.mp4",
            "Video_2.mp4",
            "video_02.mp4",
            "VIDEO_1.mp4"
        ];

        Array.Sort(input, comparer);

        Assert.Equal(
            ["VIDEO_1.mp4", "Video_2.mp4", "video_02.mp4", "video_010.mp4"],
            input);
    }

    [Fact]
    public void CompareHandlesVietnameseAndUnicodeFilenames()
    {
        NaturalStringComparer comparer = new(CultureInfo.GetCultureInfo("vi-VN"));
        string[] input =
        [
            "Tập 10 - Kết thúc.mkv",
            "Tập 2 - Khởi đầu.mkv",
            "Tập 1 - Mở màn.mkv",
            "Tập 12 - Ngoại truyện.mkv"
        ];

        Array.Sort(input, comparer);

        Assert.Equal(
            [
                "Tập 1 - Mở màn.mkv",
                "Tập 2 - Khởi đầu.mkv",
                "Tập 10 - Kết thúc.mkv",
                "Tập 12 - Ngoại truyện.mkv"
            ],
            input);
    }
}
