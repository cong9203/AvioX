namespace AvioX.Core.Formatting;

public static class MpvVersionFormatter
{
    public static string? FormatVersion(string? rawVersion)
    {
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return null;
        }

        string trimmed = rawVersion.Trim();
        if (trimmed.StartsWith("mpv ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[4..].TrimStart();
        }

        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        int spaceIndex = trimmed.IndexOf(' ');
        if (spaceIndex > 0)
        {
            trimmed = trimmed[..spaceIndex];
        }

        // Strip verbose git snapshot tails like "0.39.0-62-gabcdef" or "0.39.0-20250101-git-abc"
        int dashIndex = trimmed.IndexOf('-');
        if (dashIndex > 0)
        {
            string prefix = trimmed[..dashIndex];
            if (prefix.Contains('.', StringComparison.Ordinal))
            {
                trimmed = prefix;
            }
        }

        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    public static string FormatBadgeLabel(string? version)
    {
        return string.IsNullOrWhiteSpace(version)
            ? "libmpv: unavailable"
            : $"libmpv: {version.Trim()}";
    }
}
