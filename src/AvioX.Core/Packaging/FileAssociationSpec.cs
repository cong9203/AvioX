namespace AvioX.Core.Packaging;

public readonly record struct RegistryStringEntry(string SubKey, string ValueName, string ValueData);

public readonly record struct RegistryEmptyValueEntry(string SubKey, string ValueName);

public static class FileAssociationSpec
{
    public const string AppName = "AvioX";
    public const string AppDescription = "AvioX — Minimalist Monochrome Cinema Video Player";
    public const string ExeName = "AvioX.exe";
    public const string LegacyExeName = "AvioX.App.exe";
    public const string ProgId = "AvioX.VideoFile";
    public const string ProgIdDescription = "AvioX Video File";
    public const string FileIconName = "app-file.ico";

    public const string ProgIdKey = @"Software\Classes\" + ProgId;
    public const string AppRegistrationKey = @"Software\Classes\Applications\" + ExeName;
    public const string LegacyAppRegistrationKey = @"Software\Classes\Applications\" + LegacyExeName;
    public const string CapabilitiesKey = @"Software\" + AppName + @"\Capabilities";
    public const string AppRootKey = @"Software\" + AppName;
    public const string RegisteredApplicationsKey = @"Software\RegisteredApplications";

    public static IReadOnlyList<string> SupportedExtensions { get; } =
    [
        ".mp4",
        ".mkv",
        ".avi",
        ".mov",
        ".webm",
        ".wmv",
        ".m4v",
        ".flv",
        ".ts",
        ".m2ts"
    ];

    public static string BuildDefaultIconValue(string exePath, string? fileIconPath)
    {
        if (!string.IsNullOrWhiteSpace(fileIconPath))
        {
            return $"\"{fileIconPath}\",0";
        }

        return $"\"{exePath}\",0";
    }

    public static string BuildOpenCommandValue(string exePath)
    {
        return $"\"{exePath}\" \"%1\"";
    }

    public static IReadOnlyList<RegistryStringEntry> BuildRegistrationStringEntries(
        string exePath,
        string? fileIconPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);

        string defaultIcon = BuildDefaultIconValue(exePath, fileIconPath);
        string openCommand = BuildOpenCommandValue(exePath);

        List<RegistryStringEntry> entries =
        [
            new(ProgIdKey, string.Empty, ProgIdDescription),
            new(ProgIdKey, "TypeOverlay", defaultIcon),
            new(ProgIdKey + @"\DefaultIcon", string.Empty, defaultIcon),
            new(ProgIdKey + @"\shell\open\command", string.Empty, openCommand),

            new(AppRegistrationKey, "FriendlyAppName", AppName),
            new(AppRegistrationKey, "TypeOverlay", defaultIcon),
            new(AppRegistrationKey + @"\DefaultIcon", string.Empty, defaultIcon),
            new(AppRegistrationKey + @"\shell\open\command", string.Empty, openCommand),

            new(CapabilitiesKey, "ApplicationName", AppName),
            new(CapabilitiesKey, "ApplicationDescription", AppDescription),
            new(RegisteredApplicationsKey, AppName, CapabilitiesKey)
        ];

        string fileAssocKey = CapabilitiesKey + @"\FileAssociations";
        foreach (string ext in SupportedExtensions)
        {
            entries.Add(new RegistryStringEntry(fileAssocKey, ext, ProgId));
        }

        return entries;
    }

    public static IReadOnlyList<RegistryEmptyValueEntry> BuildOpenWithProgidEntries()
    {
        List<RegistryEmptyValueEntry> entries = new(SupportedExtensions.Count);
        foreach (string ext in SupportedExtensions)
        {
            entries.Add(new RegistryEmptyValueEntry($@"Software\Classes\{ext}\OpenWithProgids", ProgId));
        }

        return entries;
    }

    public static IReadOnlyList<string> BuildUninstallSubKeyTrees()
    {
        return
        [
            ProgIdKey,
            AppRegistrationKey,
            LegacyAppRegistrationKey,
            AppRootKey
        ];
    }
}
