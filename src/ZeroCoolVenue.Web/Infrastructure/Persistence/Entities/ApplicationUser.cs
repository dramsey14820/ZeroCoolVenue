using Microsoft.AspNetCore.Identity;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public Guid? TenantId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }

    public bool MfaEnabled { get; set; }
    public bool MfaAuthenticatorEnabled { get; set; }
    public string? MfaAuthenticatorKeyProtected { get; set; }
    public long? MfaLastTotpStep { get; set; }
    public bool MfaEmailEnabled { get; set; }
    public bool MfaSmsEnabled { get; set; }
    public string? MfaPhoneNumber { get; set; }
    public string MfaRecoveryCodesHashJson { get; set; } = "[]";
    public bool SmsOptOut { get; set; }
    public DateTimeOffset? SmsOptOutUpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
}
