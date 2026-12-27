using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Infrastructure.Identity;

public static class IdentitySeeder
{
    private static readonly string[] AllRoles =
    [
        AppRoles.Administrator,
        AppRoles.VenueAdmin,
        AppRoles.VenueCustomer,
        AppRoles.Vendor
    ];

    public static async Task SeedRolesAsync(
        RoleManager<IdentityRole<Guid>> roleManager,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roleManager);
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var roleName in AllRoles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!await roleManager.RoleExistsAsync(roleName))
            {
                var result = await roleManager.CreateAsync(new IdentityRole<Guid>(roleName));
                if (!result.Succeeded)
                {
                    var errors = string.Join("; ", result.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"Failed to create role '{roleName}': {errors}");
                }
            }
        }
    }

    public static async Task<ApplicationUser> EnsureUserAsync(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        TimeProvider timeProvider,
        string email,
        string password,
        string fullName,
        string role,
        Guid? tenantId,
        bool isActive = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(roleManager);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        cancellationToken.ThrowIfCancellationRequested();

        var isPlatformScopedRole = string.Equals(role, AppRoles.Administrator, StringComparison.Ordinal)
            || string.Equals(role, AppRoles.Vendor, StringComparison.Ordinal);
        if (isPlatformScopedRole && tenantId.HasValue)
        {
            throw new ArgumentException($"Role '{role}' accounts must have TenantId = null.", nameof(tenantId));
        }

        if (!isPlatformScopedRole && !tenantId.HasValue)
        {
            throw new ArgumentException($"Role '{role}' requires a non-null TenantId.", nameof(tenantId));
        }

        await SeedRolesAsync(roleManager, cancellationToken);

        var normalizedEmail = email.Trim();
        var existing = await userManager.FindByEmailAsync(normalizedEmail);
        if (existing is not null)
        {
            if (!await userManager.IsInRoleAsync(existing, role))
            {
                var addRoleResult = await userManager.AddToRoleAsync(existing, role);
                if (!addRoleResult.Succeeded)
                {
                    var errors = string.Join("; ", addRoleResult.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"Failed to assign role '{role}' to '{normalizedEmail}': {errors}");
                }
            }

            return existing;
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = normalizedEmail,
            Email = normalizedEmail,
            FullName = fullName.Trim(),
            TenantId = tenantId,
            IsActive = isActive,
            CreatedAtUtc = timeProvider.GetUtcNow()
        };

        var createResult = await userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
        {
            var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Failed to create user '{normalizedEmail}': {errors}");
        }

        var roleResult = await userManager.AddToRoleAsync(user, role);
        if (!roleResult.Succeeded)
        {
            var errors = string.Join("; ", roleResult.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Failed to assign role '{role}' to '{normalizedEmail}': {errors}");
        }

        return user;
    }

    public static async Task<ApplicationUser> EnsureVenueMemberAsync(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        TimeProvider timeProvider,
        string email,
        string password,
        string fullName,
        Guid tenantId,
        string venueRole,
        bool isPrimaryOwner = false,
        bool isActive = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        if (!VenueMembershipRoles.IsValid(venueRole))
        {
            throw new ArgumentException($"Invalid venue membership role '{venueRole}'.", nameof(venueRole));
        }

        var user = await EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email,
            password,
            fullName,
            AppRoles.VenueAdmin,
            tenantId,
            isActive: true,
            cancellationToken: cancellationToken);

        var nowUtc = timeProvider.GetUtcNow();
        var existing = await dbContext.UserVenueMemberships
            .FirstOrDefaultAsync(m => m.UserId == user.Id && m.TenantId == tenantId, cancellationToken);

        if (isPrimaryOwner && isActive)
        {
            var otherPrimaries = await dbContext.UserVenueMemberships
                .Where(m => m.TenantId == tenantId && m.IsPrimaryOwner && m.UserId != user.Id)
                .ToListAsync(cancellationToken);
            if (otherPrimaries.Count > 0)
            {
                foreach (var other in otherPrimaries)
                {
                    other.IsPrimaryOwner = false;
                    other.UpdatedAtUtc = nowUtc;
                }

                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        if (existing is null)
        {
            dbContext.UserVenueMemberships.Add(new UserVenueMembership
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                TenantId = tenantId,
                Role = venueRole.Trim(),
                IsPrimaryOwner = isPrimaryOwner && isActive && string.Equals(venueRole.Trim(), VenueMembershipRoles.Owner, StringComparison.Ordinal),
                IsActive = isActive,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            });
        }
        else
        {
            existing.Role = venueRole.Trim();
            existing.IsPrimaryOwner = isPrimaryOwner && isActive && string.Equals(venueRole.Trim(), VenueMembershipRoles.Owner, StringComparison.Ordinal);
            existing.IsActive = isActive;
            existing.UpdatedAtUtc = nowUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return user;
    }
}
