using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

/// <summary>
/// Platform-level vendor business/login identity. Intentionally not ITenantEntity so one vendor login
/// can be listed in the open platform marketplace and independently approved at multiple venues over time.
/// </summary>
public sealed class VendorAccount
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? WebsiteUrl { get; set; }
    public string? Description { get; set; }
    public string? Bio { get; set; }
    public string? LogoUrl { get; set; }
    public string PrimaryCategory { get; set; } = VendorCategories.Other;
    public string? ServiceAreaCity { get; set; }
    public string? ServiceAreaState { get; set; }
    public string? ServiceAreaZip { get; set; }
    public int? ServiceRadiusMiles { get; set; }
    public int? YearsInBusiness { get; set; }
    public string? PriceTier { get; set; }
    public bool IsListedInMarketplace { get; set; }
    public bool IsSelfRegistered { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public ApplicationUser? User { get; set; }
    public ICollection<VenueVendor> VenueVendors { get; init; } = [];
    public ICollection<VendorPortfolioMedia> PortfolioMedia { get; init; } = [];
}
