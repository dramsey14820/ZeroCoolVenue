namespace ZeroCoolVenue.Shared.UI.Features.Auth;

public static class AppRoles
{
    public const string Administrator = "Administrator";
    public const string VenueAdmin = "VenueAdmin";
    public const string VenueCustomer = "VenueCustomer";
    public const string Vendor = "Vendor";
}

public static class AppPolicies
{
    public const string RequireAdministrator = "RequireAdministrator";
    public const string RequireVenueAdmin = "RequireVenueAdmin";
    public const string RequireVenueReadOnly = "RequireVenueReadOnly";
    public const string RequireVenueManager = "RequireVenueManager";
    public const string RequireVenueOwner = "RequireVenueOwner";
    public const string RequireVenueCustomer = "RequireVenueCustomer";
    public const string RequireVendor = "RequireVendor";
    public const string RequireVendorAccount = "RequireVendorAccount";
    public const string RequireTenantAccess = "RequireTenantAccess";
}

public static class AppClaimTypes
{
    public const string TenantId = "tenant_id";
    public const string FullName = "full_name";
}
