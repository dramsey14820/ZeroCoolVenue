using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.PlatformAdmin;

public sealed class SaasBillingService : ISaasBillingService
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantResolver _tenantResolver;
    private readonly SaasBillingOptions _options;
    private readonly TimeProvider _timeProvider;

    public SaasBillingService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantResolver tenantResolver,
        IOptions<SaasBillingOptions> options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantResolver = tenantResolver;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    public SaasPricingQuoteDto QuoteForVenue(int ownerVenueCount, string? requestedPlanCode = null)
    {
        var effectiveCount = Math.Max(1, ownerVenueCount);
        var tiers = _options.PricingTiers is { Count: > 0 }
            ? _options.PricingTiers
            : [new SaasPlanTierOptions()];

        SaasPlanTierOptions? selected = null;
        if (!string.IsNullOrWhiteSpace(requestedPlanCode))
        {
            var trimmedCode = requestedPlanCode.Trim();
            selected = tiers.FirstOrDefault(t =>
                string.Equals(t.PlanCode, trimmedCode, StringComparison.OrdinalIgnoreCase));
        }

        selected ??= tiers
            .Where(t => effectiveCount >= t.MinVenueCount && (!t.MaxVenueCount.HasValue || effectiveCount <= t.MaxVenueCount.Value))
            .OrderByDescending(t => t.MinVenueCount)
            .ThenByDescending(t => t.DiscountPercent)
            .FirstOrDefault();

        selected ??= tiers.FirstOrDefault(t =>
                string.Equals(t.PlanCode, _options.DefaultPlanCode, StringComparison.OrdinalIgnoreCase))
            ?? tiers[0];

        var baseCents = Math.Max(0, selected.MonthlyPriceCentsPerVenue);
        var discount = Math.Clamp(selected.DiscountPercent, 0, 100);
        var effectiveCents = (int)Math.Round(baseCents * ((100 - discount) / 100m), MidpointRounding.AwayFromZero);

        return new SaasPricingQuoteDto(
            BillingMode: string.IsNullOrWhiteSpace(_options.BillingMode) ? SaasBillingModes.PerVenue : _options.BillingMode,
            PlanCode: selected.PlanCode,
            DisplayName: selected.DisplayName,
            VenueCount: effectiveCount,
            BaseMonthlyPriceCentsPerVenue: baseCents,
            DiscountPercent: discount,
            EffectiveMonthlyPriceCentsPerVenue: effectiveCents,
            Currency: string.IsNullOrWhiteSpace(_options.Currency) ? "usd" : _options.Currency.Trim().ToLowerInvariant());
    }

    public async Task<PlatformResult<VenueSubscriptionDto>> StartVenueSubscriptionAsync(
        Guid tenantId,
        Guid? billingOwnerUserId,
        string? planCode = null,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<VenueSubscriptionDto>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var existing = await dbContext.VenueSubscriptions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);

        if (existing is not null)
        {
            return PlatformResult.Ok(MapDto(existing));
        }

        var ownerVenueCount = 1;
        if (billingOwnerUserId.HasValue)
        {
            var count = await dbContext.UserVenueMemberships
                .AsNoTracking()
                .CountAsync(m => m.UserId == billingOwnerUserId.Value && m.IsActive, cancellationToken);
            ownerVenueCount = Math.Max(1, count);
        }

        var quote = QuoteForVenue(ownerVenueCount, planCode);
        var nowUtc = _timeProvider.GetUtcNow();

        var subscription = new VenueSubscription
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BillingOwnerUserId = billingOwnerUserId,
            BillingMode = quote.BillingMode,
            PlanCode = quote.PlanCode,
            Status = VenueSubscriptionStatuses.Active,
            MonthlyPriceCents = quote.EffectiveMonthlyPriceCentsPerVenue,
            Currency = quote.Currency,
            Provider = string.IsNullOrWhiteSpace(_options.DefaultProvider) ? "Stub" : _options.DefaultProvider.Trim(),
            ExternalSubscriptionId = $"sub_zcv_{tenant.Slug}_{Guid.NewGuid():N}"[..Math.Min(64, $"sub_zcv_{tenant.Slug}_{Guid.NewGuid():N}".Length)],
            CurrentPeriodStartUtc = nowUtc,
            CurrentPeriodEndUtc = nowUtc.AddMonths(1),
            LapsedAtUtc = null,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        dbContext.VenueSubscriptions.Add(subscription);
        await dbContext.SaveChangesAsync(cancellationToken);

        return PlatformResult.Ok(MapDto(subscription), StatusCodes.Status201Created);
    }

    public async Task<PlatformResult<VenueSubscriptionDto>> GetVenueSubscriptionAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var subscription = await dbContext.VenueSubscriptions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);

        if (subscription is null)
        {
            return PlatformResult.Fail<VenueSubscriptionDto>(
                StatusCodes.Status404NotFound,
                "No SaaS subscription record exists for this venue yet.");
        }

        return PlatformResult.Ok(MapDto(subscription));
    }

    public async Task<PlatformResult<VenueSubscriptionDto>> UpdateSubscriptionStatusAsync(
        Guid tenantId,
        UpdateVenueSubscriptionStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var targetStatus = request.Status?.Trim() ?? string.Empty;
        if (!VenueSubscriptionStatuses.IsValid(targetStatus))
        {
            return PlatformResult.Fail<VenueSubscriptionDto>(
                StatusCodes.Status400BadRequest,
                $"Status must be one of: {string.Join(", ", VenueSubscriptionStatuses.All)}.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<VenueSubscriptionDto>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var subscription = await dbContext.VenueSubscriptions
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);

        if (subscription is null)
        {
            var quote = QuoteForVenue(1, request.PlanCode);
            subscription = new VenueSubscription
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BillingMode = quote.BillingMode,
                PlanCode = quote.PlanCode,
                Status = targetStatus,
                MonthlyPriceCents = quote.EffectiveMonthlyPriceCentsPerVenue,
                Currency = quote.Currency,
                Provider = string.IsNullOrWhiteSpace(_options.DefaultProvider) ? "Stub" : _options.DefaultProvider.Trim(),
                ExternalSubscriptionId = $"sub_zcv_{tenant.Slug}_{Guid.NewGuid():N}"[..Math.Min(64, $"sub_zcv_{tenant.Slug}_{Guid.NewGuid():N}".Length)],
                CurrentPeriodStartUtc = nowUtc,
                CurrentPeriodEndUtc = nowUtc.AddMonths(1),
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };
            dbContext.VenueSubscriptions.Add(subscription);
        }
        else
        {
            subscription.Status = targetStatus;
            if (!string.IsNullOrWhiteSpace(request.PlanCode))
            {
                var quote = QuoteForVenue(1, request.PlanCode);
                subscription.PlanCode = quote.PlanCode;
                subscription.MonthlyPriceCents = quote.EffectiveMonthlyPriceCentsPerVenue;
            }

            subscription.UpdatedAtUtc = nowUtc;
        }

        var isLapsedOrCancelled = string.Equals(targetStatus, VenueSubscriptionStatuses.Lapsed, StringComparison.Ordinal)
            || string.Equals(targetStatus, VenueSubscriptionStatuses.Cancelled, StringComparison.Ordinal);

        if (isLapsedOrCancelled)
        {
            subscription.LapsedAtUtc ??= nowUtc;
            if (_options.SuspendTenantOnLapse)
            {
                // Strictly isolated per venue — NEVER touches sibling venues owned by the same owner.
                tenant.IsActive = false;
            }
        }
        else if (string.Equals(targetStatus, VenueSubscriptionStatuses.Active, StringComparison.Ordinal)
            || string.Equals(targetStatus, VenueSubscriptionStatuses.Trialing, StringComparison.Ordinal))
        {
            subscription.LapsedAtUtc = null;
            tenant.IsActive = true;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        foreach (var domain in tenant.Domains)
        {
            _tenantResolver.EvictHost(domain.HostName);
        }

        _tenantResolver.EvictSlug(tenant.Slug);

        return PlatformResult.Ok(MapDto(subscription));
    }

    private static VenueSubscriptionDto MapDto(VenueSubscription s) =>
        new(
            s.Id,
            s.TenantId,
            s.BillingOwnerUserId,
            s.BillingMode,
            s.PlanCode,
            s.Status,
            s.MonthlyPriceCents,
            s.Currency,
            s.Provider,
            s.ExternalSubscriptionId,
            s.CurrentPeriodStartUtc,
            s.CurrentPeriodEndUtc,
            s.LapsedAtUtc,
            s.CreatedAtUtc,
            s.UpdatedAtUtc);
}
