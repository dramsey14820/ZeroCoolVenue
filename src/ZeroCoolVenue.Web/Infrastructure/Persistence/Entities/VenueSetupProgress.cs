using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VenueSetupProgress : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string State { get; set; } = SetupProgressStates.NotStarted;
    public int ProgressPercent { get; set; }
    public bool HasActiveDoneForYou { get; set; }
    public string? GateModeApplied { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? LastActivityAtUtc { get; set; }
    public DateTimeOffset? GoLiveAtUtc { get; set; }
    public int RemindersSentCount { get; set; }
    public DateTimeOffset? LastReminderSentAtUtc { get; set; }
    public bool RemindersOptedOut { get; set; }
    public bool ContractDeferred { get; set; }
    public DateTimeOffset? ContractDeferredAtUtc { get; set; }
    public Guid? ContractDeferredByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
