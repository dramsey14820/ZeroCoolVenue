using System.Text.RegularExpressions;
using ZeroCoolVenue.Shared.UI.Features.Auth;

namespace ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

public sealed record AdminVenueContextState(
    UserVenueSummaryDto? CurrentVenue,
    IReadOnlyList<UserVenueSummaryDto> AccessibleVenues,
    bool IsExplicitVenueSelected)
{
    public bool HasMultipleVenues => AccessibleVenues.Count > 1;
}

public interface IAdminVenueContextService
{
    Task<AdminVenueContextState> GetAdminVenueContextAsync(CancellationToken cancellationToken = default);
}

public static partial class AdminVenueUrlHelper
{
    public const string VenueQueryParameter = "venue";
    public const string VenueHeaderName = "X-Venue-Slug";

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex VenueSlugRegex();

    public static bool IsValidVenueSlug(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return false;
        }

        var normalized = slug.Trim().ToLowerInvariant();
        return normalized.Length is >= 2 and <= 100 && VenueSlugRegex().IsMatch(normalized);
    }

    public static bool HasVenueQueryParameter(string? uriOrQuery)
    {
        if (string.IsNullOrWhiteSpace(uriOrQuery))
        {
            return false;
        }

        var query = ExtractQueryString(uriOrQuery);
        if (string.IsNullOrEmpty(query))
        {
            return false;
        }

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equalsIndex = pair.IndexOf('=');
            var key = equalsIndex >= 0 ? pair[..equalsIndex] : pair;
            if (string.Equals(Uri.UnescapeDataString(key.Trim()), VenueQueryParameter, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryGetRequestedVenueSlug(string? uriOrQuery, out string slug)
    {
        slug = string.Empty;
        if (string.IsNullOrWhiteSpace(uriOrQuery))
        {
            return false;
        }

        var query = ExtractQueryString(uriOrQuery);
        if (string.IsNullOrEmpty(query))
        {
            return false;
        }

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equalsIndex = pair.IndexOf('=');
            if (equalsIndex <= 0)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(pair[..equalsIndex].Trim());
            if (!string.Equals(key, VenueQueryParameter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rawValue = Uri.UnescapeDataString(pair[(equalsIndex + 1)..].Replace('+', ' ')).Trim().ToLowerInvariant();
            if (!IsValidVenueSlug(rawValue))
            {
                return false;
            }

            slug = rawValue;
            return true;
        }

        return false;
    }

    public static string BuildAdminHref(string baseAdminPath, string? activeVenueSlug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseAdminPath);

        if (string.IsNullOrWhiteSpace(activeVenueSlug) || !IsValidVenueSlug(activeVenueSlug))
        {
            return baseAdminPath;
        }

        var normalizedSlug = activeVenueSlug.Trim().ToLowerInvariant();
        var separator = baseAdminPath.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return $"{baseAdminPath}{separator}{VenueQueryParameter}={Uri.EscapeDataString(normalizedSlug)}";
    }

    public static string BuildSwitchFormAction(string? currentUri)
    {
        if (string.IsNullOrWhiteSpace(currentUri))
        {
            return "/admin";
        }

        string path;
        if (Uri.TryCreate(currentUri, UriKind.Absolute, out var absolute))
        {
            path = absolute.AbsolutePath;
        }
        else
        {
            var queryOrFragment = currentUri.IndexOfAny(['?', '#']);
            path = queryOrFragment >= 0 ? currentUri[..queryOrFragment] : currentUri;
        }

        if (!path.StartsWith('/'))
        {
            path = "/" + path;
        }

        var trimmed = path.TrimEnd('/');
        if (string.IsNullOrEmpty(trimmed) || !IsAdminUiPath(trimmed))
        {
            return "/admin";
        }

        // If the final path segment is a venue-specific entity GUID (e.g., /admin/pages/{guid}),
        // navigate to the parent list path so switching venues never lands on a foreign entity ID.
        var segments = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length >= 3 && Guid.TryParse(segments[^1], out _))
        {
            return "/" + string.Join('/', segments[..^1]);
        }

        return trimmed;
    }

    public static string FormatVenueLabel(UserVenueSummaryDto venue)
    {
        ArgumentNullException.ThrowIfNull(venue);

        return string.IsNullOrWhiteSpace(venue.CityStateZip)
            ? venue.Name
            : $"{venue.Name} — {venue.CityStateZip}";
    }

    public static bool IsAdminUiPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var normalized = path.Trim();
        return string.Equals(normalized, "/admin", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("/admin/", StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractQueryString(string uriOrQuery)
    {
        var working = uriOrQuery.Trim();
        var fragmentIndex = working.IndexOf('#');
        if (fragmentIndex >= 0)
        {
            working = working[..fragmentIndex];
        }

        var queryIndex = working.IndexOf('?');
        if (queryIndex >= 0)
        {
            return working[(queryIndex + 1)..];
        }

        return working.Contains('=', StringComparison.Ordinal) ? working : string.Empty;
    }
}
