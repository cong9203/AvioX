using Avalonia;
using AvioX.Core.Models;
using AvioX.Core.Storage;

namespace AvioX.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        JsonSettingsStore settingsStore = new();
        AppSettings settings = settingsStore.LoadSync();
        RenderingBackend selectedBackend = ResolveRenderingBackend(args, settings.RenderingBackend);

        App.BootstrapSettingsStore = settingsStore;
        App.ActiveRenderingBackend = selectedBackend;
        App.StartupFilePath = ResolveStartupFilePath(args);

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

    private static string? ResolveStartupFilePath(string[] args)
    {
        foreach (string arg in args)
        {
            if (string.IsNullOrWhiteSpace(arg) || arg.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            if (File.Exists(arg))
            {
                return Path.GetFullPath(arg);
            }
        }

        return null;
    }
}
