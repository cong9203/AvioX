using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
            RunInIsolatedProcess();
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

                    // Verify OverlayPopupHost is unclipped & transparent (zero square corner shadow artifacts)
                    // and PopupBorder renders with a 100% opaque solid monochrome background.
                    Border? popupBorder = popup.Child as Border;
                    Assert.NotNull(popupBorder);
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

    private static void RunInIsolatedProcess()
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

        startInfo.ArgumentList.Add("--filter-class");
        startInfo.ArgumentList.Add(typeof(ComboBoxOverlayPopupTests).FullName!);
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
