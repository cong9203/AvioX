namespace AvioX.Core.Abstractions;

public interface IMediaSource
{
    string SourceKey { get; }
    string DisplayName { get; }
    Uri Uri { get; }
    bool IsLocalFile { get; }
}

public sealed record LocalFileSource : IMediaSource
{
    public LocalFileSource(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be null or whitespace.", nameof(filePath));
        }

        string trimmed = filePath.Trim();
        if (trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            throw new ArgumentException("File path contains invalid characters.", nameof(filePath));
        }

        string fullPath = Path.GetFullPath(trimmed);
        string fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("File path must reference a file, not a directory.", nameof(filePath));
        }

        FilePath = fullPath;
        SourceKey = fullPath.ToUpperInvariant();
        DisplayName = fileName;
        Uri = new Uri(fullPath, UriKind.Absolute);
    }

    public string FilePath { get; }
    public string SourceKey { get; }
    public string DisplayName { get; }
    public Uri Uri { get; }
    public bool IsLocalFile => true;
}

public sealed record StreamUrlSource : IMediaSource
{
    private static readonly string[] AllowedSchemes =
    [
        Uri.UriSchemeHttp,
        Uri.UriSchemeHttps,
        "rtsp",
        "rtmp"
    ];

    public StreamUrlSource(string url, string? displayName = null)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new ArgumentException("Stream URL cannot be null or whitespace.", nameof(url));
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? parsedUri))
        {
            throw new ArgumentException("Stream URL must be a valid absolute URI.", nameof(url));
        }

        bool isAllowed = false;
        foreach (string scheme in AllowedSchemes)
        {
            if (string.Equals(parsedUri.Scheme, scheme, StringComparison.OrdinalIgnoreCase))
            {
                isAllowed = true;
                break;
            }
        }

        if (!isAllowed)
        {
            throw new ArgumentException(
                $"Unsupported stream URI scheme '{parsedUri.Scheme}'. Allowed schemes: http, https, rtsp, rtmp.",
                nameof(url));
        }

        Uri = parsedUri;
        SourceKey = parsedUri.AbsoluteUri;
        DisplayName = !string.IsNullOrWhiteSpace(displayName)
            ? displayName.Trim()
            : DeriveDisplayName(parsedUri);
    }

    public string SourceKey { get; }
    public string DisplayName { get; }
    public Uri Uri { get; }
    public bool IsLocalFile => false;

    private static string DeriveDisplayName(Uri uri)
    {
        string segment = uri.Segments.Length > 0 ? uri.Segments[^1].Trim('/') : string.Empty;
        return string.IsNullOrWhiteSpace(segment) ? uri.Host : Uri.UnescapeDataString(segment);
    }
}
