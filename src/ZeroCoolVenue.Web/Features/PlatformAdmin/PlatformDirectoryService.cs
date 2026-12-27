using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web.Infrastructure.Persistence;

namespace ZeroCoolVenue.Web.Features.PlatformAdmin;

public sealed class PlatformDirectoryService : IPlatformDirectoryService
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;

    public PlatformDirectoryService(IDbContextFactory<AppDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        _dbContextFactory = dbContextFactory;
    }

    public async Task<PlatformResult<IReadOnlyList<TenantSummaryResponse>>> GetTenantsAsync(
        string? statusFilter = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var query = db.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .AsQueryable();

        var normalized = (statusFilter ?? "all").Trim().ToLowerInvariant();
        if (normalized == "active")
        {
            query = query.Where(t => t.IsActive);
        }
        else if (normalized == "suspended")
        {
            query = query.Where(t => !t.IsActive);
        }

        var tenants = await query
            .OrderBy(t => t.Name)
            .ToListAsync(cancellationToken);

        var activeAdminsByTenant = await LoadActiveAdminSeatCountsAsync(db, cancellationToken);

        IReadOnlyList<TenantSummaryResponse> summaries = tenants.Select(t =>
        {
            var primaryDomain = t.Domains
                .OrderByDescending(d => d.IsPrimary)
                .ThenBy(d => d.HostName, StringComparer.Ordinal)
                .FirstOrDefault()?.HostName;

            var usedSeats = activeAdminsByTenant.TryGetValue(t.Id, out var count) ? count : 0;

            return new TenantSummaryResponse(
                Id: t.Id,
                Name: t.Name,
                Slug: t.Slug,
                IsActive: t.IsActive,
                TimeZoneId: t.TimeZoneId,
                MaxAdminSeats: t.MaxAdminSeats,
                UsedAdminSeats: usedSeats,
                PrimaryHostName: primaryDomain,
                CreatedAtUtc: t.CreatedAtUtc);
        }).ToList();

        return PlatformResult.Ok(summaries);
    }

    public async Task<PlatformResult<IReadOnlyList<PlatformVenueAdminSummaryDto>>> GetVenueAdminsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenantsById = await db.Tenants
            .AsNoTracking()
            .ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);

        var membershipRows = await db.UserVenueMemberships
            .AsNoTracking()
            .Where(m => m.User != null)
            .Select(m => new
            {
                m.UserId,
                m.TenantId,
                m.IsPrimaryOwner,
                FullName = m.User!.FullName,
                Email = m.User!.Email ?? m.User!.UserName ?? string.Empty,
                UserIsActive = m.User!.IsActive,
                CreatedAtUtc = m.User!.CreatedAtUtc
            })
            .ToListAsync(cancellationToken);

        var byUser = new Dictionary<Guid, PlatformVenueAdminSummaryDto>();

        foreach (var group in membershipRows.GroupBy(r => r.UserId))
        {
            var first = group.First();
            var orderedVenues = group
                .OrderByDescending(g => g.IsPrimaryOwner)
                .Select(g => tenantsById.TryGetValue(g.TenantId, out var name) ? name : g.TenantId.ToString())
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var venueSummary = orderedVenues.Count switch
            {
                0 => "Unassigned",
                1 => orderedVenues[0],
                _ => $"{orderedVenues[0]} (+{orderedVenues.Count - 1} more)"
            };

            byUser[group.Key] = new PlatformVenueAdminSummaryDto(
                UserId: group.Key,
                FullName: first.FullName,
                Email: first.Email,
                IsActive: first.UserIsActive,
                CreatedAtUtc: first.CreatedAtUtc,
                VenueCount: orderedVenues.Count,
                PrimaryVenueSummary: venueSummary);
        }

        var venueAdminRoleId = await db.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueAdmin)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (venueAdminRoleId.HasValue)
        {
            var legacyAdmins = await (
                from user in db.Users.AsNoTracking()
                join userRole in db.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
                where userRole.RoleId == venueAdminRoleId.Value && user.TenantId.HasValue
                select new
                {
                    user.Id,
                    user.FullName,
                    Email = user.Email ?? user.UserName ?? string.Empty,
                    user.IsActive,
                    user.CreatedAtUtc,
                    TenantId = user.TenantId!.Value
                }).ToListAsync(cancellationToken);

            foreach (var item in legacyAdmins)
            {
                if (byUser.ContainsKey(item.Id))
                {
                    continue;
                }

                var venueName = tenantsById.TryGetValue(item.TenantId, out var name) ? name : item.TenantId.ToString();
                byUser[item.Id] = new PlatformVenueAdminSummaryDto(
                    UserId: item.Id,
                    FullName: item.FullName,
                    Email: item.Email,
                    IsActive: item.IsActive,
                    CreatedAtUtc: item.CreatedAtUtc,
                    VenueCount: 1,
                    PrimaryVenueSummary: venueName);
            }
        }

        IReadOnlyList<PlatformVenueAdminSummaryDto> results = byUser.Values
            .OrderBy(a => a.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Email, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return PlatformResult.Ok(results);
    }

    public async Task<PlatformResult<PlatformVenueAdminDetailDto>> GetVenueAdminByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null)
        {
            return PlatformResult.Fail<PlatformVenueAdminDetailDto>(StatusCodes.Status404NotFound, "Venue admin not found.");
        }

        var memberships = await (
            from m in db.UserVenueMemberships.AsNoTracking()
            join t in db.Tenants.AsNoTracking() on m.TenantId equals t.Id
            where m.UserId == userId
            orderby m.IsPrimaryOwner descending, t.Name
            select new PlatformVenueAdminMembershipItemDto(
                t.Id,
                t.Name,
                t.Slug,
                m.Role,
                m.IsPrimaryOwner,
                m.IsActive))
            .ToListAsync(cancellationToken);

        if (memberships.Count == 0)
        {
            var hasRole = await (
                from ur in db.UserRoles.AsNoTracking()
                join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where ur.UserId == userId && r.Name == AppRoles.VenueAdmin
                select ur.UserId).AnyAsync(cancellationToken);

            if (!hasRole)
            {
                return PlatformResult.Fail<PlatformVenueAdminDetailDto>(StatusCodes.Status404NotFound, "Venue admin not found.");
            }

            if (user.TenantId.HasValue)
            {
                var legacyTenant = await db.Tenants
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == user.TenantId.Value, cancellationToken);

                if (legacyTenant is not null)
                {
                    memberships.Add(new PlatformVenueAdminMembershipItemDto(
                        legacyTenant.Id,
                        legacyTenant.Name,
                        legacyTenant.Slug,
                        VenueMembershipRoles.Owner,
                        true,
                        user.IsActive));
                }
            }
        }

        return PlatformResult.Ok(new PlatformVenueAdminDetailDto(
            UserId: user.Id,
            FullName: user.FullName,
            Email: user.Email ?? user.UserName ?? string.Empty,
            PhoneNumber: user.PhoneNumber,
            IsActive: user.IsActive,
            CreatedAtUtc: user.CreatedAtUtc,
            Memberships: memberships));
    }

    public async Task<PlatformResult<IReadOnlyList<PlatformVenueCustomerSummaryDto>>> GetVenueCustomersAsync(
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var customerRoleId = await db.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueCustomer)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (!customerRoleId.HasValue)
        {
            return PlatformResult.Ok<IReadOnlyList<PlatformVenueCustomerSummaryDto>>([]);
        }

        var customers = await (
            from user in db.Users.AsNoTracking()
            join userRole in db.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
            join tenant in db.Tenants.AsNoTracking() on user.TenantId equals tenant.Id
            where userRole.RoleId == customerRoleId.Value && user.TenantId.HasValue
            orderby user.FullName, user.Email
            select new
            {
                user.Id,
                user.FullName,
                Email = user.Email ?? user.UserName ?? string.Empty,
                TenantId = tenant.Id,
                TenantName = tenant.Name,
                TenantSlug = tenant.Slug,
                user.IsActive,
                user.CreatedAtUtc
            }).ToListAsync(cancellationToken);

        if (customers.Count == 0)
        {
            return PlatformResult.Ok<IReadOnlyList<PlatformVenueCustomerSummaryDto>>([]);
        }

        var customerIds = customers.Select(c => c.Id).ToList();

        var tourCounts = await db.TourBookings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.CustomerUserId.HasValue && customerIds.Contains(t.CustomerUserId.Value))
            .GroupBy(t => t.CustomerUserId!.Value)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, cancellationToken);

        var reservationCounts = await db.EventReservations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.CustomerUserId.HasValue && customerIds.Contains(r.CustomerUserId.Value))
            .GroupBy(r => r.CustomerUserId!.Value)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, cancellationToken);

        IReadOnlyList<PlatformVenueCustomerSummaryDto> results = customers
            .Select(c => new PlatformVenueCustomerSummaryDto(
                UserId: c.Id,
                FullName: c.FullName,
                Email: c.Email,
                TenantId: c.TenantId,
                TenantName: c.TenantName,
                TenantSlug: c.TenantSlug,
                IsActive: c.IsActive,
                CreatedAtUtc: c.CreatedAtUtc,
                TourCount: tourCounts.TryGetValue(c.Id, out var tc) ? tc : 0,
                ReservationCount: reservationCounts.TryGetValue(c.Id, out var rc) ? rc : 0))
            .ToList();

        return PlatformResult.Ok(results);
    }

    public async Task<PlatformResult<PlatformVenueCustomerDetailDto>> GetVenueCustomerByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var customerRoleId = await db.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueCustomer)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (!customerRoleId.HasValue)
        {
            return PlatformResult.Fail<PlatformVenueCustomerDetailDto>(StatusCodes.Status404NotFound, "Venue customer not found.");
        }

        var row = await (
            from user in db.Users.AsNoTracking()
            join userRole in db.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
            join tenant in db.Tenants.AsNoTracking() on user.TenantId equals tenant.Id
            where user.Id == userId && userRole.RoleId == customerRoleId.Value && user.TenantId.HasValue
            select new
            {
                user.Id,
                user.FullName,
                Email = user.Email ?? user.UserName ?? string.Empty,
                user.PhoneNumber,
                TenantId = tenant.Id,
                TenantName = tenant.Name,
                TenantSlug = tenant.Slug,
                user.IsActive,
                user.CreatedAtUtc
            }).FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return PlatformResult.Fail<PlatformVenueCustomerDetailDto>(StatusCodes.Status404NotFound, "Venue customer not found.");
        }

        var leadCount = await db.Leads
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(l => l.CustomerUserId == userId, cancellationToken);

        var tourCount = await db.TourBookings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(t => t.CustomerUserId == userId, cancellationToken);

        var reservationCount = await db.EventReservations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(r => r.CustomerUserId == userId, cancellationToken);

        var succeededPayments = await db.Payments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.CustomerUserId == userId && p.Status == PaymentStatuses.Succeeded)
            .Select(p => (long)p.AmountCents)
            .ToListAsync(cancellationToken);

        var totalPaidCents = succeededPayments.Sum();

        return PlatformResult.Ok(new PlatformVenueCustomerDetailDto(
            UserId: row.Id,
            FullName: row.FullName,
            Email: row.Email,
            PhoneNumber: row.PhoneNumber,
            TenantId: row.TenantId,
            TenantName: row.TenantName,
            TenantSlug: row.TenantSlug,
            IsActive: row.IsActive,
            CreatedAtUtc: row.CreatedAtUtc,
            LeadCount: leadCount,
            TourCount: tourCount,
            ReservationCount: reservationCount,
            PaymentCount: succeededPayments.Count,
            TotalPaidCents: totalPaidCents));
    }

    private static async Task<Dictionary<Guid, int>> LoadActiveAdminSeatCountsAsync(
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var activeByTenant = new Dictionary<Guid, HashSet<Guid>>();

        var membershipRows = await db.UserVenueMemberships
            .AsNoTracking()
            .Where(m => m.IsActive && m.User != null && m.User.IsActive)
            .Select(m => new { m.TenantId, m.UserId })
            .ToListAsync(cancellationToken);

        var usersWithMemberships = new HashSet<Guid>();
        foreach (var row in membershipRows)
        {
            usersWithMemberships.Add(row.UserId);
            if (!activeByTenant.TryGetValue(row.TenantId, out var set))
            {
                set = [];
                activeByTenant[row.TenantId] = set;
            }

            set.Add(row.UserId);
        }

        var venueAdminRoleId = await db.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueAdmin)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (venueAdminRoleId.HasValue)
        {
            var legacyAdmins = await (
                from user in db.Users.AsNoTracking()
                join userRole in db.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
                where userRole.RoleId == venueAdminRoleId.Value && user.IsActive && user.TenantId.HasValue
                select new { user.Id, TenantId = user.TenantId!.Value }).ToListAsync(cancellationToken);

            foreach (var item in legacyAdmins)
            {
                if (usersWithMemberships.Contains(item.Id))
                {
                    continue;
                }

                if (!activeByTenant.TryGetValue(item.TenantId, out var set))
                {
                    set = [];
                    activeByTenant[item.TenantId] = set;
                }

                set.Add(item.Id);
            }
        }

        return activeByTenant.ToDictionary(kv => kv.Key, kv => kv.Value.Count);
    }
}
