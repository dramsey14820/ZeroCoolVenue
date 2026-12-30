using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventSheetWarningAck : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EventSheetId { get; set; }
    public string WarningCode { get; set; } = string.Empty;
    public string WarningFingerprint { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public Guid? AcknowledgedByUserId { get; set; }
    public string AcknowledgedByLabel { get; set; } = string.Empty;
    public DateTimeOffset AcknowledgedAtUtc { get; set; }
    public bool IsActive { get; set; } = true;

    public Tenant? Tenant { get; set; }
    public EventSheet? EventSheet { get; set; }
}
