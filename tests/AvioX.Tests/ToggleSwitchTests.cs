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

    [Fact]
    public void PopoverTogglesSuppressInitialTransitionsOnlyUntilAttachedAndRefreshInPlace()
    {
        string repoRoot = ResolveRepoRoot();
        string mainWindowCs = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "Views", "MainWindow.axaml.cs"));

        Assert.Contains("toggleSwitch.Classes.Add(\"no-transitions\")", mainWindowCs, StringComparison.Ordinal);
        Assert.Contains("toggleSwitch.Classes.Remove(\"no-transitions\")", mainWindowCs, StringComparison.Ordinal);
        Assert.Contains("_refreshActiveOverlayMenu?.Invoke();", mainWindowCs, StringComparison.Ordinal);

        // OnViewModelSubtitleStateChanged must never rebuild the full popover visual tree.
        int handlerStart = mainWindowCs.IndexOf("private void OnViewModelSubtitleStateChanged", StringComparison.Ordinal);
        Assert.True(handlerStart >= 0, "Expected OnViewModelSubtitleStateChanged handler.");
        int handlerEnd = mainWindowCs.IndexOf("private static AvioIconKind ResolveVolumeOsdIcon", handlerStart, StringComparison.Ordinal);
        Assert.True(handlerEnd > handlerStart, "Could not locate end of OnViewModelSubtitleStateChanged.");
        string handlerBody = mainWindowCs[handlerStart..handlerEnd];
        Assert.DoesNotContain("BuildSubtitleOverlayMenu(", handlerBody, StringComparison.Ordinal);
    }

    [Fact]
    public void ButtonAndColorTokensDefineFlatMonochromeSegmentedPillsAndInteractiveStates()
    {
        string repoRoot = ResolveRepoRoot();
        string colorsXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "DesignSystem", "Tokens", "Colors.axaml"));
        string buttonXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "DesignSystem", "Controls", "Button.axaml"));
        string settingsXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "Views", "Controls", "AvioSettingsOverlay.axaml"));

        string[] requiredTokens =
        [
            "SegmentedTrackBackgroundBrush",
            "SegmentedTrackBorderBrush",
            "SegmentedActiveBackgroundBrush",
            "SegmentedActiveBorderBrush",
            "SegmentedActiveShadow",
            "SegmentedHoverBrush",
            "StepperBackgroundBrush",
            "StepperHoverBackgroundBrush",
            "StepperPressedBackgroundBrush",
            "StepperHoverBorderBrush",
            "StepperPressedBorderBrush"
        ];

        foreach (string token in requiredTokens)
        {
            int first = colorsXaml.IndexOf(token, StringComparison.Ordinal);
            Assert.True(first >= 0, $"Missing Dark theme token '{token}'.");
            int second = colorsXaml.IndexOf(token, first + token.Length, StringComparison.Ordinal);
            Assert.True(second > first, $"Missing Light theme token '{token}'.");
        }

        // Keep segmented pills clean and flat (iOS/macOS style): solid fills, zero inset/carved shadows.
        Assert.Contains("SolidColorBrush x:Key=\"SegmentedTrackBackgroundBrush\"", colorsXaml, StringComparison.Ordinal);
        Assert.Contains("SolidColorBrush x:Key=\"SegmentedActiveBackgroundBrush\"", colorsXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("SegmentedTrackShadow", colorsXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("inset ", colorsXaml, StringComparison.Ordinal);

        Assert.Contains("^.segment:pointerover", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.segment:pressed", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.stepper:pointerover", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.stepper:pressed", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.stepper:disabled", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.reset-action:pointerover", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.reset-action:pressed", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.reset-action:disabled", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.reset-pill:pointerover", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.reset-pill:pressed", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("^.reset-pill:disabled", buttonXaml, StringComparison.Ordinal);
        Assert.Contains("Classes=\"pill reset-pill\"", settingsXaml, StringComparison.Ordinal);

        // Enforce Monochrome Cinema discipline: only approved neutral grays/black/white plus the two semantic reds.
        string[] forbiddenAccents = ["#3B82F6", "#2563EB", "#6366F1", "#8B5CF6", "#10B981", "#22C55E", "#F59E0B", "#F97316", "#06B6D4"];
        foreach (string hex in forbiddenAccents)
        {
            Assert.DoesNotContain(hex, colorsXaml, StringComparison.OrdinalIgnoreCase);
        }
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
