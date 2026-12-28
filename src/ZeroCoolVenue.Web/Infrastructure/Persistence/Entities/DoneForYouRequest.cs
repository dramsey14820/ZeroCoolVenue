using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class DoneForYouRequest : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? RequestedByUserId { get; set; }
    public DateTimeOffset RequestedAtUtc { get; set; }
    public string Scope { get; set; } = DoneForYouScopes.WholeSetup;
    public string StepKeysJson { get; set; } = "[]";
    public string ContactPreference { get; set; } = SupportTouchChannels.Call;
    public string ContactValue { get; set; } = string.Empty;
    public string Status { get; set; } = DoneForYouStatuses.Requested;
    public int? QuoteAmountCents { get; set; }
    public string? QuoteNote { get; set; }
    public string? PlatformNotes { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
