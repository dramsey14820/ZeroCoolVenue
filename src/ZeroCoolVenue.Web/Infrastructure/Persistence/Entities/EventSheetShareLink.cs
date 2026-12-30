using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventSheetShareLink : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EventSheetId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public string Scope { get; set; } = SheetShareLinkScopes.ReadOnly;
    public string? Label { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public string CreatedByRole { get; set; } = EventSheetActorRoles.VenueManager;
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventSheet? EventSheet { get; set; }
}
