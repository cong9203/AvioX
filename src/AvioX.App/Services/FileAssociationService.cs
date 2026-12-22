using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AvioX.Core.Abstractions;
using AvioX.Core.Packaging;
using Microsoft.Win32;

namespace AvioX.App.Services;

public sealed partial class FileAssociationService : IFileAssociationService
{
    private const uint ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(uint wEventId, uint uFlags, nint dwItem1, nint dwItem2);

    public IReadOnlyList<string> SupportedExtensions => FileAssociationSpec.SupportedExtensions;

    public bool IsRegistered()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return IsRegisteredWindows();
    }

    public void Register()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return;
        }

        string exeDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        string candidateIcon = Path.Combine(exeDir, FileAssociationSpec.FileIconName);
        string? iconPath = File.Exists(candidateIcon) ? candidateIcon : null;

        RegisterWindows(exePath, iconPath);
    }

    public void Unregister()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        UnregisterWindows();
    }

    public static void RefreshIfRegisteredSafe()
    {
        try
        {
            FileAssociationService service = new();
            if (service.IsRegistered())
            {
                service.Register();
            }
        }
        catch
        {
            // Never allow registry errors to fail a Velopack update callback.
        }
    }

    public static void UnregisterSafe()
    {
        try
        {
            new FileAssociationService().Unregister();
        }
        catch
        {
            // Never allow registry errors to fail a Velopack uninstall callback.
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsRegisteredWindows()
    {
        try
        {
            using RegistryKey? progIdKey = Registry.CurrentUser.OpenSubKey(FileAssociationSpec.ProgIdKey);
            return progIdKey is not null;
        }
        catch
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterWindows(string exePath, string? fileIconPath)
    {
        // Remove legacy Applications\AvioX.App.exe entry when upgrading from <= 0.2.5 to AvioX.exe.
        Registry.CurrentUser.DeleteSubKeyTree(
            FileAssociationSpec.LegacyAppRegistrationKey,
            throwOnMissingSubKey: false);

        foreach (RegistryStringEntry entry in FileAssociationSpec.BuildRegistrationStringEntries(exePath, fileIconPath))
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(entry.SubKey, writable: true);
            key.SetValue(entry.ValueName, entry.ValueData, RegistryValueKind.String);
        }

        foreach (RegistryEmptyValueEntry entry in FileAssociationSpec.BuildOpenWithProgidEntries())
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(entry.SubKey, writable: true);
            key.SetValue(entry.ValueName, string.Empty, RegistryValueKind.None);
        }

        NotifyShellAssocChanged();
    }

    [SupportedOSPlatform("windows")]
    private static void UnregisterWindows()
    {
        foreach (RegistryEmptyValueEntry entry in FileAssociationSpec.BuildOpenWithProgidEntries())
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(entry.SubKey, writable: true);
            key?.DeleteValue(entry.ValueName, throwOnMissingValue: false);
        }

        using (RegistryKey? regAppsKey = Registry.CurrentUser.OpenSubKey(FileAssociationSpec.RegisteredApplicationsKey, writable: true))
        {
            regAppsKey?.DeleteValue(FileAssociationSpec.AppName, throwOnMissingValue: false);
        }

        foreach (string subKeyTree in FileAssociationSpec.BuildUninstallSubKeyTrees())
        {
            Registry.CurrentUser.DeleteSubKeyTree(subKeyTree, throwOnMissingSubKey: false);
        }

        NotifyShellAssocChanged();
    }

    private static void NotifyShellAssocChanged()
    {
        try
        {
            SHChangeNotify(ShcneAssocChanged, ShcnfIdList, nint.Zero, nint.Zero);
        }
        catch (DllNotFoundException)
        {
            // Ignore on platforms without shell32.dll.
        }
    }
}
