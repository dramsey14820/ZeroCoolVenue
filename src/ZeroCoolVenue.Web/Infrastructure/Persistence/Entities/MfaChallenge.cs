namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

/// <summary>
/// Platform-level MFA challenge record used for two-step login verification and Email/SMS MFA enrollment.
/// Intentionally NOT <see cref="Infrastructure.Tenancy.ITenantEntity"/> because Platform Administrators
/// and Marketplace Vendors authenticate on Platform Root without an active venue tenant.
/// </summary>
public sealed class MfaChallenge
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public string Purpose { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string? TargetDestination { get; set; }
    public string ChallengeTokenHash { get; set; } = string.Empty;
    public string? CodeHash { get; set; }
    public bool RememberMe { get; set; }
    public int FailedAttempts { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public int ResendCount { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? ConsumedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public ApplicationUser? User { get; set; }
}
