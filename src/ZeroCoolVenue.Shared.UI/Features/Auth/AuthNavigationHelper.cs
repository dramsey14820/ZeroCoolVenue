namespace ZeroCoolVenue.Shared.UI.Features.Auth;

public static class AuthNavigationHelper
{
    private static readonly HashSet<string> GenericPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/",
        "/login",
        "/register",
        "/access-denied",
        "/logout"
    };

    public static string GetDefaultLandingPath(
        IReadOnlyCollection<string>? roles,
        bool allowSuperAdminRoute = true)
    {
        if (roles is null || roles.Count == 0)
        {
            return "/";
        }

        if (HasRole(roles, AppRoles.Administrator))
        {
            return allowSuperAdminRoute ? "/superadmin" : "/admin";
        }

        if (HasRole(roles, AppRoles.VenueAdmin))
        {
            return "/admin";
        }

        if (HasRole(roles, AppRoles.VenueCustomer))
        {
            return "/portal";
        }

        if (HasRole(roles, AppRoles.Vendor))
        {
            return "/vendor";
        }

        return "/";
    }

    public static string ResolvePostLoginPath(
        IReadOnlyCollection<string>? roles,
        string? returnUrl,
        bool allowSuperAdminRoute = true)
    {
        var defaultLanding = GetDefaultLandingPath(roles, allowSuperAdminRoute);
        if (!TrySanitizeLocalReturnUrl(returnUrl, out var sanitized, out var pathOnly))
        {
            return defaultLanding;
        }

        if (GenericPaths.Contains(pathOnly))
        {
            return defaultLanding;
        }

        if (!IsPathAllowedForRoles(pathOnly, roles, allowSuperAdminRoute))
        {
            return defaultLanding;
        }

        return sanitized;
    }

    public static string BuildLoginUrl(string? currentRelativePath) =>
        BuildAuthUrl("/login", currentRelativePath);

    public static string BuildRegisterUrl(string? currentRelativePath) =>
        BuildAuthUrl("/register", currentRelativePath);

    public static string BuildAuthUrl(
        string authPath,
        string? currentRelativePath,
        IReadOnlyDictionary<string, string?>? extraParams = null)
    {
        var basePath = TrySanitizeLocalReturnUrl(authPath, out _, out var sanitizedAuthPath)
            ? sanitizedAuthPath
            : "/login";
        var queryParts = new List<string>();

        if (!string.IsNullOrWhiteSpace(currentRelativePath))
        {
            var trimmed = currentRelativePath.Trim();
            var queryOrFragmentIndex = trimmed.IndexOfAny(['?', '#']);
            var pathPart = queryOrFragmentIndex >= 0 ? trimmed[..queryOrFragmentIndex] : trimmed;
            var normalizedPath = "/" + pathPart.Trim('/');

            if (!GenericPaths.Contains(normalizedPath))
            {
                var fullRelative = queryOrFragmentIndex >= 0
                    ? normalizedPath + trimmed[queryOrFragmentIndex..]
                    : normalizedPath;

                if (TrySanitizeLocalReturnUrl(fullRelative, out var sanitized, out _))
                {
                    queryParts.Add($"ReturnUrl={Uri.EscapeDataString(sanitized)}");
                }
            }
        }

        if (extraParams is not null)
        {
            foreach (var (key, value) in extraParams)
            {
                if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
                {
                    queryParts.Add($"{Uri.EscapeDataString(key.Trim())}={Uri.EscapeDataString(value.Trim())}");
                }
            }
        }

        return queryParts.Count == 0
            ? basePath
            : $"{basePath}?{string.Join("&", queryParts)}";
    }

    public static bool IsLocalHostUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri) || !Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        return string.Equals(parsed.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(parsed.Host, "127.0.0.1", StringComparison.Ordinal);
    }

    private static bool TrySanitizeLocalReturnUrl(
        string? returnUrl,
        out string sanitized,
        out string pathOnly)
    {
        sanitized = string.Empty;
        pathOnly = string.Empty;

        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return false;
        }

        var candidate = returnUrl.Trim();
        if (!candidate.StartsWith('/')
            || candidate.StartsWith("//", StringComparison.Ordinal)
            || candidate.StartsWith("/\\", StringComparison.Ordinal)
            || candidate.IndexOfAny(['\r', '\n']) >= 0)
        {
            return false;
        }

        var queryOrFragmentIndex = candidate.IndexOfAny(['?', '#']);
        var rawPath = queryOrFragmentIndex >= 0 ? candidate[..queryOrFragmentIndex] : candidate;
        var trimmedPath = rawPath.TrimEnd('/');
        pathOnly = string.IsNullOrEmpty(trimmedPath) ? "/" : trimmedPath;
        sanitized = candidate;
        return true;
    }

    private static bool IsPathAllowedForRoles(
        string pathOnly,
        IReadOnlyCollection<string>? roles,
        bool allowSuperAdminRoute)
    {
        if (roles is null || roles.Count == 0)
        {
            return false;
        }

        if (IsPathSegment(pathOnly, "/superadmin"))
        {
            return allowSuperAdminRoute && HasRole(roles, AppRoles.Administrator);
        }

        if (IsPathSegment(pathOnly, "/admin"))
        {
            return HasRole(roles, AppRoles.VenueAdmin) || HasRole(roles, AppRoles.Administrator);
        }

        if (IsPathSegment(pathOnly, "/portal"))
        {
            return HasRole(roles, AppRoles.VenueCustomer);
        }

        if (IsPathSegment(pathOnly, "/vendor"))
        {
            return HasRole(roles, AppRoles.Vendor);
        }

        return true;
    }

    private static bool IsPathSegment(string path, string prefix) =>
        string.Equals(path, prefix, StringComparison.OrdinalIgnoreCase)
        || (path.Length > prefix.Length
            && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && path[prefix.Length] == '/');

    private static bool HasRole(IReadOnlyCollection<string> roles, string role) =>
        roles.Contains(role, StringComparer.Ordinal);
}
