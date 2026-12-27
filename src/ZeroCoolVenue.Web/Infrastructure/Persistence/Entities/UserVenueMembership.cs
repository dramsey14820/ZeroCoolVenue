using ZeroCoolVenue.Shared.UI.Features.Auth;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

/// <summary>
/// Platform-level user-to-venue membership with per-venue role (Owner, Manager, ReadOnly).
/// Intentionally not ITenantEntity so cross-venue authorization, login, switcher, and rollup
/// queries can resolve all memberships for a user without bypassing tenant filters.
/// </summary>
public sealed class UserVenueMembership
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid TenantId { get; set; }
    public string Role { get; set; } = VenueMembershipRoles.Owner;
    public bool IsPrimaryOwner { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public ApplicationUser? User { get; set; }
    public Tenant? Tenant { get; set; }
}
