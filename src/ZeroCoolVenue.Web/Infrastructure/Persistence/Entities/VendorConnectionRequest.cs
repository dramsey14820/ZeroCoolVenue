using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VendorConnectionRequest
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid VendorAccountId { get; set; }
    public string Direction { get; set; } = VendorConnectionDirections.VendorToVenue;
    public string Status { get; set; } = VendorConnectionStatuses.Pending;
    public string ProposedCategory { get; set; } = VendorCategories.Other;
    public string? Message { get; set; }
    public string? ResponseNote { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RespondedAtUtc { get; set; }
    public Guid? RespondedByUserId { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public VendorAccount? VendorAccount { get; set; }
}
