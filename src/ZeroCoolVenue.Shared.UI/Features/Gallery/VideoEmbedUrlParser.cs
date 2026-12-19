using System.Text.RegularExpressions;

namespace ZeroCoolVenue.Shared.UI.Features.Gallery;

public sealed record ParsedVideoEmbed(
    string VideoProvider,
    string VideoId,
    string PublicUrl,
    string EmbedUrl,
    string? DefaultThumbnailUrl);

public static partial class VideoEmbedUrlParser
{
    private const int MaxUrlLength = 1000;

    private static readonly HashSet<string> YouTubeHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "youtube.com",
        "www.youtube.com",
        "m.youtube.com",
        "youtu.be",
        "youtube-nocookie.com",
        "www.youtube-nocookie.com"
    };

    private static readonly HashSet<string> VimeoHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "vimeo.com",
        "www.vimeo.com",
        "player.vimeo.com"
    };

    public static bool TryParse(
        string? rawUrl,
        out ParsedVideoEmbed? parsed,
        out string? errorMessage)
    {
        parsed = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            errorMessage = "VideoUrl is required.";
            return false;
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.Length > MaxUrlLength || ContainsControlOrBackslash(trimmed))
        {
            errorMessage = "VideoUrl contains invalid characters or exceeds maximum length.";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.IsDefaultPort)
        {
            errorMessage = "VideoUrl must be a valid https:// YouTube or Vimeo URL without credentials.";
            return false;
        }

        if (YouTubeHosts.Contains(uri.Host))
        {
            return TryParseYouTube(uri, out parsed, out errorMessage);
        }

        if (VimeoHosts.Contains(uri.Host))
        {
            return TryParseVimeo(uri, out parsed, out errorMessage);
        }

        errorMessage = "VideoUrl host must be a supported YouTube or Vimeo domain.";
        return false;
    }

    private static bool TryParseYouTube(
        Uri uri,
        out ParsedVideoEmbed? parsed,
        out string? errorMessage)
    {
        parsed = null;
        errorMessage = null;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? candidateId = null;

        if (string.Equals(uri.Host, "youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            if (segments.Length == 1)
            {
                candidateId = segments[0];
            }
        }
        else if (segments.Length == 1 && string.Equals(segments[0], "watch", StringComparison.OrdinalIgnoreCase))
        {
            candidateId = ExtractQueryParameter(uri.Query, "v");
        }
        else if (segments.Length == 2
                 && (string.Equals(segments[0], "embed", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(segments[0], "shorts", StringComparison.OrdinalIgnoreCase)))
        {
            candidateId = segments[1];
        }

        if (string.IsNullOrWhiteSpace(candidateId) || !YouTubeIdRegex().IsMatch(candidateId))
        {
            errorMessage = "YouTube URL must include a valid 11-character video ID.";
            return false;
        }

        parsed = new ParsedVideoEmbed(
            VideoProvider: VideoProviders.YouTube,
            VideoId: candidateId,
            PublicUrl: $"https://www.youtube.com/watch?v={candidateId}",
            EmbedUrl: $"https://www.youtube-nocookie.com/embed/{candidateId}",
            DefaultThumbnailUrl: $"https://i.ytimg.com/vi/{candidateId}/hqdefault.jpg");
        return true;
    }

    private static bool TryParseVimeo(
        Uri uri,
        out ParsedVideoEmbed? parsed,
        out string? errorMessage)
    {
        parsed = null;
        errorMessage = null;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? candidateId = null;
        string? queryHash = ExtractQueryParameter(uri.Query, "h");
        string? pathHash = null;

        if (string.Equals(uri.Host, "player.vimeo.com", StringComparison.OrdinalIgnoreCase))
        {
            if (segments.Length == 2 && string.Equals(segments[0], "video", StringComparison.OrdinalIgnoreCase))
            {
                candidateId = segments[1];
            }
        }
        else if (segments.Length == 1)
        {
            candidateId = segments[0];
        }
        else if (segments.Length == 2)
        {
            if (string.Equals(segments[0], "video", StringComparison.OrdinalIgnoreCase))
            {
                candidateId = segments[1];
            }
            else
            {
                candidateId = segments[0];
                pathHash = segments[1];
            }
        }

        if (string.IsNullOrWhiteSpace(candidateId) || !VimeoIdRegex().IsMatch(candidateId))
        {
            errorMessage = "Vimeo URL must include a valid numeric video ID.";
            return false;
        }

        if (pathHash is not null && !VimeoHashRegex().IsMatch(pathHash.Trim()))
        {
            errorMessage = "Vimeo unlisted privacy hash format is invalid.";
            return false;
        }

        if (queryHash is not null && !VimeoHashRegex().IsMatch(queryHash.Trim()))
        {
            errorMessage = "Vimeo unlisted privacy hash format is invalid.";
            return false;
        }

        if (pathHash is not null
            && queryHash is not null
            && !string.Equals(pathHash.Trim(), queryHash.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "Vimeo URL contains conflicting privacy hashes.";
            return false;
        }

        var normalizedHash = !string.IsNullOrWhiteSpace(pathHash)
            ? pathHash.Trim()
            : !string.IsNullOrWhiteSpace(queryHash)
                ? queryHash.Trim()
                : null;

        var publicUrl = normalizedHash is null
            ? $"https://vimeo.com/{candidateId}"
            : $"https://vimeo.com/{candidateId}/{normalizedHash}";
        var embedUrl = normalizedHash is null
            ? $"https://player.vimeo.com/video/{candidateId}"
            : $"https://player.vimeo.com/video/{candidateId}?h={normalizedHash}";

        parsed = new ParsedVideoEmbed(
            VideoProvider: VideoProviders.Vimeo,
            VideoId: candidateId,
            PublicUrl: publicUrl,
            EmbedUrl: embedUrl,
            DefaultThumbnailUrl: null);
        return true;
    }

    private static string? ExtractQueryParameter(string query, string key)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        var span = query.AsSpan().TrimStart('?');
        foreach (var range in span.Split('&'))
        {
            var part = span[range];
            if (part.IsEmpty)
            {
                continue;
            }

            var eqIndex = part.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            var paramName = part[..eqIndex];
            if (paramName.Equals(key.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return part[(eqIndex + 1)..].ToString();
            }
        }

        return null;
    }

    private static bool ContainsControlOrBackslash(string value)
    {
        foreach (var ch in value)
        {
            if (char.IsControl(ch) || ch == '\\')
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant)]
    private static partial Regex YouTubeIdRegex();

    [GeneratedRegex("^[0-9]{6,15}$", RegexOptions.CultureInvariant)]
    private static partial Regex VimeoIdRegex();

    [GeneratedRegex("^[A-Fa-f0-9]{6,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex VimeoHashRegex();
}
