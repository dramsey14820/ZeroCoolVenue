using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class ReviewOptOut : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string EmailHash { get; set; } = string.Empty;
    public string Source { get; set; } = ReviewOptOutSources.EmailLink;
    public DateTimeOffset OptedOutAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
}
