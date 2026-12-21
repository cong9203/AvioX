using Avalonia;
using AvioX.App.Services;
using AvioX.Core.Models;
using AvioX.Core.Storage;
using Velopack;

namespace AvioX.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        VelopackApp velopackApp = VelopackApp.Build();
        if (OperatingSystem.IsWindows())
        {
            velopackApp
                .OnAfterUpdateFastCallback(_ => FileAssociationService.RefreshIfRegisteredSafe())
                .OnBeforeUninstallFastCallback(_ => FileAssociationService.UnregisterSafe());
        }

        velopackApp.Run();

        List<string> startupPaths = ResolveStartupFilePaths(args);
        bool allowNewInstance = HasFlag(args, "--new-instance");

        if (!allowNewInstance && SingleInstanceIpcService.TryForwardToPrimary(startupPaths))
        {
            return 0;
        }

        SingleInstanceIpcService ipcService = new();
        if (!allowNewInstance)
        {
            ipcService.StartListening();
        }

        JsonSettingsStore settingsStore = new();
        AppSettings settings = settingsStore.LoadSync();
        RenderingBackend selectedBackend = ResolveRenderingBackend(args, settings.RenderingBackend);

        App.BootstrapSettingsStore = settingsStore;
        App.BootstrapIpcService = ipcService;
        App.ActiveRenderingBackend = selectedBackend;
        App.StartupFilePaths = startupPaths;

        return BuildAvaloniaApp(selectedBackend).StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        return BuildAvaloniaApp(RenderingBackend.Wgl);
    }

    private static AppBuilder BuildAvaloniaApp(RenderingBackend backend)
    {
        IReadOnlyList<Win32RenderingMode> renderingModes = backend switch
        {
            RenderingBackend.Angle =>
            [
                Win32RenderingMode.AngleEgl,
                Win32RenderingMode.Wgl,
                Win32RenderingMode.Software
            ],
            _ =>
            [
                Win32RenderingMode.Wgl,
                Win32RenderingMode.AngleEgl,
                Win32RenderingMode.Software
            ]
        };

        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new Win32PlatformOptions
            {
                RenderingMode = renderingModes
            });
    }

    private static RenderingBackend ResolveRenderingBackend(string[] args, RenderingBackend configuredBackend)
    {
        foreach (string arg in args)
        {
            if (arg.StartsWith("--backend=", StringComparison.OrdinalIgnoreCase))
            {
                string value = arg["--backend=".Length..].Trim();
                if (string.Equals(value, "angle", StringComparison.OrdinalIgnoreCase))
                {
                    return RenderingBackend.Angle;
                }

                if (string.Equals(value, "wgl", StringComparison.OrdinalIgnoreCase))
                {
                    return RenderingBackend.Wgl;
                }
            }
        }

        return configuredBackend;
    }

    private static bool HasFlag(string[] args, string flag)
    {
        foreach (string arg in args)
        {
            if (string.Equals(arg.Trim(), flag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> ResolveStartupFilePaths(string[] args)
    {
        List<string> paths = [];
        foreach (string arg in args)
        {
            if (string.IsNullOrWhiteSpace(arg) || arg.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            if (File.Exists(arg))
            {
                paths.Add(Path.GetFullPath(arg));
            }
        }

        return paths;
    }
}
