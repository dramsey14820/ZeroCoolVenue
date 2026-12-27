using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VendorInvite : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid VenueVendorId { get; set; }
    public string InviteeName { get; set; } = string.Empty;
    public string Category { get; set; } = VendorCategories.Other;
    public string InviteeEmail { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public string Status { get; set; } = VendorInviteStatuses.Pending;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public VenueVendor? VenueVendor { get; set; }
}
