using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using AvioX.App.Services;
using AvioX.App.ViewModels;
using AvioX.App.Views;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using AvioX.Core.Playlist;
using AvioX.Core.Storage;
using AvioX.Media.Mpv;
using Microsoft.Extensions.DependencyInjection;

namespace AvioX.App;

public sealed partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    public static RenderingBackend ActiveRenderingBackend { get; set; } = RenderingBackend.D3D11;

    public static JsonSettingsStore? BootstrapSettingsStore { get; set; }

    public static SingleInstanceIpcService? BootstrapIpcService { get; set; }

    public static IReadOnlyList<string>? StartupFilePaths { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        JsonSettingsStore settingsStore = BootstrapSettingsStore ?? new JsonSettingsStore();
        SingleInstanceIpcService ipcService = BootstrapIpcService ?? new SingleInstanceIpcService();
        AppSettings settings = settingsStore.Current;

        ApplyTheme(settings.AppTheme);
        DesignSystem.Controls.GlassSurface.SetGlobalTransparencyMode(settings.GlassTransparency);
        DesignSystem.Controls.GlassSurface.SetStartupGlassDeferral(true);
        _ = Task.Run(() => Controls.AngleShaderBlobCache.PreloadFromDisk());

        ServiceCollection services = new();
        ConfigureServices(services, settingsStore, ipcService);
        _serviceProvider = services.BuildServiceProvider();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            // Dispose ServiceProvider asynchronously on desktop.Exit (AFTER MainWindow closes
            // and OnOpenGlDeinit synchronously frees mpv_render_context on the GL thread).
            desktop.Exit += OnDesktopExit;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ConfigureServices(
        IServiceCollection services,
        JsonSettingsStore settingsStore,
        SingleInstanceIpcService ipcService)
    {
        services.AddSingleton<ISettingsStore>(settingsStore);
        services.AddSingleton<IResumeStore, JsonPlaybackResumeStore>();
        services.AddSingleton<IMediaDirectoryScanner, FileSystemMediaDirectoryScanner>();
        services.AddSingleton<IPlaylistService, PlaylistController>();
        services.AddSingleton<IFileAssociationService, FileAssociationService>();
        services.AddSingleton<AppUpdateService>();
        services.AddSingleton<IUpdateService>(sp => sp.GetRequiredService<AppUpdateService>());
        services.AddSingleton<ISystemMediaTransportService, WindowsSmtcService>();
        services.AddSingleton<WindowsTaskbarToolbarService>();
        services.AddSingleton<WindowsSmartAutoPauseService>();
        services.AddSingleton(ipcService);
        services.AddSingleton<MpvMediaEngine>(sp =>
            new MpvMediaEngine(sp.GetRequiredService<ISettingsStore>(), ActiveRenderingBackend));
        services.AddSingleton<IMediaEngine>(sp => sp.GetRequiredService<MpvMediaEngine>());
        services.AddSingleton<IMpvRenderHost>(sp => sp.GetRequiredService<MpvMediaEngine>());
        services.AddSingleton<IThumbnailProvider, MpvThumbnailProvider>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddSingleton<Func<SettingsViewModel>>(sp => () => sp.GetRequiredService<SettingsViewModel>());
        services.AddTransient<MainWindow>();
    }

    public void ApplyTheme(AppTheme theme)
    {
        RequestedThemeVariant = theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.System => ThemeVariant.Default,
            _ => ThemeVariant.Dark
        };
    }

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        if (_serviceProvider is not null)
        {
            ServiceProvider provider = _serviceProvider;
            _serviceProvider = null;

            // Dispose off the UI SynchronizationContext with a bounded timeout to prevent any sync-over-async hang.
            Task disposeTask = Task.Run(() => provider.DisposeAsync().AsTask());
            _ = disposeTask.Wait(TimeSpan.FromMilliseconds(900));
        }

        Controls.AngleShaderBlobCache.FlushPendingWrites(TimeSpan.FromMilliseconds(300));
        AppBrandAssets.DisposeAll();
    }
}
