using AvioX.Core.Formatting;

namespace AvioX.Core.Playlist;

public interface IMediaDirectoryScanner
{
    IReadOnlyList<string> GetSiblingVideoFiles(string filePath);
}

public sealed class FileSystemMediaDirectoryScanner : IMediaDirectoryScanner
{
    public IReadOnlyList<string> GetSiblingVideoFiles(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Array.Empty<string>();
        }

        string fullPath = Path.GetFullPath(filePath.Trim());
        string? directory = Path.GetDirectoryName(fullPath);

        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return [fullPath];
        }

        try
        {
            List<string> files = [];
            bool containsOrigin = false;

            foreach (string candidate in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                if (MediaFileFormats.IsVideoFile(candidate))
                {
                    string normalized = Path.GetFullPath(candidate);
                    files.Add(normalized);
                    if (string.Equals(normalized, fullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        containsOrigin = true;
                    }
                }
            }

            if (!containsOrigin)
            {
                files.Add(fullPath);
            }

            files.Sort(static (a, b) => NaturalStringComparer.Instance.Compare(
                Path.GetFileName(a),
                Path.GetFileName(b)));

            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return [fullPath];
        }
    }
}
