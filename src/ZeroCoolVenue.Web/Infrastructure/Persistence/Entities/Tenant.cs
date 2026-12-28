namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class Tenant
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int MaxAdminSeats { get; set; } = 5;
    public string TimeZoneId { get; set; } = "America/Chicago";
    public string ContactPhone { get; set; } = string.Empty;
    public string ContactEmail { get; set; } = string.Empty;
    public string AddressLine { get; set; } = string.Empty;
    public string CityStateZip { get; set; } = string.Empty;
    public string ThemeJson { get; set; } = "{}";
    public string BookingRulesJson { get; set; } = "{}";
    public string PaymentRulesJson { get; set; } = "{}";
    public string ProviderConfigJson { get; set; } = "{}";
    public string HomePageConfigJson { get; set; } = "{}";
    public string SiteNavigationJson { get; set; } = "{}";
    public string LocalizationConfigJson { get; set; } = "{}";
    public string VendorPolicyJson { get; set; } = "{}";
    public bool IsSitePublished { get; set; } = true;
    public string? SiteDraftJson { get; set; }
    public DateTimeOffset? SiteDraftUpdatedAtUtc { get; set; }
    public DateTimeOffset? SitePublishedAtUtc { get; set; }
    public string? GoLiveGateModeOverride { get; set; }
    public int? MaxGuestCapacity { get; set; }
    public string? BusinessHoursSummary { get; set; }
    public string? ShortDescription { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public ICollection<TenantDomain> Domains { get; init; } = [];
}
