using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Styling;
using AvioX.App;
using AvioX.App.DesignSystem.Controls;
using AvioX.App.Views.Controls;
using AvioX.Core.Models;
using LiquidGlassAvaloniaUI;
using LiquidGlassAvaloniaUI.Geometry;
using Xunit;

namespace AvioX.Tests;

public sealed class LiquidGlassPerformanceTests
{
    [Fact]
    public void ProgramConfiguresAtLeast256MiBSkiaGpuResourceCache()
    {
        const long minExpectedBytes = 256L * 1024 * 1024;
        Assert.True(Program.SkiaMaxGpuResourceSizeBytes >= minExpectedBytes);

        string programPath = Path.Combine(FindRepoRoot(), "src", "AvioX.App", "Program.cs");
        string source = File.ReadAllText(programPath);
        Assert.Contains(".UseLiquidGlassDefaults(SkiaMaxGpuResourceSizeBytes)", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(GlassTransparencyMode.Clear, false, 0.0)]
    [InlineData(GlassTransparencyMode.Default, false, 8.0)]
    [InlineData(GlassTransparencyMode.Default, true, 12.0)]
    [InlineData(GlassTransparencyMode.Frosted, false, 40.0)]
    [InlineData(GlassTransparencyMode.Frosted, true, 40.0)]
    public void ApplyMonochromeCinemaParametersUsesZeroSmoothingAndBoundedRefractionDistance(
        GlassTransparencyMode mode,
        bool isLight,
        double expectedBlurRadius)
    {
        ThemeVariant theme = isLight ? ThemeVariant.Light : ThemeVariant.Dark;
        LiquidGlassContainer container = new() { MergeRadius = 0.0 };

        GlassSurface.ApplyMonochromeCinemaParameters(container, theme, mode);

        Assert.Equal(0.0, GlassSurface.DefaultCornerSmoothing);
        Assert.Equal(expectedBlurRadius, container.BlurRadius);
        Assert.True(container.RefractionDistance <= 0.06, $"RefractionDistance {container.RefractionDistance} exceeds compact halo bound.");
        Assert.Equal(0.0, container.ShadowIntensity);
        Assert.Equal(0.0, container.MergeRadius);
        Assert.True(container.BlurEdge);
    }

    [Fact]
    public void PlaybackIslandShapeDescriptorClampsPillRadiusAndDetectsExactCircle()
    {
        bool circleCreated = AvioPlaybackIsland.TryCreateShapeDescriptor(
            new Rect(0, 0, 44, 44),
            new CornerRadius(999),
            GlassSurface.DefaultCornerSmoothing,
            out LiquidGlassShapeDescriptor circle);

        Assert.True(circleCreated);
        Assert.Equal(22f, circle.CenterX, precision: 3);
        Assert.Equal(22f, circle.CenterY, precision: 3);
        Assert.Equal(22f, circle.HalfWidth, precision: 3);
        Assert.Equal(22f, circle.HalfHeight, precision: 3);
        Assert.Equal(22f, circle.Radius, precision: 3);
        Assert.True(circle.IsCircle);
        Assert.Equal(0f, circle.Smoothing, precision: 3);

        bool stadiumCreated = AvioPlaybackIsland.TryCreateShapeDescriptor(
            new Rect(52, 0, 142, 44),
            new CornerRadius(999),
            GlassSurface.DefaultCornerSmoothing,
            out LiquidGlassShapeDescriptor stadium);

        Assert.True(stadiumCreated);
        Assert.Equal(123f, stadium.CenterX, precision: 3);
        Assert.Equal(22f, stadium.CenterY, precision: 3);
        Assert.Equal(71f, stadium.HalfWidth, precision: 3);
        Assert.Equal(22f, stadium.HalfHeight, precision: 3);
        Assert.Equal(22f, stadium.Radius, precision: 3);
        Assert.False(stadium.IsCircle);
        Assert.Equal(0f, stadium.Smoothing, precision: 3);
        Assert.Equal(0f, stadium.CornerHorizontal.D, precision: 3);
        Assert.Equal(0f, stadium.CornerVertical.D, precision: 3);
    }

    [Fact]
    public void PlaybackIslandShapeEquivalenceDetectsVolumeExpansionAndPrevNextToggle()
    {
        Assert.True(AvioPlaybackIsland.TryCreateShapeDescriptor(new Rect(0, 0, 44, 44), new CornerRadius(999), 0.0, out LiquidGlassShapeDescriptor play));
        Assert.True(AvioPlaybackIsland.TryCreateShapeDescriptor(new Rect(52, 0, 44, 44), new CornerRadius(999), 0.0, out LiquidGlassShapeDescriptor volumeCollapsed));
        Assert.True(AvioPlaybackIsland.TryCreateShapeDescriptor(new Rect(52, 0, 142, 44), new CornerRadius(999), 0.0, out LiquidGlassShapeDescriptor volumeExpanded));

        Assert.True(AvioPlaybackIsland.AreShapesEquivalent([play, volumeCollapsed], [play, volumeCollapsed]));
        Assert.False(AvioPlaybackIsland.AreShapesEquivalent([play, volumeCollapsed], [play, volumeExpanded]));
        Assert.False(AvioPlaybackIsland.AreShapesEquivalent([play, volumeCollapsed], [play]));
    }

    [Fact]
    public void PlaybackIslandUsesSingleSharedContainerWithExternalBackdropPills()
    {
        string repoRoot = FindRepoRoot();
        string axaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "Views", "Controls", "AvioPlaybackIsland.axaml"));
        string codeBehind = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "Views", "Controls", "AvioPlaybackIsland.axaml.cs"));

        Assert.Contains("x:Name=\"SharedLiquidBackdropHost\"", axaml, StringComparison.Ordinal);
        int glassSurfaceCount = Regex.Count(axaml, @"<controls:GlassSurface\b");
        int externalBackdropCount = Regex.Count(axaml, @"UseExternalBackdrop=""True""");
        Assert.Equal(5, glassSurfaceCount);
        Assert.Equal(glassSurfaceCount, externalBackdropCount);

        Assert.Contains("new LiquidGlassContainer", codeBehind, StringComparison.Ordinal);
        Assert.Contains("MergeRadius = 0.0", codeBehind, StringComparison.Ordinal);
        Assert.Contains("container.CustomShapes =", codeBehind, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowAppliesParentTrueChildFalseOpacityHandlingForAllGlassFadeTargets()
    {
        string repoRoot = FindRepoRoot();
        string mainWindowAxaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "Views", "MainWindow.axaml"));
        string glassSurfaceAxaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "DesignSystem", "Controls", "GlassSurface.axaml"));

        // RootGrid must never enable RequiresFullOpacityHandling window-wide.
        Match rootGridTag = Regex.Match(mainWindowAxaml, @"<Grid\s+x:Name=""RootGrid""[^>]*>");
        Assert.True(rootGridTag.Success, "Could not locate RootGrid opening tag in MainWindow.axaml.");
        Assert.DoesNotContain("RequiresFullOpacityHandling", rootGridTag.Value, StringComparison.Ordinal);

        // Always-Opacity=1 parents must enable RequiresFullOpacityHandling="True" so Avalonia's
        // PreSubgraph PushOpacity (which runs before the child's PushRenderOptions) opens one
        // compact SaveLayer sized to the fading child during 0 < Opacity < 1.
        string[] parentHosts = ["GlassChromeHost", "TopLeftOverlayStack", "TransientPillsHost"];
        foreach (string hostName in parentHosts)
        {
            Match hostTag = Regex.Match(mainWindowAxaml, $@"<[A-Za-z0-9_:]+\s+x:Name=""{hostName}""[^>]*>");
            Assert.True(hostTag.Success, $"Could not locate {hostName} opening tag in MainWindow.axaml.");
            Assert.Contains("RenderOptions.RequiresFullOpacityHandling=\"True\"", hostTag.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("Opacity=", hostTag.Value, StringComparison.Ordinal);
        }

        // TransientPillsHost must remain click-through (no Background) while keeping default
        // IsHitTestVisible="True" so ResumePromptPill retains pointer hover and button clicks.
        Match transientPillsHostTag = Regex.Match(mainWindowAxaml, @"<Panel\s+x:Name=""TransientPillsHost""[^>]*>");
        Assert.True(transientPillsHostTag.Success, "Could not locate TransientPillsHost opening tag in MainWindow.axaml.");
        Assert.DoesNotContain("IsHitTestVisible=\"False\"", transientPillsHostTag.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Background=", transientPillsHostTag.Value, StringComparison.Ordinal);

        // Every opacity-animating glass target (plus non-fading StatsOverlay sibling) must reset
        // RequiresFullOpacityHandling="False" so steady-state Opacity==1 playback and inner subtree
        // descendants (e.g. disabled buttons, VolumeSliderHost) never trigger nested SaveLayers.
        string[] childTargets =
        [
            "TitleBarIsland",
            "PlaybackIsland",
            "PlaylistDrawer",
            "OverlayMenuSurface",
            "StatsOverlay",
            "PlaybackStatusPill",
            "HoldSpeedPill",
            "ResumePromptPill"
        ];
        foreach (string childName in childTargets)
        {
            Match childTag = Regex.Match(mainWindowAxaml, $@"<[A-Za-z0-9_:]+\s+x:Name=""{childName}""[^>]*>");
            Assert.True(childTag.Success, $"Could not locate {childName} opening tag in MainWindow.axaml.");
            Assert.Contains("RenderOptions.RequiresFullOpacityHandling=\"False\"", childTag.Value, StringComparison.Ordinal);
        }

        // GlassSurface template root must not set RequiresFullOpacityHandling="True" (ineffective
        // for GlassSurface.Opacity and forces nested SaveLayers on < 1 opacity child controls).
        Assert.DoesNotContain("RequiresFullOpacityHandling", glassSurfaceAxaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ColorsDefinesSinglePassMonochromeGlassShadow()
    {
        string repoRoot = FindRepoRoot();
        string colorsAxaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "DesignSystem", "Tokens", "Colors.axaml"));

        MatchCollection matches = Regex.Matches(colorsAxaml, @"<BoxShadows\s+x:Key=""GlassShadow"">([^<]+)</BoxShadows>");
        Assert.Equal(2, matches.Count);
        foreach (Match match in matches)
        {
            Assert.DoesNotContain(",", match.Groups[1].Value, StringComparison.Ordinal);
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "AvioX.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate AvioX.sln above test output directory.");
    }
}
