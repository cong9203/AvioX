namespace AvioX.Core.Formatting;

public sealed record DroppedMediaClassification(
    IReadOnlyList<string> MediaPaths,
    IReadOnlyList<string> SubtitlePaths)
{
    public bool HasMedia => MediaPaths.Count > 0;

    public bool HasSubtitles => SubtitlePaths.Count > 0;

    public bool IsSubtitlesOnly => MediaPaths.Count == 0 && SubtitlePaths.Count > 0;

    public bool IsMixed => MediaPaths.Count > 0 && SubtitlePaths.Count > 0;
}

/// <summary>
/// Classifies dropped or CLI-supplied file paths into media paths and external subtitle paths.
/// </summary>
public static class DroppedMediaClassifier
{
    public static DroppedMediaClassification Classify(IEnumerable<string?> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        List<string> mediaPaths = [];
        List<string> subtitlePaths = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string? raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string trimmed = raw.Trim();
            if (!seen.Add(trimmed))
            {
                continue;
            }

            if (MediaFileFormats.IsSubtitleFile(trimmed))
            {
                subtitlePaths.Add(trimmed);
            }
            else
            {
                mediaPaths.Add(trimmed);
            }
        }

        return new DroppedMediaClassification(mediaPaths, subtitlePaths);
    }

    public static string FormatLoadedSubtitlesOsd(IReadOnlyList<string> subtitlePaths)
    {
        if (subtitlePaths.Count == 0)
        {
            return string.Empty;
        }

        string firstName = Path.GetFileName(subtitlePaths[0]);
        if (string.IsNullOrWhiteSpace(firstName))
        {
            firstName = subtitlePaths[0];
        }

        return subtitlePaths.Count == 1
            ? $"Subtitle loaded: {firstName}"
            : $"Subtitle loaded: {firstName} (+{subtitlePaths.Count - 1})";
    }
}
