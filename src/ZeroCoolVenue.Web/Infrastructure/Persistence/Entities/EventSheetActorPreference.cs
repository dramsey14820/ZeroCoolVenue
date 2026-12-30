using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventSheetActorPreference : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EventSheetId { get; set; }
    public string ActorKey { get; set; } = string.Empty;
    public string ActorRole { get; set; } = EventSheetActorRoles.Couple;
    public string? RecipientEmail { get; set; }
    public string? Locale { get; set; }
    public string NotificationMode { get; set; } = SheetNotificationModes.Default;
    public TimeOnly? QuietHoursOverrideStartLocal { get; set; }
    public TimeOnly? QuietHoursOverrideEndLocal { get; set; }
    public DateTimeOffset? LastSeenAtUtc { get; set; }
    public DateTimeOffset? LastDigestSentAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventSheet? EventSheet { get; set; }
}
