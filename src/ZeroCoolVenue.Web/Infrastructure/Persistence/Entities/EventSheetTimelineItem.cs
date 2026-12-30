using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventSheetTimelineItem : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EventSheetId { get; set; }
    public int DayOffset { get; set; }
    public TimeOnly StartTimeLocal { get; set; }
    public int DurationMinutes { get; set; } = 30;
    public string Title { get; set; } = string.Empty;
    public string? TitleLocalizationKey { get; set; }
    public string Category { get; set; } = TimelineCategories.Other;
    public string OwnerType { get; set; } = TimelineOwnerTypes.Venue;
    public Guid? OwnerVendorEntryId { get; set; }
    public string? OwnerLabel { get; set; }
    public string? Location { get; set; }
    public string? Notes { get; set; }
    public string Visibility { get; set; } = TimelineVisibilities.Shared;
    public bool IsExclusive { get; set; }
    public int SortOrder { get; set; }
    public string Source { get; set; } = TimelineItemSources.Manual;
    public Guid? LinkedVendorEntryId { get; set; }
    public string? LinkedVendorTimeRole { get; set; }
    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public Guid? DeletedByUserId { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventSheet? EventSheet { get; set; }
}
