using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public static class VenueMembershipBackfiller
{
    /// <summary>
    /// Idempotently creates UserVenueMembership rows for legacy VenueAdmin users that only have
    /// ApplicationUser.TenantId set. Existing membership rows and customized roles are preserved.
    /// </summary>
    public static async Task<int> BackfillFromLegacyUsersAsync(
        AppDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var venueAdminRoleId = await dbContext.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueAdmin)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (!venueAdminRoleId.HasValue)
        {
            return 0;
        }

        var legacyAdmins = await (
            from user in dbContext.Users.AsNoTracking()
            join userRole in dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
            where userRole.RoleId == venueAdminRoleId.Value && user.TenantId.HasValue
            select new
            {
                user.Id,
                TenantId = user.TenantId!.Value,
                user.IsActive,
                user.CreatedAtUtc
            }).ToListAsync(cancellationToken);

        if (legacyAdmins.Count == 0)
        {
            return 0;
        }

        var existingMemberships = await dbContext.UserVenueMemberships
            .AsNoTracking()
            .Select(m => new
            {
                m.UserId,
                m.TenantId,
                m.IsPrimaryOwner,
                m.IsActive
            })
            .ToListAsync(cancellationToken);

        var existingPairs = existingMemberships
            .Select(m => (m.UserId, m.TenantId))
            .ToHashSet();

        var tenantsWithPrimaryOwner = existingMemberships
            .Where(m => m.IsPrimaryOwner && m.IsActive)
            .Select(m => m.TenantId)
            .ToHashSet();

        var nowUtc = timeProvider.GetUtcNow();
        var addedCount = 0;

        foreach (var admin in legacyAdmins
                     .OrderBy(a => a.TenantId)
                     .ThenByDescending(a => a.IsActive)
                     .ThenBy(a => a.CreatedAtUtc)
                     .ThenBy(a => a.Id))
        {
            if (!existingPairs.Add((admin.Id, admin.TenantId)))
            {
                continue;
            }

            var isPrimaryOwner = admin.IsActive && tenantsWithPrimaryOwner.Add(admin.TenantId);
            dbContext.UserVenueMemberships.Add(new UserVenueMembership
            {
                Id = Guid.NewGuid(),
                UserId = admin.Id,
                TenantId = admin.TenantId,
                Role = VenueMembershipRoles.Owner,
                IsPrimaryOwner = isPrimaryOwner,
                IsActive = admin.IsActive,
                CreatedAtUtc = admin.CreatedAtUtc == default ? nowUtc : admin.CreatedAtUtc,
                UpdatedAtUtc = nowUtc
            });

            addedCount++;
        }

        if (addedCount > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return addedCount;
    }
}
