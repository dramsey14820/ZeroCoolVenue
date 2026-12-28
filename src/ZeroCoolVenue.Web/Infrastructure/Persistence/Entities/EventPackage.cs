using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventPackage : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string GuestTierLabel { get; set; } = string.Empty;
    public string IncludedSpacesJson { get; set; } = "[]";
    public string FeaturesJson { get; set; } = "[]";
    public string PresentationJson { get; set; } = "{}";
    public string PriceDisplay { get; set; } = string.Empty;
    public int? PriceCents { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSample { get; set; }
    public bool IsDraft { get; set; }
    public string? DurationLabel { get; set; }
    public string? Description { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
