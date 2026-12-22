using AvioX.Core.Formatting;
using Xunit;

namespace AvioX.Tests;

public sealed class MpvVersionFormatterTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("mpv 0.39.0", "0.39.0")]
    [InlineData("mpv v0.40.0-62-gabcdef0", "0.40.0")]
    [InlineData("mpv 0.39.0-20250101-git-1234567 Copyright (C) 2000-2025", "0.39.0")]
    [InlineData("v0.38.0", "0.38.0")]
    public void FormatVersionNormalizesRawMpvVersionStrings(string? raw, string? expected)
    {
        Assert.Equal(expected, MpvVersionFormatter.FormatVersion(raw));
    }

    [Theory]
    [InlineData(null, "libmpv: unavailable")]
    [InlineData("", "libmpv: unavailable")]
    [InlineData("0.39.0", "libmpv: 0.39.0")]
    public void FormatBadgeLabelFormatsCleanLibMpvBadge(string? version, string expected)
    {
        Assert.Equal(expected, MpvVersionFormatter.FormatBadgeLabel(version));
    }
}
