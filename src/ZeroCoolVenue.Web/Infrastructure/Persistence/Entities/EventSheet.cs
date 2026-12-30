using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventSheet : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ReservationId { get; set; }
    public string State { get; set; } = EventSheetStates.Draft;
    public DateOnly EventDate { get; set; }
    public TimeOnly RentalStartLocal { get; set; } = new(10, 0);
    public TimeOnly RentalEndLocal { get; set; } = new(22, 0);
    public string VenueTimeZoneId { get; set; } = "America/Chicago";
    public string PackageNameSnapshot { get; set; } = string.Empty;
    public int? BookedGuestCount { get; set; }
    public int? FinalGuestCount { get; set; }
    public Guid? FinalGuestCountUpdatedByUserId { get; set; }
    public string? FinalGuestCountUpdatedByLabel { get; set; }
    public DateTimeOffset? FinalGuestCountUpdatedAtUtc { get; set; }
    public string? AllDayNotes { get; set; }
    public string? LayoutNotes { get; set; }
    public int? TablesCount { get; set; }
    public string? TablesType { get; set; }
    public int? ChairsCount { get; set; }
    public string? HeadTableStageNotes { get; set; }
    public Guid? DiagramMediaId { get; set; }
    public string? DiagramCaption { get; set; }
    public string AdditionalDiagramsJson { get; set; } = "[]";
    public Guid? AppliedTemplateId { get; set; }
    public string? AppliedTemplateNameSnapshot { get; set; }
    public DateTimeOffset? FinalizedAtUtc { get; set; }
    public Guid? FinalizedByUserId { get; set; }
    public DateTimeOffset? ArchivedAtUtc { get; set; }
    public string? ArchivedReason { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventReservation? Reservation { get; set; }
    public ICollection<EventSheetTimelineItem> TimelineItems { get; init; } = [];
    public ICollection<EventSheetVendorEntry> VendorEntries { get; init; } = [];
    public ICollection<EventSheetContact> Contacts { get; init; } = [];
    public ICollection<EventSheetChangeLog> ChangeLogs { get; init; } = [];
    public ICollection<EventSheetShareLink> ShareLinks { get; init; } = [];
    public ICollection<EventSheetActorPreference> ActorPreferences { get; init; } = [];
    public ICollection<EventSheetWarningAck> WarningAcks { get; init; } = [];
}
