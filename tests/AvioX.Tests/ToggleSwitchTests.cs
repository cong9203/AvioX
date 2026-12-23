using Avalonia.Media.Transformation;
using Xunit;

namespace AvioX.Tests;

public sealed class ToggleSwitchTests
{
    [Fact]
    public void TransformOperationsParseTranslateXProducesExpectedHorizontalOffset()
    {
        TransformOperations zero = TransformOperations.Parse("translateX(0px)");
        TransformOperations shifted = TransformOperations.Parse("translateX(18px)");

        Assert.Equal(0.0, zero.Value.M31, precision: 3);
        Assert.Equal(18.0, shifted.Value.M31, precision: 3);

        TransformOperations mid = TransformOperations.Interpolate(zero, shifted, 0.5);
        Assert.Equal(9.0, mid.Value.M31, precision: 3);
    }

    [Fact]
    public void GlobalThemeDoesNotAttachBorderTransformAnimatorAndToggleSwitchDefinesThumbSlide()
    {
        string repoRoot = ResolveRepoRoot();
        string themeXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "DesignSystem", "MonochromeCinemaTheme.axaml"));
        string toggleXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "DesignSystem", "Controls", "ToggleButton.axaml"));

        // Global Border.indeterminate-bar animation stamps a LocalValue TransformGroup onto every Border,
        // overriding Style RenderTransform setters on ToggleButton.switch PART_Thumb.
        Assert.DoesNotContain("Border.indeterminate-bar", themeXaml, StringComparison.Ordinal);

        Assert.Contains("TransformOperationsTransition", toggleXaml, StringComparison.Ordinal);
        Assert.Contains("translateX(0px)", toggleXaml, StringComparison.Ordinal);
        Assert.Contains("translateX(18px)", toggleXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsOverlayScopesIndeterminateAnimationAndPolishesLayoutHierarchy()
    {
        string repoRoot = ResolveRepoRoot();
        string settingsXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "Views", "Controls", "AvioSettingsOverlay.axaml"));

        Assert.Contains("<Border.Styles>", settingsXaml, StringComparison.Ordinal);
        Assert.Contains("Border.indeterminate-bar", settingsXaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"Appearance\"", settingsXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("<!-- Section: Updates -->", settingsXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("<!-- Section: Reset -->", settingsXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("<!-- Section: Links -->", settingsXaml, StringComparison.Ordinal);
    }

    private static string ResolveRepoRoot()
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

        throw new DirectoryNotFoundException("Could not locate AvioX.sln from test base directory.");
    }
}
