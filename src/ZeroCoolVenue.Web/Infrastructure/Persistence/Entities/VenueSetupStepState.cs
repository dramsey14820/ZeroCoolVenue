using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VenueSetupStepState : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string StepKey { get; set; } = string.Empty;
    public string Status { get; set; } = SetupStepStatuses.NotStarted;
    public string? CompletionSource { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public Guid? CompletedByUserId { get; set; }
    public string? CompletedByRole { get; set; }
    public string? AttestationNote { get; set; }
    public string? BlockedReason { get; set; }
    public DateTimeOffset? FirstOpenedAtUtc { get; set; }
    public int VisitCount { get; set; }
    public int ActiveMinutes { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
