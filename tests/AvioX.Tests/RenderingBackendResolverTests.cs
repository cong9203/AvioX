using AvioX.Core.Models;
using Xunit;

namespace AvioX.Tests;

public sealed class RenderingBackendResolverTests
{
    [Theory]
    [InlineData("--backend=d3d11", RenderingBackend.Angle, RenderingBackend.D3D11)]
    [InlineData("--backend=D3D11", RenderingBackend.Wgl, RenderingBackend.D3D11)]
    [InlineData("--backend=angle", RenderingBackend.D3D11, RenderingBackend.Angle)]
    [InlineData("--backend=ANGLE", RenderingBackend.D3D11, RenderingBackend.Angle)]
    [InlineData("--backend=wgl", RenderingBackend.D3D11, RenderingBackend.Wgl)]
    [InlineData("  --backend= d3d11  ", RenderingBackend.Angle, RenderingBackend.D3D11)]
    public void ResolveParsesCliBackendFlagAndOverridesConfiguredBackend(
        string cliArg,
        RenderingBackend configuredBackend,
        RenderingBackend expectedBackend)
    {
        RenderingBackend resolved = RenderingBackendResolver.Resolve(
            ["C:\\Videos\\sample.mkv", cliArg, "--new-instance"],
            configuredBackend);

        Assert.Equal(expectedBackend, resolved);
    }

    [Theory]
    [InlineData(RenderingBackend.D3D11)]
    [InlineData(RenderingBackend.Angle)]
    [InlineData(RenderingBackend.Wgl)]
    public void ResolveFallsBackToConfiguredBackendWhenNoValidCliFlagPresent(RenderingBackend configuredBackend)
    {
        RenderingBackend resolved = RenderingBackendResolver.Resolve(
            ["--new-instance", "--backend=vulkan", "--backend=", "sample.mp4"],
            configuredBackend);

        Assert.Equal(configuredBackend, resolved);
    }

    [Fact]
    public void ResolveNormalizesInvalidConfiguredBackendToD3D11()
    {
        RenderingBackend resolved = RenderingBackendResolver.Resolve(
            Array.Empty<string>(),
            (RenderingBackend)999);

        Assert.Equal(RenderingBackend.D3D11, resolved);
    }

    [Theory]
    [InlineData(RenderingBackend.D3D11, "D3D11")]
    [InlineData(RenderingBackend.Angle, "ANGLE")]
    [InlineData(RenderingBackend.Wgl, "WGL")]
    [InlineData((RenderingBackend)999, "D3D11")]
    public void ToDisplayLabelFormatsExpectedStatsOverlayLabel(RenderingBackend backend, string expectedLabel)
    {
        Assert.Equal(expectedLabel, RenderingBackendResolver.ToDisplayLabel(backend));
    }
}
