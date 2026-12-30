using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventSheetChangeLog : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EventSheetId { get; set; }
    public Guid? ActorUserId { get; set; }
    public string ActorRole { get; set; } = EventSheetActorRoles.System;
    public string ActorDisplayName { get; set; } = string.Empty;
    public string ChangeType { get; set; } = EventSheetChangeTypes.SheetCreated;
    public string? EntityType { get; set; }
    public Guid? EntityId { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string TargetVisibility { get; set; } = TimelineVisibilities.Shared;
    public Guid? AffectedVendorEntryId { get; set; }
    public bool ForceImmediateNotification { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventSheet? EventSheet { get; set; }
}
