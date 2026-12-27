using System.Security.Claims;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;

namespace ZeroCoolVenue.Shared.UI.Layout;

public sealed record AccountMenuUser(
    string DisplayName,
    string? Email,
    string RoleLabel,
    string DashboardHref,
    string DashboardLabel);

public static class AccountMenuHelper
{
    private static readonly string[] SignedInHiddenPaths = ["/login", "/register", "/portal"];

    public static AccountMenuUser? Create(ClaimsPrincipal? principal, bool allowSuperAdminRoute)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var roles = principal.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray();
        var email = principal.FindFirst(ClaimTypes.Email)?.Value ?? principal.FindFirst(ClaimTypes.Name)?.Value;
        var fullName = principal.FindFirst(AppClaimTypes.FullName)?.Value;
        var displayName = !string.IsNullOrWhiteSpace(fullName) ? fullName : email ?? "Signed in";

        var isAdministrator = roles.Contains(AppRoles.Administrator, StringComparer.Ordinal);
        var isVenueAdmin = roles.Contains(AppRoles.VenueAdmin, StringComparer.Ordinal);
        var isVendor = roles.Contains(AppRoles.Vendor, StringComparer.Ordinal);
        var dashboardHref = AuthNavigationHelper.GetDefaultLandingPath(roles, allowSuperAdminRoute);

        var (roleLabel, dashboardLabel) = (isAdministrator, isVenueAdmin, isVendor) switch
        {
            (true, _, _) when dashboardHref == "/superadmin" => ("Platform Administrator", "Platform Dashboard"),
            (true, _, _) => ("Platform Administrator", "Venue Admin"),
            (_, true, _) => ("Venue Admin", "Venue Admin"),
            (_, _, true) => ("Vendor", "Vendor Portal"),
            _ => ("Customer", "My Portal")
        };

        return new AccountMenuUser(displayName, email, roleLabel, dashboardHref, dashboardLabel);
    }

    public static IReadOnlyList<SiteNavLinkDto> FilterUtilityLinks(
        IReadOnlyList<SiteNavLinkDto> links,
        AccountMenuUser? user)
    {
        ArgumentNullException.ThrowIfNull(links);

        if (user is null)
        {
            return links;
        }

        return links.Where(link => !IsSignedInHidden(link.Href)).ToList();
    }

    public static bool ShouldHidePrimaryCta(string? currentPath)
    {
        if (string.IsNullOrWhiteSpace(currentPath))
        {
            return false;
        }

        return IsUnder(currentPath, "/admin")
            || IsUnder(currentPath, "/superadmin")
            || IsUnder(currentPath, "/vendor");
    }

    public static bool IsSuperAdminPath(string? currentPath) =>
        !string.IsNullOrWhiteSpace(currentPath) && IsUnder(currentPath, "/superadmin");

    private static bool IsSignedInHidden(string href)
    {
        var path = href.Split('?', '#')[0].TrimEnd('/');
        return SignedInHiddenPaths.Contains(path, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsUnder(string path, string prefix)
    {
        var onlyPath = path.Split('?', '#')[0];
        return string.Equals(onlyPath, prefix, StringComparison.OrdinalIgnoreCase)
            || onlyPath.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
    }
}
