using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VendorAvailabilityOverride
{
    public Guid Id { get; set; }
    public Guid VendorAccountId { get; set; }
    public DateOnly Date { get; set; }
    public string Status { get; set; } = VendorAvailabilityOverrideStatuses.Unavailable;
    public int? MaxEventsOverride { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public VendorAccount? VendorAccount { get; set; }
}
