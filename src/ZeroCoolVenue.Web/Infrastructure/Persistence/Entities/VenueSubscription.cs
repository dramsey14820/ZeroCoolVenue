using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

/// <summary>
/// Per-venue ZeroCoolVenue software/SaaS subscription record (one per Tenant).
/// Intentionally platform-level (not ITenantEntity) so Platform Admin and billing flows
/// can manage each venue's subscription independently without affecting sibling locations.
/// </summary>
public sealed class VenueSubscription
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? BillingOwnerUserId { get; set; }
    public string BillingMode { get; set; } = SaasBillingModes.PerVenue;
    public string PlanCode { get; set; } = "standard-venue";
    public string Status { get; set; } = VenueSubscriptionStatuses.Active;
    public int MonthlyPriceCents { get; set; }
    public string Currency { get; set; } = "usd";
    public string Provider { get; set; } = "Stub";
    public string? ExternalSubscriptionId { get; set; }
    public DateTimeOffset CurrentPeriodStartUtc { get; set; }
    public DateTimeOffset CurrentPeriodEndUtc { get; set; }
    public DateTimeOffset? LapsedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public ApplicationUser? BillingOwnerUser { get; set; }
}
