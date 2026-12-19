using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Shared.UI.Features.Cms;

public sealed record CmsRichTextSegment(bool IsList, IReadOnlyList<string> Lines);

public static class CmsRenderHelpers
{
    private const string OasisAboutFirstLinePrefix = "The same trusted venue, ";

    private static readonly HashSet<string> NonCmsSingleSegmentPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/",
        "/login",
        "/register",
        "/logout",
        "/access-denied",
        "/admin",
        "/portal",
        "/superadmin",
        "/weddings-events",
        "/pricing",
        "/gallery",
        "/book-a-tour",
        "/availability",
        "/payment",
        "/pay-retainer"
    };

    public static bool IsSafeHref(string? href) => SiteNavigationDefaults.IsSafeHref(href);

    public static bool IsExternalUrl(string? href) =>
        !string.IsNullOrWhiteSpace(href)
        && Uri.TryCreate(href.Trim(), UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    public static bool TryResolveVideoEmbed(string? rawEmbedUrl, out ParsedVideoEmbed? parsed)
    {
        return VideoEmbedUrlParser.TryParse(rawEmbedUrl, out parsed, out _);
    }

    public static IReadOnlyList<string> SplitParagraphs(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return [];
        }

        var normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        var parts = normalized.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        var paragraphs = new List<string>(parts.Length);

        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0)
            {
                paragraphs.Add(trimmed);
            }
        }

        return paragraphs;
    }

    public static IReadOnlyList<CmsRichTextSegment> ParseRichTextSegments(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return [];
        }

        var normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        var rawBlocks = normalized.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        var segments = new List<CmsRichTextSegment>(rawBlocks.Length);

        foreach (var rawBlock in rawBlocks)
        {
            var lines = rawBlock
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();

            if (lines.Count == 0)
            {
                continue;
            }

            var currentParagraphLines = new List<string>();
            var currentListItems = new List<string>();

            foreach (var line in lines)
            {
                if (TryExtractBulletItem(line, out var itemText))
                {
                    FlushParagraph(segments, currentParagraphLines);
                    currentListItems.Add(itemText);
                }
                else
                {
                    FlushList(segments, currentListItems);
                    currentParagraphLines.Add(line);
                }
            }

            FlushParagraph(segments, currentParagraphLines);
            FlushList(segments, currentListItems);
        }

        return segments;
    }

    public static IReadOnlyList<string> SplitHeadingLines(string? heading, bool isAboutVariant)
    {
        if (string.IsNullOrWhiteSpace(heading))
        {
            return [];
        }

        var trimmed = heading.Trim();
        var normalized = trimmed.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.Contains('\n', StringComparison.Ordinal))
        {
            return normalized
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToList();
        }

        if (isAboutVariant
            && trimmed.StartsWith(OasisAboutFirstLinePrefix, StringComparison.Ordinal)
            && trimmed.Length > OasisAboutFirstLinePrefix.Length)
        {
            return
            [
                "The same trusted venue,",
                trimmed[OasisAboutFirstLinePrefix.Length..].Trim()
            ];
        }

        return [trimmed];
    }

    public static bool IsPreviewRequested(string uri)
    {
        var queryStart = uri.IndexOf('?');
        if (queryStart < 0 || queryStart == uri.Length - 1)
        {
            return false;
        }

        var query = uri[(queryStart + 1)..];
        var fragmentStart = query.IndexOf('#');
        if (fragmentStart >= 0)
        {
            query = query[..fragmentStart];
        }

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equalsIndex = pair.IndexOf('=');
            if (equalsIndex <= 0)
            {
                continue;
            }

            var key = pair[..equalsIndex].Trim();
            if (!string.Equals(key, "preview", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = pair[(equalsIndex + 1)..].Trim();
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    public static bool IsSingleSegmentCmsPath(string currentPath)
    {
        if (string.IsNullOrWhiteSpace(currentPath) || NonCmsSingleSegmentPaths.Contains(currentPath))
        {
            return false;
        }

        var trimmed = currentPath.Trim('/');
        if (string.IsNullOrEmpty(trimmed) || trimmed.Contains('/', StringComparison.Ordinal))
        {
            return false;
        }

        return !trimmed.StartsWith("api", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("_framework", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("_content", StringComparison.OrdinalIgnoreCase);
    }

    public static CmsBlockDto CreateDefaultOasisReviewsBlock() =>
        new(
            Id: "about-reviews",
            Type: CmsBlockTypes.FeatureCards,
            SortOrder: 25,
            Eyebrow: "Guest Experiences",
            Heading: "Trusted by families, couples, and hosts across Oklahoma City.",
            Subheading: "Real celebrations, real experiences, and the kind words guests have shared after hosting at Oasis Grand Hall.",
            Body: "4.4|68 Google reviews|https://www.google.com/search?q=Oasis+Grand+Hall+reviews",
            CtaLabel: "Read More Reviews",
            CtaHref: "https://www.google.com/search?q=Oasis+Grand+Hall+reviews",
            Variant: "reviews",
            Items:
            [
                new CmsBlockItemDto(
                    Heading: "A.",
                    Body: "\"It's awesome place to have a special occasion the management there great people\"",
                    Badge: "Recent"),
                new CmsBlockItemDto(
                    Heading: "G.",
                    Body: "\"There was space to operate and prep and had a great experience.\"",
                    Badge: "Recent"),
                new CmsBlockItemDto(
                    Heading: "R.",
                    Body: "\"Adjoining room included two raised stages and made for very nice reception.\"",
                    Badge: "Recent")
            ]);

    private static bool TryExtractBulletItem(string line, out string itemText)
    {
        if (line.Length > 2 && (line[0] == '-' || line[0] == '*') && line[1] == ' ')
        {
            itemText = line[2..].Trim();
            return itemText.Length > 0;
        }

        itemText = string.Empty;
        return false;
    }

    private static void FlushParagraph(List<CmsRichTextSegment> segments, List<string> paragraphLines)
    {
        if (paragraphLines.Count == 0)
        {
            return;
        }

        segments.Add(new CmsRichTextSegment(false, [string.Join(' ', paragraphLines)]));
        paragraphLines.Clear();
    }

    private static void FlushList(List<CmsRichTextSegment> segments, List<string> listItems)
    {
        if (listItems.Count == 0)
        {
            return;
        }

        segments.Add(new CmsRichTextSegment(true, listItems.ToList()));
        listItems.Clear();
    }
}
