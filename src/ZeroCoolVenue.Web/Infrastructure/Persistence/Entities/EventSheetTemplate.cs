using ZeroCoolVenue.Shared.UI.Features.EventSheets;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

/// <summary>
/// Event-type template for day-of event sheets.
/// Intentionally does not implement ITenantEntity because platform seed templates have TenantId = null
/// and are read-visible to all venues; AppDbContext applies a dedicated tenant-or-seed query filter.
/// </summary>
public sealed class EventSheetTemplate
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public bool IsPlatformSeed { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameLocalizationKey { get; set; }
    public string EventType { get; set; } = EventTemplateTypes.Custom;
    public Guid? DefaultPackageId { get; set; }
    public string? DefaultLayoutNotes { get; set; }
    public string DefaultContactPromptsJson { get; set; } = "[]";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventPackage? DefaultPackage { get; set; }
    public ICollection<EventSheetTemplateItem> Items { get; init; } = [];
}
