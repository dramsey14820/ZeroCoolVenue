using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class GoLiveReview : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? RequestedByUserId { get; set; }
    public DateTimeOffset RequestedAtUtc { get; set; }
    public string Decision { get; set; } = GoLiveReviewDecisions.Pending;
    public Guid? DecidedByUserId { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? Note { get; set; }
    public string GateModeApplied { get; set; } = GoLiveGateModes.FirstGoLiveOnly;
    public string ChecklistSnapshotJson { get; set; } = "{}";

    public Tenant Tenant { get; set; } = null!;
}
