using System.Runtime.InteropServices;
using Avalonia;
using AvioX.App.Services;
using AvioX.Core.Models;
using AvioX.Core.Storage;
using LiquidGlassAvaloniaUI;
using Velopack;

namespace AvioX.App;

internal static partial class Program
{
    internal const long SkiaMaxGpuResourceSizeBytes = 256L * 1024 * 1024;

    private const uint MbOkIconError = 0x00000010;
    private const uint PfAvx2InstructionsAvailable = 40;

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint hWnd, string lpText, string lpCaption, uint uType);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessorFeaturePresent(uint processorFeature);

    [STAThread]
    public static int Main(string[] args)
    {
        CpuRequirementCheckResult cpuCheck = CheckHostCpuForStartup();
        if (!cpuCheck.IsSupported)
        {
            ShowStartupError(
                cpuCheck.ErrorTitle ?? StartupRequirements.UnsupportedCpuTitle,
                cpuCheck.ErrorMessage ?? StartupRequirements.UnsupportedCpuMessage);
            return StartupRequirements.UnsupportedCpuExitCode;
        }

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

        Mutex? primaryInstanceMutex = null;
        if (!allowNewInstance &&
            !SingleInstanceIpcService.TryAcquirePrimaryInstanceLock(out primaryInstanceMutex) &&
            SingleInstanceIpcService.TryForwardToPrimary(startupPaths))
        {
            return 0;
        }

        using Mutex? ownedPrimaryMutex = primaryInstanceMutex;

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
        return BuildAvaloniaApp(RenderingBackend.D3D11);
    }

    private static AppBuilder BuildAvaloniaApp(RenderingBackend backend)
    {
        IReadOnlyList<Win32RenderingMode> renderingModes = backend switch
        {
            RenderingBackend.D3D11 or RenderingBackend.Angle =>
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
            .UseLiquidGlassDefaults(SkiaMaxGpuResourceSizeBytes)
            .With(new Win32PlatformOptions
            {
                RenderingMode = renderingModes
            });
    }

    private static RenderingBackend ResolveRenderingBackend(string[] args, RenderingBackend configuredBackend)
    {
        return RenderingBackendResolver.Resolve(args, configuredBackend);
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

    private static CpuRequirementCheckResult CheckHostCpuForStartup()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            // On Windows 10 2004+ / Windows 11, trust IsProcessorFeaturePresent(PF_AVX2_INSTRUCTIONS_AVAILABLE)
            // directly: it checks both CPUID and OS XCR0 YMM state, and works under Native AOT where
            // Avx2.IsSupported constant-folds to false at default baseline IlcInstructionSet.
            return StartupRequirements.CheckCpuSupport(IsProcessorFeaturePresent(PfAvx2InstructionsAvailable));
        }

        return StartupRequirements.CheckHostCpu();
    }

    private static void ShowStartupError(string title, string message)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            _ = MessageBoxW(nint.Zero, message, title, MbOkIconError);
        }
        catch (DllNotFoundException)
        {
            // Ignore on platforms without user32.dll.
        }
        catch (EntryPointNotFoundException)
        {
            // Ignore if MessageBoxW is unavailable.
        }
    }
}
