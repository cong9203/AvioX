using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvioX.App.DesignSystem.Controls;
using AvioX.App.ViewModels;
using AvioX.App.Views.Controls;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using Xunit;

namespace AvioX.Tests;

public sealed class ComboBoxOverlayPopupTests
{
    private const string IsolatedUiEnvVar = "AVIOX_RUN_ISOLATED_COMBOBOX_UI_TEST";

    [Fact]
    public void ResumePlaybackComboBoxOpensInOverlayLayerWithoutThrowingAndUpdatesSettingsViewModel()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (!string.Equals(Environment.GetEnvironmentVariable(IsolatedUiEnvVar), "1", StringComparison.Ordinal))
        {
            RunInIsolatedProcess(nameof(ResumePlaybackComboBoxOpensInOverlayLayerWithoutThrowingAndUpdatesSettingsViewModel));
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

                InMemorySettingsStore store = new(AppSettings.Default);
                using SettingsViewModel vm = new(store);
                using AvioSettingsOverlay settingsOverlay = new();

                Window window = new()
                {
                    Width = 900,
                    Height = 640,
                    Opacity = 0.0,
                    ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Position = new PixelPoint(-10000, -10000),
                    Content = settingsOverlay
                };

                try
                {
                    window.Show();
                    settingsOverlay.Open(vm);
                    Dispatcher.UIThread.RunJobs();

                    ComboBox? comboBox = settingsOverlay.FindControl<ComboBox>("ResumePlaybackComboBox");
                    Assert.NotNull(comboBox);

                    OverlayLayer? overlayLayer = OverlayLayer.GetOverlayLayer(comboBox);
                    Assert.NotNull(overlayLayer);

                    // Opening the ShouldUseOverlayLayer="True" popup must not throw InvalidOperationException.
                    comboBox.IsDropDownOpen = true;
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(comboBox.IsDropDownOpen);

                    Popup? popup = comboBox.GetVisualDescendants().OfType<Popup>().FirstOrDefault();
                    Assert.NotNull(popup);
                    Assert.True(popup.IsOpen);
                    Assert.True(popup.IsUsingOverlayLayer);
                    Assert.True(AvioPopupAnimation.GetAnimateOpen(popup));

                    // Verify OverlayPopupHost is unclipped & transparent (zero square corner shadow artifacts)
                    // and PopupBorder renders with a 100% opaque solid monochrome background.
                    Border? popupBorder = popup.Child as Border;
                    Assert.NotNull(popupBorder);
                    Assert.IsType<TransformGroup>(popupBorder.RenderTransform);
                    ISolidColorBrush? solidBg = popupBorder.Background as ISolidColorBrush;
                    Assert.NotNull(solidBg);
                    Assert.Equal(byte.MaxValue, solidBg.Color.A);

                    OverlayPopupHost? popupHost = popupBorder.FindAncestorOfType<OverlayPopupHost>();
                    Assert.NotNull(popupHost);
                    Assert.False(popupHost.ClipToBounds);
                    Assert.Equal(Brushes.Transparent, popupHost.Background);

                    // Escape closes the open dropdown first without dismissing the Settings overlay.
                    Assert.True(settingsOverlay.TryHandleEscape());
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(comboBox.IsDropDownOpen);

                    // Re-open dropdown and select Off, Auto, Ask -> updates SettingsViewModel.ResumePlayback.
                    comboBox.IsDropDownOpen = true;
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(comboBox.IsDropDownOpen);

                    comboBox.SelectedIndex = 0;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(ResumePlaybackMode.Off, vm.ResumePlayback);
                    Assert.Equal(ResumePlaybackMode.Off, store.Current.ResumePlayback);

                    comboBox.SelectedIndex = 2;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(ResumePlaybackMode.Auto, vm.ResumePlayback);
                    Assert.Equal(ResumePlaybackMode.Auto, store.Current.ResumePlayback);

                    comboBox.SelectedIndex = 1;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(ResumePlaybackMode.Ask, vm.ResumePlayback);
                    Assert.Equal(ResumePlaybackMode.Ask, store.Current.ResumePlayback);

                    comboBox.IsDropDownOpen = false;
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(comboBox.IsDropDownOpen);
                    Assert.Equal(1.0, popupBorder.Opacity, precision: 3);
                }
                finally
                {
                    settingsOverlay.Close(immediate: true);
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
            throw new Xunit.Sdk.XunitException($"ComboBox overlay popup test failed: {capturedException}");
        }
    }

    [Fact]
    public void ResumePlaybackComboBoxDoesNotJumpScrolledSettingsScrollViewer()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (!string.Equals(Environment.GetEnvironmentVariable(IsolatedUiEnvVar), "1", StringComparison.Ordinal))
        {
            RunInIsolatedProcess(nameof(ResumePlaybackComboBoxDoesNotJumpScrolledSettingsScrollViewer));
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

                InMemorySettingsStore store = new(AppSettings.Default);
                using SettingsViewModel vm = new(store);
                using AvioSettingsOverlay settingsOverlay = new();

                // Size the Window so the General tab ScrollViewer is scrollable.
                Window window = new()
                {
                    Width = 860,
                    Height = 460,
                    Opacity = 0.0,
                    ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Position = new PixelPoint(-10000, -10000),
                    Content = settingsOverlay
                };

                try
                {
                    window.Show();
                    settingsOverlay.Open(vm);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();

                    ComboBox? comboBox = settingsOverlay.FindControl<ComboBox>("ResumePlaybackComboBox");
                    Assert.NotNull(comboBox);

                    ScrollViewer? scrollViewer = comboBox.FindAncestorOfType<ScrollViewer>();
                    Assert.NotNull(scrollViewer);
                    Assert.True(
                        scrollViewer.Extent.Height > scrollViewer.Viewport.Height + 40.0,
                        $"Expected General tab ScrollViewer to be scrollable (Extent={scrollViewer.Extent.Height}, Viewport={scrollViewer.Viewport.Height}).");

                    // Scroll down to a non-zero Offset.Y where ResumePlaybackComboBox is visible in the viewport.
                    double targetOffsetY = Math.Min(120.0, Math.Max(40.0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height));
                    scrollViewer.Offset = new Vector(0.0, targetOffsetY);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();

                    double offsetBeforeOpen = scrollViewer.Offset.Y;
                    Assert.True(offsetBeforeOpen >= 40.0, $"Expected non-zero scroll offset before opening ComboBox, got {offsetBeforeOpen}.");

                    // Open the dropdown and flush layout/dispatcher frames.
                    comboBox.IsDropDownOpen = true;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();

                    double offsetAfterOpen = scrollViewer.Offset.Y;
                    Assert.True(
                        Math.Abs(offsetAfterOpen - offsetBeforeOpen) <= 0.5,
                        $"ScrollViewer jumped when opening ComboBox! Before={offsetBeforeOpen:F2}, After={offsetAfterOpen:F2}.");

                    Popup? popup = comboBox.GetVisualDescendants().OfType<Popup>().FirstOrDefault();
                    Assert.NotNull(popup);
                    Assert.True(popup.IsOpen);

                    Border? popupBorder = popup.Child as Border;
                    Assert.NotNull(popupBorder);

                    Point? comboBottomLeft = comboBox.TranslatePoint(new Point(0.0, comboBox.Bounds.Height), window);
                    Point? popupTopLeft = popupBorder.TranslatePoint(new Point(0.0, 0.0), window);
                    Assert.NotNull(comboBottomLeft);
                    Assert.NotNull(popupTopLeft);
                    Assert.True(
                        popupTopLeft.Value.Y >= comboBottomLeft.Value.Y - 1.0,
                        $"Expected popup top ({popupTopLeft.Value.Y:F2}) to sit below ComboBox bottom ({comboBottomLeft.Value.Y:F2}).");

                    // Scrolling the outer Settings ScrollViewer while dropdown is open must close the dropdown cleanly.
                    scrollViewer.Offset = new Vector(0.0, Math.Max(0.0, offsetBeforeOpen - 20.0));
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(comboBox.IsDropDownOpen);
                }
                finally
                {
                    settingsOverlay.Close(immediate: true);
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
            throw new Xunit.Sdk.XunitException($"ComboBox scrolled ScrollViewer test failed: {capturedException}");
        }
    }

    [Fact]
    public void ComboBoxPopupAnimationGeometryAnchorsToOpeningEdge()
    {
        (RelativePoint downOrigin, double downOffset) = AvioPopupAnimation.ComputeOpenGeometry(openedUpward: false);
        Assert.Equal(new RelativePoint(0.5, 0.0, RelativeUnit.Relative), downOrigin);
        Assert.Equal(-AvioPopupAnimation.OpenOffsetY, downOffset);

        (RelativePoint upOrigin, double upOffset) = AvioPopupAnimation.ComputeOpenGeometry(openedUpward: true);
        Assert.Equal(new RelativePoint(0.5, 1.0, RelativeUnit.Relative), upOrigin);
        Assert.Equal(AvioPopupAnimation.OpenOffsetY, upOffset);

        Assert.Equal(0.0, AvioPopupAnimation.EvaluateCubicEaseOut(0.0), precision: 6);
        Assert.Equal(0.875, AvioPopupAnimation.EvaluateCubicEaseOut(0.5), precision: 6);
        Assert.Equal(1.0, AvioPopupAnimation.EvaluateCubicEaseOut(1.0), precision: 6);
    }

    [Fact]
    public void ComboBoxThemeAttachesPopupOpenAnimationWithoutFullOpacitySaveLayer()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        string? repoRoot = null;
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "AvioX.sln")))
            {
                repoRoot = current.FullName;
                break;
            }

            current = current.Parent;
        }

        Assert.NotNull(repoRoot);
        string comboBoxAxaml = File.ReadAllText(Path.Combine(repoRoot!, "src", "AvioX.App", "DesignSystem", "Controls", "ComboBox.axaml"));

        Assert.Contains("controls:AvioPopupAnimation.AnimateOpen=\"True\"", comboBoxAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("RequiresFullOpacityHandling", comboBoxAxaml, StringComparison.Ordinal);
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
            startInfo.ArgumentList.Add(typeof(ComboBoxOverlayPopupTests).Assembly.Location);
        }

        startInfo.ArgumentList.Add("--filter-method");
        startInfo.ArgumentList.Add($"{typeof(ComboBoxOverlayPopupTests).FullName}.{methodName}");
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

    private sealed class InMemorySettingsStore(AppSettings initial) : ISettingsStore
    {
        public AppSettings Current { get; private set; } = initial.Normalize();

        public event EventHandler<AppSettings>? SettingsChanged;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings.Normalize();
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }

        public async Task<AppSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            await SaveAsync(AppSettings.Default, cancellationToken);
            return Current;
        }
    }
}
