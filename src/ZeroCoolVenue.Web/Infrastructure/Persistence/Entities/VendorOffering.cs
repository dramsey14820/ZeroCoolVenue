using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VendorOffering : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid VenueVendorId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = VendorCategories.Other;
    public string PricingModel { get; set; } = VendorPricingModels.Flat;
    public int UnitPriceCents { get; set; }
    public int? MinimumGuestCount { get; set; }
    public int? MinimumChargeCents { get; set; }
    public int? MaxQuantity { get; set; }
    public int LeadTimeDays { get; set; }
    public int? FinalCountDeadlineDaysBeforeEvent { get; set; }
    public string? CapacityNote { get; set; }
    public bool IsVisibleOnStorefront { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public VenueVendor? VenueVendor { get; set; }
}
