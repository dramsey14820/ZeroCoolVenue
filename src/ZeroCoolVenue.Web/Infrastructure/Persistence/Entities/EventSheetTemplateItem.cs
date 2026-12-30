using ZeroCoolVenue.Shared.UI.Features.EventSheets;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

/// <summary>
/// Relative timeline item inside an EventSheetTemplate.
/// Shares nullable TenantId with its parent template (null = platform seed).
/// </summary>
public sealed class EventSheetTemplateItem
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid TemplateId { get; set; }
    public string AnchorType { get; set; } = TemplateAnchorTypes.EventStart;
    public int OffsetMinutes { get; set; }
    public int DurationMinutes { get; set; } = 30;
    public string Title { get; set; } = string.Empty;
    public string? TitleLocalizationKey { get; set; }
    public string Category { get; set; } = TimelineCategories.Other;
    public string DefaultOwnerType { get; set; } = TimelineOwnerTypes.Venue;
    public bool IsExclusive { get; set; }
    public string Visibility { get; set; } = TimelineVisibilities.Shared;
    public int SortOrder { get; set; }

    public EventSheetTemplate? Template { get; set; }
}
