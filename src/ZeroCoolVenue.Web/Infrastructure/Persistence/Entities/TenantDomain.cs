using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class TenantDomain
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string HostName { get; set; } = string.Empty;
    public bool IsPrimary { get; set; }
    public bool SslVerified { get; set; }
    public string VerificationToken { get; set; } = string.Empty;
    public string VerificationStatus { get; set; } = DomainVerificationStatuses.Pending;
    public DateTimeOffset? LastVerificationAttemptUtc { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public string? LastVerificationError { get; set; }

    public Tenant Tenant { get; set; } = null!;
}
