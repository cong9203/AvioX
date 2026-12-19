using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using AvioX.App.ViewModels;
using AvioX.App.Views;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Core.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AvioX.App;

public sealed partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    public static RenderingBackend ActiveRenderingBackend { get; set; } = RenderingBackend.Wgl;

    public static JsonSettingsStore? BootstrapSettingsStore { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        JsonSettingsStore settingsStore = BootstrapSettingsStore ?? new JsonSettingsStore();
        AppSettings settings = settingsStore.Current;

        RequestedThemeVariant = settings.AppTheme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.System => ThemeVariant.Default,
            _ => ThemeVariant.Dark
        };

        ServiceCollection services = new();
        ConfigureServices(services, settingsStore);
        _serviceProvider = services.BuildServiceProvider();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            desktop.ShutdownRequested += OnShutdownRequested;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ConfigureServices(IServiceCollection services, JsonSettingsStore settingsStore)
    {
        services.AddSingleton<ISettingsStore>(settingsStore);
        services.AddSingleton<MainWindowViewModel>();
        services.AddTransient<MainWindow>();
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        _serviceProvider?.Dispose();
        _serviceProvider = null;
    }
}
