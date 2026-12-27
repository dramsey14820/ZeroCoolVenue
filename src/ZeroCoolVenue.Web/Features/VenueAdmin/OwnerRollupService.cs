using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.VenueAdmin;

public sealed class OwnerRollupService : IOwnerRollupService
{
    private const string DefaultCurrency = "usd";
    private const string PlatformAdminRoleLabel = "PlatformAdmin";

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly TimeProvider _timeProvider;

    public OwnerRollupService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _timeProvider = timeProvider;
    }

    public async Task<VenueAdminResult<VenueRollupRowDto>> GetCurrentVenueSummaryAsync(
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueAdminResult.Fail<VenueRollupRowDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not resolved.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VenueAdminResult.Fail<VenueRollupRowDto>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        var todayUtc = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var (resolvedFrom, resolvedTo, rangeError) = VenueReportingMetricsCalculator.ResolveDateRange(fromDate, toDate, todayUtc);
        if (rangeError is not null)
        {
            return VenueAdminResult.Fail<VenueRollupRowDto>(StatusCodes.Status400BadRequest, rangeError);
        }

        var currentTenantId = _tenantContext.TenantId.Value;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == currentTenantId, cancellationToken);

        if (tenant is null)
        {
            return VenueAdminResult.Fail<VenueRollupRowDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        string role;
        if (_currentUserService.IsAdministrator)
        {
            role = PlatformAdminRoleLabel;
        }
        else
        {
            role = await _membershipService.GetEffectiveRoleAsync(
                _currentUserService.UserId.Value,
                currentTenantId,
                cancellationToken) ?? VenueMembershipRoles.ReadOnly;
        }

        var targets = new List<RollupVenueTarget>
        {
            new(tenant.Id, tenant.Name, tenant.Slug, tenant.CityStateZip, role)
        };

        var rows = await LoadVenueMetricsBatchAsync(dbContext, targets, resolvedFrom, resolvedTo, cancellationToken);
        return VenueAdminResult.Ok(rows[0]);
    }

    public async Task<VenueAdminResult<OwnerRollupReportDto>> GetOwnerRollupAsync(
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VenueAdminResult.Fail<OwnerRollupReportDto>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        var todayUtc = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var (resolvedFrom, resolvedTo, rangeError) = VenueReportingMetricsCalculator.ResolveDateRange(fromDate, toDate, todayUtc);
        if (rangeError is not null)
        {
            return VenueAdminResult.Fail<OwnerRollupReportDto>(StatusCodes.Status400BadRequest, rangeError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        List<RollupVenueTarget> targets;
        if (_currentUserService.IsAdministrator)
        {
            var activeTenants = await dbContext.Tenants
                .AsNoTracking()
                .Where(t => t.IsActive)
                .OrderBy(t => t.Name)
                .Select(t => new { t.Id, t.Name, t.Slug, t.CityStateZip })
                .ToListAsync(cancellationToken);

            targets = activeTenants
                .Select(t => new RollupVenueTarget(t.Id, t.Name, t.Slug, t.CityStateZip, PlatformAdminRoleLabel))
                .ToList();
        }
        else
        {
            var accessibleVenues = await _membershipService.GetUserVenuesAsync(
                _currentUserService.UserId.Value,
                includeInactiveTenants: false,
                cancellationToken);

            targets = accessibleVenues
                .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
                .Select(v => new RollupVenueTarget(v.TenantId, v.Name, v.Slug, v.CityStateZip, v.Role))
                .ToList();
        }

        if (targets.Count == 0)
        {
            return VenueAdminResult.Ok(new OwnerRollupReportDto(
                FromDate: resolvedFrom,
                ToDate: resolvedTo,
                HasMultipleVenues: false,
                CombinedBookingCount: 0,
                CombinedContractValueCents: 0,
                CombinedCollectedRevenueCents: 0,
                Currency: DefaultCurrency,
                Venues: []));
        }

        var rows = await LoadVenueMetricsBatchAsync(dbContext, targets, resolvedFrom, resolvedTo, cancellationToken);

        var combinedBookings = rows.Sum(r => r.BookingCount);
        var combinedContract = rows.Sum(r => r.ContractValueCents);
        var combinedCollected = rows.Sum(r => r.CollectedRevenueCents);

        return VenueAdminResult.Ok(new OwnerRollupReportDto(
            FromDate: resolvedFrom,
            ToDate: resolvedTo,
            HasMultipleVenues: rows.Count > 1,
            CombinedBookingCount: combinedBookings,
            CombinedContractValueCents: combinedContract,
            CombinedCollectedRevenueCents: combinedCollected,
            Currency: DefaultCurrency,
            Venues: rows));
    }

    private static async Task<IReadOnlyList<VenueRollupRowDto>> LoadVenueMetricsBatchAsync(
        AppDbContext dbContext,
        IReadOnlyList<RollupVenueTarget> targets,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        var tenantIds = targets.Select(t => t.TenantId).Distinct().ToList();

        var reservationRows = await dbContext.EventReservations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => tenantIds.Contains(r.TenantId))
            .Select(r => new
            {
                r.TenantId,
                Metric = new VenueBookingMetricInput(r.Id, r.EventDate, r.Status, r.TotalContractCents)
            })
            .ToListAsync(cancellationToken);

        var paymentRows = await dbContext.Payments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => tenantIds.Contains(p.TenantId))
            .Select(p => new
            {
                p.TenantId,
                Metric = new VenuePaymentMetricInput(p.ReservationId, p.Status, p.AmountCents, p.CreatedAtUtc)
            })
            .ToListAsync(cancellationToken);

        var reservationsByTenant = reservationRows
            .GroupBy(x => x.TenantId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<VenueBookingMetricInput>)g.Select(x => x.Metric).ToList());

        var paymentsByTenant = paymentRows
            .GroupBy(x => x.TenantId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<VenuePaymentMetricInput>)g.Select(x => x.Metric).ToList());

        var results = new List<VenueRollupRowDto>(targets.Count);
        foreach (var target in targets)
        {
            var venueReservations = reservationsByTenant.GetValueOrDefault(target.TenantId) ?? [];
            var venuePayments = paymentsByTenant.GetValueOrDefault(target.TenantId) ?? [];

            results.Add(VenueReportingMetricsCalculator.ComputeRow(
                tenantId: target.TenantId,
                name: target.Name,
                slug: target.Slug,
                cityStateZip: target.CityStateZip,
                role: target.Role,
                reservations: venueReservations,
                payments: venuePayments,
                fromDate: fromDate,
                toDate: toDate,
                currency: DefaultCurrency));
        }

        return results;
    }

    private sealed record RollupVenueTarget(
        Guid TenantId,
        string Name,
        string Slug,
        string CityStateZip,
        string Role);
}
