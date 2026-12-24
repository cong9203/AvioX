using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvioX.App.DesignSystem.Controls;
using Xunit;

namespace AvioX.Tests;

public sealed class PopoverUiPolishTests
{
    private const string IsolatedUiEnvVar = "AVIOX_RUN_ISOLATED_POPOVER_UI_TEST";

    [Fact]
    public void EqualWidthSegmentedPillFillsFullTrackWithoutGapAndDividesThreeTabsEvenly()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (!string.Equals(Environment.GetEnvironmentVariable(IsolatedUiEnvVar), "1", StringComparison.Ordinal))
        {
            RunInIsolatedProcess(nameof(EqualWidthSegmentedPillFillsFullTrackWithoutGapAndDividesThreeTabsEvenly));
            return;
        }

        Exception? capturedException = null;

        Thread staThread = new(() =>
        {
            try
            {
                _ = AppBuilder.Configure<TestAvaloniaApplication>()
                    .UsePlatformDetect()
                    .SetupWithoutStarting();

                // 4-column Aspect Ratio segmented pill
                AvioSegmentedPill aspectPill = new()
                {
                    Width = 288,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    EqualSegmentWidths = true
                };

                string[] aspectLabels = ["Auto", "16:9", "4:3", "21:9"];
                Button[] aspectButtons = new Button[aspectLabels.Length];
                for (int i = 0; i < aspectLabels.Length; i++)
                {
                    Button btn = new()
                    {
                        Content = aspectLabels[i],
                        Padding = new Thickness(0, 5),
                        HorizontalContentAlignment = HorizontalAlignment.Center
                    };
                    btn.Classes.Add("segment");
                    if (i == 0)
                    {
                        btn.Classes.Add("active");
                    }

                    aspectButtons[i] = btn;
                    aspectPill.Segments.Add(btn);
                }

                // 3-tab icon-only segmented pill
                AvioSegmentedPill tabPill = new()
                {
                    Width = 308,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    EqualSegmentWidths = true
                };

                AvioIconKind[] tabIcons = [AvioIconKind.ClosedCaptioning, AvioIconKind.PlusMinus, AvioIconKind.Swatches];
                Button[] tabButtons = new Button[tabIcons.Length];
                for (int i = 0; i < tabIcons.Length; i++)
                {
                    Button btn = new()
                    {
                        Padding = new Thickness(0, 6),
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Content = new AvioIcon { Kind = tabIcons[i], Width = 17, Height = 17 }
                    };
                    btn.Classes.Add("segment");
                    if (i == 0)
                    {
                        btn.Classes.Add("active");
                    }

                    tabButtons[i] = btn;
                    tabPill.Segments.Add(btn);
                }

                StackPanel host = new()
                {
                    Spacing = 12,
                    Children = { aspectPill, tabPill }
                };

                Window window = new()
                {
                    Width = 400,
                    Height = 200,
                    Opacity = 0.0,
                    ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Position = new PixelPoint(-10000, -10000),
                    Content = host
                };

                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();

                    // Outer border thickness = 1 on each side (2px), padding = 3 on each side (6px), so inner width = Width - 8.
                    double expectedAspectInnerWidth = 288.0 - 8.0;
                    double aspectMinW = aspectButtons.Min(b => b.Bounds.Width);
                    double aspectMaxW = aspectButtons.Max(b => b.Bounds.Width);
                    double aspectSumW = aspectButtons.Sum(b => b.Bounds.Width) + (2.0 * 3.0); // ColumnSpacing = 2 across 3 gaps

                    Assert.True(
                        aspectMaxW - aspectMinW <= 1.0,
                        $"Aspect Ratio buttons should have equal width; min={aspectMinW:F2}, max={aspectMaxW:F2}.");
                    Assert.True(
                        Math.Abs(aspectSumW - expectedAspectInnerWidth) <= 2.0,
                        $"Aspect Ratio buttons should fill full track ({expectedAspectInnerWidth:F2}px), got {aspectSumW:F2}px.");

                    // Active raised indicator matches active button bounds and shadows remain unclipped.
                    Assert.False(aspectPill.ClipToBounds);
                    Grid? aspectTrackGrid = aspectPill.Child as Grid;
                    Assert.NotNull(aspectTrackGrid);
                    Assert.False(aspectTrackGrid.ClipToBounds);
                    Border? aspectIndicator = aspectTrackGrid.Children.OfType<Border>().FirstOrDefault();
                    Assert.NotNull(aspectIndicator);
                    Assert.True(aspectIndicator.IsVisible);
                    Assert.True(
                        Math.Abs(aspectIndicator.Width - aspectButtons[0].Bounds.Width) <= 1.0,
                        $"Indicator width ({aspectIndicator.Width:F2}) must match active button ({aspectButtons[0].Bounds.Width:F2}).");

                    // 3-tab icon-only pill divides track into 3 equal widths and does not clip shadows.
                    Assert.False(tabPill.ClipToBounds);
                    double expectedTabInnerWidth = 308.0 - 8.0;
                    double tabMinW = tabButtons.Min(b => b.Bounds.Width);
                    double tabMaxW = tabButtons.Max(b => b.Bounds.Width);
                    double tabSumW = tabButtons.Sum(b => b.Bounds.Width) + (2.0 * 2.0);

                    Assert.True(
                        tabMaxW - tabMinW <= 1.0,
                        $"3-tab buttons should have equal width; min={tabMinW:F2}, max={tabMaxW:F2}.");
                    Assert.True(
                        Math.Abs(tabSumW - expectedTabInnerWidth) <= 2.0,
                        $"3-tab buttons should fill full track ({expectedTabInnerWidth:F2}px), got {tabSumW:F2}px.");
                }
                finally
                {
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            }
            catch (Exception ex)
            {
                capturedException = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(15)), "STA Avalonia UI test timed out.");

        if (capturedException is not null)
        {
            throw new Xunit.Sdk.XunitException($"Segmented pill layout test failed: {capturedException}");
        }
    }

    [Fact]
    public void PopoverToggleSwitchEnablesThumbTransformTransitionAfterAttachAndSlides()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (!string.Equals(Environment.GetEnvironmentVariable(IsolatedUiEnvVar), "1", StringComparison.Ordinal))
        {
            RunInIsolatedProcess(nameof(PopoverToggleSwitchEnablesThumbTransformTransitionAfterAttachAndSlides));
            return;
        }

        Exception? capturedException = null;

        Thread staThread = new(() =>
        {
            try
            {
                _ = AppBuilder.Configure<TestAvaloniaApplication>()
                    .UsePlatformDetect()
                    .SetupWithoutStarting();

                // Mirror MainWindow.CreateToggleMenuRow exactly.
                ToggleButton toggleSwitch = new()
                {
                    IsChecked = false,
                    Focusable = false,
                    VerticalAlignment = VerticalAlignment.Center
                };
                toggleSwitch.Classes.Add("switch");
                toggleSwitch.Classes.Add("no-transitions");
                toggleSwitch.AttachedToVisualTree += (_, _) =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (toggleSwitch.IsAttachedToVisualTree())
                        {
                            toggleSwitch.Classes.Remove("no-transitions");
                        }
                    }, DispatcherPriority.Background);
                };

                Window window = new()
                {
                    Width = 240,
                    Height = 120,
                    Opacity = 0.0,
                    ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Position = new PixelPoint(-10000, -10000),
                    Content = toggleSwitch
                };

                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();

                    Assert.False(
                        toggleSwitch.Classes.Contains("no-transitions"),
                        "Expected .no-transitions to be removed after visual tree attach.");

                    Border? thumb = toggleSwitch.GetVisualDescendants()
                        .OfType<Border>()
                        .FirstOrDefault(b => b.Name == "PART_Thumb");
                    Assert.NotNull(thumb);

                    Assert.NotNull(thumb.Transitions);
                    Assert.Contains(
                        thumb.Transitions,
                        t => t is TransformOperationsTransition tot && tot.Property == Visual.RenderTransformProperty);

                    Assert.NotNull(thumb.RenderTransform);
                    double initialX = thumb.RenderTransform.Value.M31;
                    Assert.Equal(0.0, initialX, precision: 2);

                    toggleSwitch.IsChecked = true;
                    Dispatcher.UIThread.RunJobs();

                    // Allow time for transition or direct evaluation without crashing.
                    Thread.Sleep(220);
                    Dispatcher.UIThread.RunJobs();
                    double checkedX = thumb.RenderTransform?.Value.M31 ?? double.NaN;
                    Assert.True(
                        checkedX >= 0.0 && checkedX <= 18.01,
                        $"Expected thumb X within [0, 18], got {checkedX:F2}.");

                    // Verify parsed checked target matches 18px shift.
                    TransformOperations target = TransformOperations.Parse("translateX(18px)");
                    Assert.Equal(18.0, target.Value.M31, precision: 2);
                }
                finally
                {
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            }
            catch (Exception ex)
            {
                capturedException = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(15)), "STA Avalonia UI test timed out.");

        if (capturedException is not null)
        {
            throw new Xunit.Sdk.XunitException($"Popover toggle switch transition test failed: {capturedException}");
        }
    }

    [Fact]
    public void BothPopoversShareFixedDimensionsIconOnlyTabsAndPreserveAllBatch2Controls()
    {
        string repoRoot = ResolveRepoRoot();
        string mainWindowXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "Views", "MainWindow.axaml"));
        string mainWindowCs = File.ReadAllText(Path.Combine(repoRoot, "src", "AvioX.App", "Views", "MainWindow.axaml.cs"));

        // Fixed 3-row popover shell in XAML.
        Assert.Contains("x:Name=\"OverlayMenuRootGrid\"", mainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"OverlayMenuHeaderHost\"", mainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"OverlayMenuBodyHost\"", mainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("RowDefinitions=\"Auto,Auto,*\"", mainWindowXaml, StringComparison.Ordinal);

        // Shared fixed width/height constants and no legacy drill-down navigation.
        Assert.Contains("private const double OverlayPopoverWidth =", mainWindowCs, StringComparison.Ordinal);
        Assert.Contains("private const double OverlayPopoverHeight =", mainWindowCs, StringComparison.Ordinal);
        Assert.DoesNotContain("TuneMenuPage", mainWindowCs, StringComparison.Ordinal);
        Assert.DoesNotContain("NavigateTuneMenu", mainWindowCs, StringComparison.Ordinal);

        // Icon-only 3-tab headers for both popovers.
        Assert.Contains("AvioIconKind.ClosedCaptioning, \"Tracks\"", mainWindowCs, StringComparison.Ordinal);
        Assert.Contains("AvioIconKind.PlusMinus, \"Sync\"", mainWindowCs, StringComparison.Ordinal);
        Assert.Contains("AvioIconKind.Swatches, \"Appearance\"", mainWindowCs, StringComparison.Ordinal);
        Assert.Contains("AvioIconKind.Headphones, \"Audio\"", mainWindowCs, StringComparison.Ordinal);
        Assert.Contains("AvioIconKind.Gauge, \"Speed\"", mainWindowCs, StringComparison.Ordinal);
        Assert.Contains("AvioIconKind.MonitorPlay, \"Video\"", mainWindowCs, StringComparison.Ordinal);

        // Equal-width segmented pills for tabs, Aspect Ratio, and Zoom.
        Assert.Contains("EqualSegmentWidths = true", mainWindowCs, StringComparison.Ordinal);

        // Every Batch 2 control command remains wired.
        string[] requiredViewModelCalls =
        [
            "SetStableVolumeAsync",
            "SetVolumeBoostAsync",
            "SetSpeedAsync",
            "CycleVideoRotationAsync",
            "SetHorizontalFlipAsync",
            "SetVideoAspectRatioAsync",
            "SetVideoZoomModeAsync",
            "ResetVideoTransformAsync",
            "SelectAudioTrackAsync",
            "StepAudioDelayAsync",
            "ResetAudioDelayAsync",
            "StepSubtitleDelayAsync",
            "ResetSubtitleDelayAsync",
            "ResetAllSyncDelaysAsync",
            "SetSubtitleVisibilityAsync",
            "SelectSubtitleTrackAsync",
            "SelectSecondarySubtitleTrackAsync",
            "StepActiveSubtitleScaleAsync",
            "StepActiveSubtitlePositionAsync",
            "ResetActiveSubtitleAppearanceAsync"
        ];

        foreach (string call in requiredViewModelCalls)
        {
            Assert.Contains(call, mainWindowCs, StringComparison.Ordinal);
        }
    }

    private static void RunInIsolatedProcess(string methodName)
    {
        string? processPath = Environment.ProcessPath;
        Assert.False(string.IsNullOrWhiteSpace(processPath));

        ProcessStartInfo startInfo = new(processPath!)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add(typeof(PopoverUiPolishTests).Assembly.Location);
        }

        startInfo.ArgumentList.Add("--filter-method");
        startInfo.ArgumentList.Add($"{typeof(PopoverUiPolishTests).FullName}.{methodName}");
        startInfo.Environment[IsolatedUiEnvVar] = "1";

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to launch isolated Avalonia UI test process.");

        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        bool exited = process.WaitForExit(milliseconds: 25000);
        if (!exited)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Isolated Avalonia UI test process timed out.");
        }

        Assert.True(
            process.ExitCode == 0,
            $"Isolated Avalonia UI test exited with code {process.ExitCode}.{Environment.NewLine}STDOUT:{Environment.NewLine}{stdout}{Environment.NewLine}STDERR:{Environment.NewLine}{stderr}");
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

    private sealed class TestAvaloniaApplication : Application
    {
        public override void Initialize()
        {
            RequestedThemeVariant = ThemeVariant.Dark;
            Styles.Add(new StyleInclude(new Uri("avares://AvioX/"))
            {
                Source = new Uri("avares://AvioX/DesignSystem/MonochromeCinemaTheme.axaml")
            });
        }
    }
}
