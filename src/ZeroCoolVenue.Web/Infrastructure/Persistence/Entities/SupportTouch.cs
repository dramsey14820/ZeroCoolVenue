using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class SupportTouch : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string Channel { get; set; } = SupportTouchChannels.Call;
    public string? StepKey { get; set; }
    public string Topic { get; set; } = string.Empty;
    public int Minutes { get; set; }
    public string InitiatedBy { get; set; } = SupportTouchInitiators.Platform;
    public bool IsResolved { get; set; }
    public string? Note { get; set; }
    public Guid? LoggedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
