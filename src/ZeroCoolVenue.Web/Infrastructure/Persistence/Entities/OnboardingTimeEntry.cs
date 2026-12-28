using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class OnboardingTimeEntry : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string ActorType { get; set; } = OnboardingActorTypes.Owner;
    public Guid? ActorUserId { get; set; }
    public string? StepKey { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? EndedAtUtc { get; set; }
    public int ActiveMinutes { get; set; }
    public string Source { get; set; } = OnboardingTimeSources.Automatic;
    public bool IsDoneForYou { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
