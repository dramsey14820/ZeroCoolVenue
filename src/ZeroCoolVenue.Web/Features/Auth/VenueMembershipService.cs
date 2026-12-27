using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.Auth;

public sealed class VenueMembershipService : IVenueMembershipService
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly TimeProvider _timeProvider;

    public VenueMembershipService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(roleManager);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _userManager = userManager;
        _roleManager = roleManager;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<UserVenueSummaryDto>> GetUserVenuesAsync(
        Guid userId,
        bool includeInactiveTenants = false,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return [];
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var user = await dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null || !user.IsActive)
        {
            return [];
        }

        var allUserMemberships = await dbContext.UserVenueMemberships
            .AsNoTracking()
            .Include(m => m.Tenant)
            .Where(m => m.UserId == userId)
            .ToListAsync(cancellationToken);

        if (allUserMemberships.Count > 0)
        {
            return allUserMemberships
                .Where(m => m.IsActive
                    && m.Tenant is not null
                    && (includeInactiveTenants || m.Tenant.IsActive))
                .OrderByDescending(m => m.IsPrimaryOwner)
                .ThenBy(m => m.Tenant!.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Tenant!.Slug, StringComparer.OrdinalIgnoreCase)
                .Select(m => new UserVenueSummaryDto(
                    TenantId: m.TenantId,
                    Slug: m.Tenant!.Slug,
                    Name: m.Tenant.Name,
                    CityStateZip: m.Tenant.CityStateZip,
                    Role: m.Role,
                    IsPrimaryOwner: m.IsPrimaryOwner,
                    TenantIsActive: m.Tenant.IsActive))
                .ToList();
        }

        // Legacy fallback ONLY when user has zero membership rows anywhere in user_venue_memberships.
        if (!user.TenantId.HasValue || !await IsLegacyVenueAdminAsync(dbContext, userId, cancellationToken))
        {
            return [];
        }

        var legacyTenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == user.TenantId.Value, cancellationToken);

        if (legacyTenant is null || (!includeInactiveTenants && !legacyTenant.IsActive))
        {
            return [];
        }

        return
        [
            new UserVenueSummaryDto(
                TenantId: legacyTenant.Id,
                Slug: legacyTenant.Slug,
                Name: legacyTenant.Name,
                CityStateZip: legacyTenant.CityStateZip,
                Role: VenueMembershipRoles.Owner,
                IsPrimaryOwner: true,
                TenantIsActive: legacyTenant.IsActive)
        ];
    }

    public async Task<VenueMembershipDto?> GetMembershipAsync(
        Guid userId,
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || tenantId == Guid.Empty)
        {
            return null;
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var membership = await dbContext.UserVenueMemberships
            .AsNoTracking()
            .Include(m => m.User)
            .Include(m => m.Tenant)
            .FirstOrDefaultAsync(m => m.UserId == userId && m.TenantId == tenantId, cancellationToken);

        return membership is null ? null : MapDto(membership);
    }

    public async Task<string?> GetEffectiveRoleAsync(
        Guid userId,
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || tenantId == Guid.Empty)
        {
            return null;
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var user = await dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null || !user.IsActive)
        {
            return null;
        }

        var anyMembershipExists = await dbContext.UserVenueMemberships
            .AsNoTracking()
            .AnyAsync(m => m.UserId == userId, cancellationToken);

        if (anyMembershipExists)
        {
            var membership = await dbContext.UserVenueMemberships
                .AsNoTracking()
                .Include(m => m.Tenant)
                .FirstOrDefaultAsync(m => m.UserId == userId && m.TenantId == tenantId, cancellationToken);

            if (membership is null
                || !membership.IsActive
                || membership.Tenant is null
                || !membership.Tenant.IsActive)
            {
                return null;
            }

            return membership.Role;
        }

        // Legacy fallback ONLY when user has zero rows in user_venue_memberships.
        if (!user.TenantId.HasValue
            || user.TenantId.Value != tenantId
            || !await IsLegacyVenueAdminAsync(dbContext, userId, cancellationToken))
        {
            return null;
        }

        var tenantIsActive = await dbContext.Tenants
            .AsNoTracking()
            .AnyAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

        return tenantIsActive ? VenueMembershipRoles.Owner : null;
    }

    public async Task<bool> HasAccessAsync(
        Guid userId,
        Guid tenantId,
        string minimumRole = VenueMembershipRoles.ReadOnly,
        CancellationToken cancellationToken = default)
    {
        if (!VenueMembershipRoles.IsValid(minimumRole))
        {
            return false;
        }

        var role = await GetEffectiveRoleAsync(userId, tenantId, cancellationToken);
        return VenueMembershipRoles.MeetsMinimum(role, minimumRole);
    }

    public async Task<VenueMembershipResult<VenueMembershipDto>> UpsertMembershipAsync(
        UpsertVenueMembershipRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var role = request.Role?.Trim() ?? string.Empty;
        if (!VenueMembershipRoles.IsValid(role))
        {
            return VenueMembershipResult.Fail<VenueMembershipDto>(
                StatusCodes.Status400BadRequest,
                $"Role must be one of: {string.Join(", ", VenueMembershipRoles.All)}.");
        }

        if (request.IsPrimaryOwner && (!string.Equals(role, VenueMembershipRoles.Owner, StringComparison.Ordinal) || !request.IsActive))
        {
            return VenueMembershipResult.Fail<VenueMembershipDto>(
                StatusCodes.Status400BadRequest,
                "Only an active Owner membership can be designated as primary owner.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var user = await dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken);

        if (user is null)
        {
            return VenueMembershipResult.Fail<VenueMembershipDto>(
                StatusCodes.Status404NotFound,
                "User not found.");
        }

        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == request.TenantId, cancellationToken);

        if (tenant is null)
        {
            return VenueMembershipResult.Fail<VenueMembershipDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant not found.");
        }

        var identityUser = await _userManager.FindByIdAsync(request.UserId.ToString());
        if (identityUser is null)
        {
            return VenueMembershipResult.Fail<VenueMembershipDto>(
                StatusCodes.Status404NotFound,
                "User not found.");
        }

        var identityRoles = await _userManager.GetRolesAsync(identityUser);
        if (identityRoles.Contains(AppRoles.Administrator, StringComparer.Ordinal))
        {
            return VenueMembershipResult.Fail<VenueMembershipDto>(
                StatusCodes.Status400BadRequest,
                "Platform Administrator accounts already have cross-venue access and cannot be assigned venue memberships.");
        }

        if (identityRoles.Contains(AppRoles.Vendor, StringComparer.Ordinal))
        {
            return VenueMembershipResult.Fail<VenueMembershipDto>(
                StatusCodes.Status409Conflict,
                "Vendor accounts cannot be granted venue admin/staff memberships.");
        }

        var existing = await dbContext.UserVenueMemberships
            .FirstOrDefaultAsync(
                m => m.UserId == request.UserId && m.TenantId == request.TenantId,
                cancellationToken);

        var hasAnyExistingMembership = existing is not null
            || await dbContext.UserVenueMemberships
                .AsNoTracking()
                .AnyAsync(m => m.UserId == request.UserId, cancellationToken);

        if (existing is not null
            && existing.IsActive
            && string.Equals(existing.Role, VenueMembershipRoles.Owner, StringComparison.Ordinal)
            && (!request.IsActive || !string.Equals(role, VenueMembershipRoles.Owner, StringComparison.Ordinal)))
        {
            var otherActiveOwners = await dbContext.UserVenueMemberships
                .AsNoTracking()
                .CountAsync(
                    m => m.TenantId == request.TenantId
                         && m.UserId != request.UserId
                         && m.IsActive
                         && m.Role == VenueMembershipRoles.Owner,
                    cancellationToken);

            if (otherActiveOwners == 0)
            {
                return VenueMembershipResult.Fail<VenueMembershipDto>(
                    StatusCodes.Status400BadRequest,
                    "Cannot demote or deactivate the last active Owner for this venue.");
            }
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var isRelational = dbContext.Database.IsRelational();
        await using var transaction = isRelational
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        if (request.IsPrimaryOwner)
        {
            var currentPrimaries = await dbContext.UserVenueMemberships
                .Where(m => m.TenantId == request.TenantId && m.IsPrimaryOwner && m.UserId != request.UserId)
                .ToListAsync(cancellationToken);

            if (currentPrimaries.Count > 0)
            {
                foreach (var primary in currentPrimaries)
                {
                    primary.IsPrimaryOwner = false;
                    primary.UpdatedAtUtc = nowUtc;
                }

                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        var created = false;
        if (!hasAnyExistingMembership
            && identityUser.TenantId.HasValue
            && identityUser.TenantId.Value != request.TenantId
            && identityRoles.Contains(AppRoles.VenueAdmin, StringComparer.Ordinal))
        {
            var legacyTenantId = identityUser.TenantId.Value;
            var legacyHasPrimary = await dbContext.UserVenueMemberships
                .AsNoTracking()
                .AnyAsync(m => m.TenantId == legacyTenantId && m.IsPrimaryOwner && m.IsActive, cancellationToken);

            dbContext.UserVenueMemberships.Add(new UserVenueMembership
            {
                Id = Guid.NewGuid(),
                UserId = request.UserId,
                TenantId = legacyTenantId,
                Role = VenueMembershipRoles.Owner,
                IsPrimaryOwner = identityUser.IsActive && !legacyHasPrimary,
                IsActive = identityUser.IsActive,
                CreatedAtUtc = identityUser.CreatedAtUtc == default ? nowUtc : identityUser.CreatedAtUtc,
                UpdatedAtUtc = nowUtc
            });
        }

        if (existing is null)
        {
            created = true;
            existing = new UserVenueMembership
            {
                Id = Guid.NewGuid(),
                UserId = request.UserId,
                TenantId = request.TenantId,
                Role = role,
                IsPrimaryOwner = request.IsPrimaryOwner,
                IsActive = request.IsActive,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };
            dbContext.UserVenueMemberships.Add(existing);
        }
        else
        {
            existing.Role = role;
            existing.IsPrimaryOwner = request.IsPrimaryOwner;
            existing.IsActive = request.IsActive;
            existing.UpdatedAtUtc = nowUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        if (request.IsActive && !identityRoles.Contains(AppRoles.VenueAdmin, StringComparer.Ordinal))
        {
            await IdentitySeeder.SeedRolesAsync(_roleManager, cancellationToken);
            var addRoleResult = await _userManager.AddToRoleAsync(identityUser, AppRoles.VenueAdmin);
            if (!addRoleResult.Succeeded)
            {
                var errors = string.Join("; ", addRoleResult.Errors.Select(e => e.Description));
                return VenueMembershipResult.Fail<VenueMembershipDto>(StatusCodes.Status500InternalServerError, errors);
            }
        }

        if (!identityUser.TenantId.HasValue)
        {
            identityUser.TenantId = request.TenantId;
            await _userManager.UpdateAsync(identityUser);
        }

        var dto = new VenueMembershipDto(
            Id: existing.Id,
            UserId: user.Id,
            FullName: user.FullName,
            Email: user.Email ?? string.Empty,
            TenantId: tenant.Id,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            Role: existing.Role,
            IsPrimaryOwner: existing.IsPrimaryOwner,
            IsActive: existing.IsActive,
            CreatedAtUtc: existing.CreatedAtUtc,
            UpdatedAtUtc: existing.UpdatedAtUtc);

        return VenueMembershipResult.Ok(dto, created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }

    public async Task<VenueMembershipResult> DeactivateMembershipAsync(
        Guid userId,
        Guid tenantId,
        bool allowRemoveLastVenue = false,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var membership = await dbContext.UserVenueMemberships
            .FirstOrDefaultAsync(m => m.UserId == userId && m.TenantId == tenantId, cancellationToken);

        if (membership is null)
        {
            return VenueMembershipResult.Fail(StatusCodes.Status404NotFound, "Venue membership not found.");
        }

        if (!membership.IsActive)
        {
            return VenueMembershipResult.Ok();
        }

        if (string.Equals(membership.Role, VenueMembershipRoles.Owner, StringComparison.Ordinal))
        {
            var otherActiveOwners = await dbContext.UserVenueMemberships
                .AsNoTracking()
                .CountAsync(
                    m => m.TenantId == tenantId
                         && m.UserId != userId
                         && m.IsActive
                         && m.Role == VenueMembershipRoles.Owner,
                    cancellationToken);

            if (otherActiveOwners == 0)
            {
                return VenueMembershipResult.Fail(
                    StatusCodes.Status400BadRequest,
                    "Cannot deactivate the last active Owner for this venue.");
            }
        }

        if (!allowRemoveLastVenue)
        {
            var activeVenuesForUser = await dbContext.UserVenueMemberships
                .AsNoTracking()
                .CountAsync(m => m.UserId == userId && m.IsActive, cancellationToken);

            if (activeVenuesForUser <= 1)
            {
                return VenueMembershipResult.Fail(
                    StatusCodes.Status400BadRequest,
                    "Cannot remove a user's last active venue without platform administrator involvement.");
            }
        }

        membership.IsActive = false;
        membership.IsPrimaryOwner = false;
        membership.UpdatedAtUtc = _timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken);

        return VenueMembershipResult.Ok();
    }

    private static async Task<bool> IsLegacyVenueAdminAsync(
        AppDbContext dbContext,
        Guid userId,
        CancellationToken cancellationToken) =>
        await (
            from userRole in dbContext.UserRoles.AsNoTracking()
            join role in dbContext.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where userRole.UserId == userId && role.Name == AppRoles.VenueAdmin
            select userRole.UserId).AnyAsync(cancellationToken);

    private static VenueMembershipDto MapDto(UserVenueMembership membership) =>
        new(
            Id: membership.Id,
            UserId: membership.UserId,
            FullName: membership.User?.FullName ?? string.Empty,
            Email: membership.User?.Email ?? string.Empty,
            TenantId: membership.TenantId,
            VenueName: membership.Tenant?.Name ?? string.Empty,
            VenueSlug: membership.Tenant?.Slug ?? string.Empty,
            Role: membership.Role,
            IsPrimaryOwner: membership.IsPrimaryOwner,
            IsActive: membership.IsActive,
            CreatedAtUtc: membership.CreatedAtUtc,
            UpdatedAtUtc: membership.UpdatedAtUtc);
}
