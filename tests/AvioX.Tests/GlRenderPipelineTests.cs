using Avalonia.OpenGL;
using AvioX.App.Controls;
using Xunit;

namespace AvioX.Tests;

public sealed class GlRenderPipelineTests
{
    [Fact]
    public void CapabilitiesAngleOpenGlEs30EnablesPboUnpackAndBlit()
    {
        GlRenderCapabilities caps = GlRenderCapabilities.FromVersion(new GlVersion(GlProfileType.OpenGLES, 3, 0));

        Assert.True(caps.IsOpenGlEs);
        Assert.True(caps.SupportsPixelUnpackBuffer);
        Assert.True(caps.SupportsUnpackRowAndSkip);
        Assert.True(caps.SupportsBlitFramebuffer);
    }

    [Fact]
    public void CapabilitiesOpenGlEs20DisablesEs3OnlyFeaturesAndUsesQuadFallback()
    {
        GlRenderCapabilities caps = GlRenderCapabilities.FromVersion(new GlVersion(GlProfileType.OpenGLES, 2, 0));

        Assert.True(caps.IsOpenGlEs);
        Assert.False(caps.SupportsPixelUnpackBuffer);
        Assert.False(caps.SupportsUnpackRowAndSkip);
        Assert.False(caps.SupportsBlitFramebuffer);
    }

    [Fact]
    public void CapabilitiesWglDesktopGl46EnablesAllFeatures()
    {
        GlRenderCapabilities caps = GlRenderCapabilities.FromVersion(new GlVersion(GlProfileType.OpenGL, 4, 6));

        Assert.False(caps.IsOpenGlEs);
        Assert.True(caps.SupportsPixelUnpackBuffer);
        Assert.True(caps.SupportsUnpackRowAndSkip);
        Assert.True(caps.SupportsBlitFramebuffer);
    }

    [Fact]
    public void CapabilitiesDesktopGl21EnablesUnpackAndPboButFallsBackFromBlit()
    {
        GlRenderCapabilities caps = GlRenderCapabilities.FromVersion(new GlVersion(GlProfileType.OpenGL, 2, 1));

        Assert.False(caps.IsOpenGlEs);
        Assert.True(caps.SupportsPixelUnpackBuffer);
        Assert.True(caps.SupportsUnpackRowAndSkip);
        Assert.False(caps.SupportsBlitFramebuffer);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, true, true)]
    public void MpvRenderDecisionOnlyInvokesMpvWhenFrameUpdateResizeOrRedrawRequested(
        bool mpvHasFrameUpdate,
        bool offscreenFboRecreated,
        bool explicitRedrawRequested,
        bool expected)
    {
        bool result = MpvRenderDecision.ShouldInvokeMpvRender(
            mpvHasFrameUpdate,
            offscreenFboRecreated,
            explicitRedrawRequested);

        Assert.Equal(expected, result);
    }
}
