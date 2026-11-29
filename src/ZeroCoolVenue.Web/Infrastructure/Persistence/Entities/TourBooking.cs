using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class TourBooking : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid LeadId { get; set; }
    public Guid? CustomerUserId { get; set; }
    public DateTimeOffset TourStartUtc { get; set; }
    public DateTimeOffset TourEndUtc { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ExternalCalendarEventId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public Lead? Lead { get; set; }
    public ApplicationUser? CustomerUser { get; set; }
}
