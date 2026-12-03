using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VenueSpace : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int CapacityMin { get; set; }
    public int CapacityMax { get; set; }
    public string Description { get; set; } = string.Empty;
    public string AmenitiesJson { get; set; } = "[]";
    public string PresentationJson { get; set; } = "{}";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public Tenant Tenant { get; set; } = null!;
}
