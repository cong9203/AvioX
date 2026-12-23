using AvioX.Core.Packaging;
using Xunit;

namespace AvioX.Tests;

public sealed class FileAssociationSpecTests
{
    [Fact]
    public void SupportedExtensionsContainsAllTenVideoFormats()
    {
        string[] expected =
        [
            ".mp4", ".mkv", ".avi", ".mov", ".webm",
            ".wmv", ".m4v", ".flv", ".ts", ".m2ts"
        ];

        Assert.Equal(expected.Length, FileAssociationSpec.SupportedExtensions.Count);
        Assert.Equal(expected, FileAssociationSpec.SupportedExtensions);
    }

    [Fact]
    public void BuildRegistrationEntriesUsesQuotedPathsAndAppFileIcon()
    {
        const string exePath = @"C:\Users\Công\AppData\Local\AvioX\current\AvioX.exe";
        const string iconPath = @"C:\Users\Công\AppData\Local\AvioX\current\app-file.ico";

        Assert.Equal("AvioX.exe", FileAssociationSpec.ExeName);

        IReadOnlyList<RegistryStringEntry> entries =
            FileAssociationSpec.BuildRegistrationStringEntries(exePath, iconPath);

        Assert.Contains(entries, e =>
            e.SubKey == FileAssociationSpec.ProgIdKey &&
            e.ValueName == "TypeOverlay" &&
            e.ValueData == $"\"{iconPath}\",0");

        Assert.Contains(entries, e =>
            e.SubKey == FileAssociationSpec.ProgIdKey + @"\DefaultIcon" &&
            e.ValueData == $"\"{iconPath}\",0");

        Assert.Contains(entries, e =>
            e.SubKey == FileAssociationSpec.AppRegistrationKey &&
            e.ValueName == "TypeOverlay" &&
            e.ValueData == $"\"{iconPath}\",0");

        Assert.Contains(entries, e =>
            e.SubKey == FileAssociationSpec.ProgIdKey + @"\shell\open\command" &&
            e.ValueData == $"\"{exePath}\" \"%1\"");

        Assert.Contains(entries, e =>
            e.SubKey == FileAssociationSpec.RegisteredApplicationsKey &&
            e.ValueName == FileAssociationSpec.AppName &&
            e.ValueData == FileAssociationSpec.CapabilitiesKey);

        foreach (string ext in FileAssociationSpec.SupportedExtensions)
        {
            Assert.Contains(entries, e =>
                e.SubKey == FileAssociationSpec.CapabilitiesKey + @"\FileAssociations" &&
                e.ValueName == ext &&
                e.ValueData == FileAssociationSpec.ProgId);
        }
    }

    [Fact]
    public void BuildDefaultIconValueFallsBackToExeWhenIconMissing()
    {
        const string exePath = @"C:\Apps\AvioX\AvioX.exe";
        Assert.Equal($"\"{exePath}\",0", FileAssociationSpec.BuildDefaultIconValue(exePath, null));
        Assert.Equal($"\"{exePath}\",0", FileAssociationSpec.BuildDefaultIconValue(exePath, "   "));
    }

    [Fact]
    public void BuildOpenWithAndUninstallEntriesCoverAllKeys()
    {
        IReadOnlyList<RegistryEmptyValueEntry> openWith = FileAssociationSpec.BuildOpenWithProgidEntries();
        Assert.Equal(FileAssociationSpec.SupportedExtensions.Count, openWith.Count);
        Assert.All(openWith, entry => Assert.Equal(FileAssociationSpec.ProgId, entry.ValueName));

        IReadOnlyList<string> uninstallTrees = FileAssociationSpec.BuildUninstallSubKeyTrees();
        Assert.Contains(FileAssociationSpec.ProgIdKey, uninstallTrees);
        Assert.Contains(FileAssociationSpec.AppRegistrationKey, uninstallTrees);
        Assert.Contains(FileAssociationSpec.LegacyAppRegistrationKey, uninstallTrees);
        Assert.Contains(FileAssociationSpec.AppRootKey, uninstallTrees);
    }
}
