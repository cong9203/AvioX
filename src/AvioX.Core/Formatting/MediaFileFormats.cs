namespace AvioX.Core.Formatting;

public static class MediaFileFormats
{
    private static readonly HashSet<string> SubtitleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".srt",
        ".ass",
        ".ssa",
        ".vtt",
        ".sub",
        ".sup"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv",
        ".mp4",
        ".m4v",
        ".mov",
        ".avi",
        ".webm",
        ".ts",
        ".m2ts",
        ".mts",
        ".flv",
        ".wmv",
        ".mpg",
        ".mpeg",
        ".ogv",
        ".3gp"
    };

    public static IReadOnlyList<string> VideoFilePatterns { get; } =
    [
        "*.mkv",
        "*.mp4",
        "*.m4v",
        "*.mov",
        "*.avi",
        "*.webm",
        "*.ts",
        "*.m2ts",
        "*.mts",
        "*.flv",
        "*.wmv",
        "*.mpg",
        "*.mpeg",
        "*.ogv",
        "*.3gp"
    ];

    public static IReadOnlyList<string> SubtitleFilePatterns { get; } =
    [
        "*.srt",
        "*.ass",
        "*.ssa",
        "*.vtt",
        "*.sub",
        "*.sup"
    ];

    public static bool IsSubtitleFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string extension = Path.GetExtension(path.Trim());
        return !string.IsNullOrEmpty(extension) && SubtitleExtensions.Contains(extension);
    }

    public static bool IsVideoFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string extension = Path.GetExtension(path.Trim());
        return !string.IsNullOrEmpty(extension) && VideoExtensions.Contains(extension);
    }
}
