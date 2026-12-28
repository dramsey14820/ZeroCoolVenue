using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VenueStripeConnection : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string? StripeAccountId { get; set; }
    public string State { get; set; } = StripeConnectionStates.NotConnected;
    public bool ChargesEnabled { get; set; }
    public bool PayoutsEnabled { get; set; }
    public bool DetailsSubmitted { get; set; }
    public string RequirementsDueJson { get; set; } = "[]";
    public bool IsLiveMode { get; set; }
    public Guid? ConnectedByUserId { get; set; }
    public DateTimeOffset? ConnectedAtUtc { get; set; }
    public Guid? DisconnectedByUserId { get; set; }
    public DateTimeOffset? DisconnectedAtUtc { get; set; }
    public DateTimeOffset? LastRefreshedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
