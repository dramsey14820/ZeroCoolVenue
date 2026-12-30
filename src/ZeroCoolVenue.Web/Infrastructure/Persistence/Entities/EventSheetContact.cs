using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventSheetContact : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EventSheetId { get; set; }
    public string OwnerType { get; set; } = TimelineOwnerTypes.Venue;
    public string RoleLabel { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string Visibility { get; set; } = SheetContactVisibilities.VenueAndCouple;
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventSheet? EventSheet { get; set; }
}
