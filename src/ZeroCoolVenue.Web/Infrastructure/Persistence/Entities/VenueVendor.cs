using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VenueVendor : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid VendorAccountId { get; set; }
    public string PrimaryCategory { get; set; } = VendorCategories.Other;
    public string ApprovalStatus { get; set; } = VenueVendorApprovalStatuses.Invited;
    public string? DisplayNameOverride { get; set; }
    public string? DescriptionOverride { get; set; }
    public string PhotoUrlsJson { get; set; } = "[]";
    public string? LoadInNotes { get; set; }
    public bool ManagedByVenue { get; set; }
    public bool IsVisibleOnStorefront { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset? SuspendedOrRemovedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public VendorAccount? VendorAccount { get; set; }
    public ICollection<VendorOffering> Offerings { get; init; } = [];
    public ICollection<VendorDocument> Documents { get; init; } = [];
    public ICollection<VendorRosterPerson> RosterPeople { get; init; } = [];
}
