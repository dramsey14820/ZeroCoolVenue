using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed partial class VendorBookingRequestService : IVendorBookingRequestService
{
    private const string PaymentsJsonSection = "Payments";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPaymentProviderFactory _paymentProviderFactory;
    private readonly INotificationService _notificationService;
    private readonly IVenueRequirementRuleService _requirementRuleService;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly PaymentOptions _paymentOptions;
    private readonly VendorMarketplacePolicyOptions _policyDefaults;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VendorBookingRequestService> _logger;

    public VendorBookingRequestService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IPaymentProviderFactory paymentProviderFactory,
        INotificationService notificationService,
        IVenueRequirementRuleService requirementRuleService,
        IServiceScopeFactory serviceScopeFactory,
        IOptions<PaymentOptions> paymentOptions,
        IOptions<VendorMarketplacePolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<VendorBookingRequestService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(paymentProviderFactory);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(requirementRuleService);
        ArgumentNullException.ThrowIfNull(serviceScopeFactory);
        ArgumentNullException.ThrowIfNull(paymentOptions);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _paymentProviderFactory = paymentProviderFactory;
        _notificationService = notificationService;
        _requirementRuleService = requirementRuleService;
        _serviceScopeFactory = serviceScopeFactory;
        _paymentOptions = paymentOptions.Value;
        _policyDefaults = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<VendorResult<int>> NotifyPendingLegsForReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        Tenant? tenant;
        var notificationsToSend = new List<(string Email, string VendorName, string OfferingName, DateOnly EventDate, int SubtotalCents, DateTimeOffset HoldExpiresAtUtc, string RespondUrl)>();

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<int>(StatusCodes.Status404NotFound, "Active venue tenant was not found.");
            }

            var reservation = await dbContext.EventReservations
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);
            if (reservation is null)
            {
                return VendorResult.Fail<int>(StatusCodes.Status404NotFound, "Event reservation not found.");
            }

            var legs = await dbContext.ReservationVendorLegs
                .Include(l => l.VenueVendor)
                .ThenInclude(v => v!.VendorAccount)
                .Where(l => l.ReservationId == reservationId && l.LegStatus == VendorLegStatuses.PendingVendorConfirmation)
                .ToListAsync(cancellationToken);

            if (legs.Count == 0)
            {
                return VendorResult.Ok<int>(0);
            }

            var existingChargeLegIds = (await dbContext.SettlementLedgerEntries
                .AsNoTracking()
                .Where(e => e.ReservationId == reservationId && e.EntryType == SettlementEntryTypes.LegCharge && e.ReservationVendorLegId != null)
                .Select(e => e.ReservationVendorLegId!.Value)
                .ToListAsync(cancellationToken))
                .ToHashSet();

            var policy = VendorCatalogService.ResolveVenuePolicy(tenant.VendorPolicyJson, _policyDefaults);
            var now = _timeProvider.GetUtcNow();
            var holdExpiry = now.AddHours(Math.Max(1, policy.VendorConfirmationHoldHours));

            foreach (var leg in legs)
            {
                if (!existingChargeLegIds.Contains(leg.Id))
                {
                    dbContext.SettlementLedgerEntries.Add(new SettlementLedgerEntry
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenant.Id,
                        ReservationId = reservation.Id,
                        VenueVendorId = leg.VenueVendorId,
                        ReservationVendorLegId = leg.Id,
                        EntryType = SettlementEntryTypes.LegCharge,
                        AmountCents = leg.SubtotalCents,
                        Description = $"{leg.OfferingNameSnapshot} ({leg.VendorNameSnapshot}) — checkout collected",
                        IsPaid = false,
                        CreatedAtUtc = now
                    });
                }

                // Idempotent: skip regenerating token/resending if already notified
                if (!string.IsNullOrWhiteSpace(leg.ResponseTokenHash))
                {
                    continue;
                }

                var rawToken = GenerateSecureToken();
                leg.ResponseTokenHash = HashToken(rawToken);
                leg.HoldExpiresAtUtc = holdExpiry;
                leg.UpdatedAtUtc = now;

                var vendorEmail = leg.VenueVendor?.VendorAccount?.Email;
                if (!string.IsNullOrWhiteSpace(vendorEmail))
                {
                    var relativeUrl = $"/vendor/respond?token={Uri.EscapeDataString(rawToken)}";
                    var absoluteUrl = BuildAbsoluteUrl(tenant, relativeUrl);
                    notificationsToSend.Add((
                        vendorEmail,
                        leg.VendorNameSnapshot,
                        leg.OfferingNameSnapshot,
                        reservation.EventDate,
                        leg.SubtotalCents,
                        leg.HoldExpiresAtUtc,
                        absoluteUrl));
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        foreach (var item in notificationsToSend)
        {
            await TrySendNotificationAsync(
                tenant.Id,
                item.Email,
                NotificationTemplates.VendorBookingRequest,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["VendorName"] = item.VendorName,
                    ["OfferingName"] = item.OfferingName,
                    ["EventDate"] = item.EventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["AmountDisplay"] = FormatCents(item.SubtotalCents),
                    ["HoldExpiresAtUtc"] = item.HoldExpiresAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture),
                    ["RespondUrl"] = item.RespondUrl
                },
                item.VendorName,
                cancellationToken);
        }

        return VendorResult.Ok<int>(notificationsToSend.Count);
    }

    public async Task<VendorResult<VendorLegDecisionResponse>> RespondToLegAsVendorAsync(
        Guid legId,
        VendorLegDecisionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var myVendor = await dbContext.VenueVendors
            .AsNoTracking()
            .FirstOrDefaultAsync(
                v => v.VendorAccount != null
                     && v.VendorAccount.UserId == vendorUserId.Value
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        if (myVendor is null)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status404NotFound,
                "Vendor profile not found for this venue.");
        }

        var leg = await dbContext.ReservationVendorLegs
            .Include(l => l.Reservation)
            .ThenInclude(r => r!.Lead)
            .FirstOrDefaultAsync(l => l.Id == legId && l.VenueVendorId == myVendor.Id, cancellationToken);

        if (leg is null)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status404NotFound,
                "Booking request leg not found for your vendor account.");
        }

        return await ProcessVendorDecisionAsync(
            dbContext,
            tenant,
            leg,
            request.Accept,
            request.Reason,
            request.AssignedRosterPersonId,
            vendorUserId,
            cancellationToken);
    }

    public async Task<VendorResult<VendorLegTokenPreviewResponse>> PreviewLegResponseTokenAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return VendorResult.Fail<VendorLegTokenPreviewResponse>(
                StatusCodes.Status400BadRequest,
                "Response token is required.");
        }

        var tokenHash = HashToken(token.Trim());

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorLegTokenPreviewResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var leg = await dbContext.ReservationVendorLegs
            .AsNoTracking()
            .Include(l => l.Reservation)
            .FirstOrDefaultAsync(l => l.ResponseTokenHash == tokenHash, cancellationToken);

        if (leg is null || leg.Reservation is null)
        {
            return VendorResult.Fail<VendorLegTokenPreviewResponse>(
                StatusCodes.Status404NotFound,
                "Booking response link is invalid or does not belong to this venue.");
        }

        return VendorResult.Ok(new VendorLegTokenPreviewResponse(
            LegId: leg.Id,
            VenueName: tenant.Name,
            VendorName: leg.VendorNameSnapshot,
            OfferingName: leg.OfferingNameSnapshot,
            Category: leg.CategorySnapshot,
            EventDate: leg.Reservation.EventDate,
            GuestCount: leg.GuestCountSnapshot ?? leg.Reservation.GuestCount,
            EventDurationHours: leg.DurationHoursSnapshot ?? leg.Reservation.EventDurationHours,
            Quantity: leg.Quantity,
            SubtotalCents: leg.SubtotalCents,
            LegStatus: leg.LegStatus,
            HoldExpiresAtUtc: leg.HoldExpiresAtUtc));
    }

    public async Task<VendorResult<VendorLegDecisionResponse>> RespondToLegByTokenAsync(
        VendorLegTokenDecisionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status400BadRequest,
                "Response token is required.");
        }

        var tokenHash = HashToken(request.Token.Trim());

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var leg = await dbContext.ReservationVendorLegs
            .Include(l => l.Reservation)
            .ThenInclude(r => r!.Lead)
            .FirstOrDefaultAsync(l => l.ResponseTokenHash == tokenHash, cancellationToken);

        if (leg is null)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status404NotFound,
                "Booking response link is invalid or does not belong to this venue.");
        }

        return await ProcessVendorDecisionAsync(
            dbContext,
            tenant,
            leg,
            request.Accept,
            request.Reason,
            request.AssignedRosterPersonId,
            respondedByUserId: _currentUserService.UserId,
            cancellationToken);
    }

    public async Task<VendorResult<VendorHoldExpirySweepResult>> ExpireOverdueLegsForCurrentTenantAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorHoldExpirySweepResult>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var now = _timeProvider.GetUtcNow();
        var pendingLegs = await dbContext.ReservationVendorLegs
            .Include(l => l.Reservation)
            .ThenInclude(r => r!.Lead)
            .Where(l => l.LegStatus == VendorLegStatuses.PendingVendorConfirmation)
            .ToListAsync(cancellationToken);

        var overdueLegs = pendingLegs.Where(l => l.HoldExpiresAtUtc <= now).ToList();
        var expiredCount = 0;
        var refundedCount = 0;

        foreach (var leg in overdueLegs)
        {
            var outcome = await ExpireSingleLegAsync(dbContext, tenant, leg, now, cancellationToken);
            if (outcome.ExpiredNow)
            {
                expiredCount++;
                if (outcome.RefundedAmountCents > 0)
                {
                    refundedCount++;
                }
            }
        }

        return VendorResult.Ok(new VendorHoldExpirySweepResult(expiredCount, refundedCount));
    }

    public async Task<VendorHoldExpirySweepResult> ExpireAllTenantsOverdueLegsAsync(
        CancellationToken cancellationToken = default)
    {
        List<Tenant> activeTenants;
        await using (var rootDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            activeTenants = await rootDb.Tenants
                .AsNoTracking()
                .Where(t => t.IsActive)
                .ToListAsync(cancellationToken);
        }

        var totalExpired = 0;
        var totalRefunded = 0;

        foreach (var tenant in activeTenants)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var scope = _serviceScopeFactory.CreateScope();
            var scopedTenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            scopedTenantContext.SetTenant(new ResolvedTenant(
                tenant.Id,
                tenant.Slug,
                tenant.Name,
                tenant.TimeZoneId,
                tenant.IsActive,
                new TenantThemeSnapshot(tenant.Name, string.Empty, "#093d2f", "#faf7f2", "#a98754", "#000000", "serif", "sans-serif")));

            var scopedService = scope.ServiceProvider.GetRequiredService<IVendorBookingRequestService>();
            var result = await scopedService.ExpireOverdueLegsForCurrentTenantAsync(cancellationToken);
            if (result.Succeeded && result.Value is not null)
            {
                totalExpired += result.Value.ExpiredCount;
                totalRefunded += result.Value.RefundedCount;
            }
        }

        return new VendorHoldExpirySweepResult(totalExpired, totalRefunded);
    }

    public async Task<VendorResult<VendorLegDecisionResponse>> CancelLegAsCustomerAsync(
        Guid legId,
        CustomerCancelLegRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var leg = await dbContext.ReservationVendorLegs
            .Include(l => l.Reservation)
            .ThenInclude(r => r!.Lead)
            .Include(l => l.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .FirstOrDefaultAsync(
                l => l.Id == legId
                     && l.Reservation != null
                     && l.Reservation.CustomerUserId == _currentUserService.UserId.Value,
                cancellationToken);

        if (leg is null || leg.Reservation is null)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status404NotFound,
                "Booking add-on leg not found.");
        }

        if (string.Equals(leg.LegStatus, VendorLegStatuses.Cancelled, StringComparison.Ordinal))
        {
            return VendorResult.Ok(new VendorLegDecisionResponse(
                leg.Id,
                leg.ReservationId,
                leg.LegStatus,
                AlreadyProcessed: true,
                leg.RefundedCents,
                ExternalRefundId: null,
                leg.Reservation.ComplianceStatus,
                leg.Reservation.ComplianceSummary,
                leg.RespondedAtUtc));
        }

        if (!string.Equals(leg.LegStatus, VendorLegStatuses.PendingVendorConfirmation, StringComparison.Ordinal)
            && !string.Equals(leg.LegStatus, VendorLegStatuses.Confirmed, StringComparison.Ordinal))
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status409Conflict,
                $"Cannot cancel add-on leg in status {leg.LegStatus}.");
        }

        var now = _timeProvider.GetUtcNow();
        var policy = VendorCatalogService.ResolveVenuePolicy(tenant.VendorPolicyJson, _policyDefaults);
        var refundAmountCents = ComputeCustomerCancellationRefundCents(
            leg.SubtotalCents - leg.RefundedCents,
            leg.Reservation.EventDate,
            GetVenueLocalDate(now, tenant.TimeZoneId),
            policy.DefaultCancellationPolicy);

        var reason = NormalizeOptional(request.Reason, 500) ?? "Cancelled by customer";
        var claimed = await dbContext.ReservationVendorLegs
            .Where(l => l.Id == leg.Id
                        && (l.LegStatus == VendorLegStatuses.PendingVendorConfirmation
                            || l.LegStatus == VendorLegStatuses.Confirmed))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(l => l.LegStatus, VendorLegStatuses.Cancelled)
                    .SetProperty(l => l.DecisionReason, reason)
                    .SetProperty(l => l.RespondedAtUtc, now)
                    .SetProperty(l => l.RespondedByUserId, _currentUserService.UserId.Value)
                    .SetProperty(l => l.UpdatedAtUtc, now),
                cancellationToken);

        if (claimed == 0)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status409Conflict,
                "Add-on leg status changed concurrently; please refresh.");
        }

        leg.LegStatus = VendorLegStatuses.Cancelled;
        leg.DecisionReason = reason;
        leg.RespondedAtUtc = now;
        leg.RespondedByUserId = _currentUserService.UserId.Value;
        leg.UpdatedAtUtc = now;

        var refundId = await IssueLegRefundAndLedgerAsync(
            dbContext,
            tenant,
            leg,
            refundAmountCents,
            $"Customer cancellation refund — {leg.OfferingNameSnapshot}",
            now,
            cancellationToken);

        await ReevaluateReservationHardRequirementsAsync(dbContext, leg.Reservation, cancellationToken);
        await EventSheetVendorSync.SyncMarketplaceLegStateAsync(
            dbContext,
            leg,
            now,
            _currentUserService.UserId,
            EventSheetActorRoles.Couple,
            _currentUserService.FullName ?? _currentUserService.Email ?? "Customer",
            cancellationToken: cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        var vendorEmail = leg.VenueVendor?.VendorAccount?.Email;
        if (!string.IsNullOrWhiteSpace(vendorEmail))
        {
            await TrySendLegDecisionNotificationAsync(
                tenant.Id,
                vendorEmail,
                NotificationTemplates.VendorLegDeclined,
                leg,
                leg.Reservation.EventDate,
                refundAmountCents,
                reason,
                cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(tenant.ContactEmail))
        {
            await TrySendLegDecisionNotificationAsync(
                tenant.Id,
                tenant.ContactEmail,
                NotificationTemplates.VendorLegDeclined,
                leg,
                leg.Reservation.EventDate,
                refundAmountCents,
                reason,
                cancellationToken);
        }

        return VendorResult.Ok(new VendorLegDecisionResponse(
            leg.Id,
            leg.ReservationId,
            leg.LegStatus,
            AlreadyProcessed: false,
            leg.RefundedCents,
            refundId,
            leg.Reservation.ComplianceStatus,
            leg.Reservation.ComplianceSummary,
            leg.RespondedAtUtc));
    }

    public async Task<VendorResult<ReservationVendorLegDto>> CreateSubstituteLegAsAdminAsync(
        Guid failedLegId,
        CreateSubstituteLegRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Quantity < 1)
        {
            return VendorResult.Fail<ReservationVendorLegDto>(
                StatusCodes.Status400BadRequest,
                "Quantity must be at least 1.");
        }

        Tenant? tenant;
        ReservationVendorLeg newLeg;
        string? vendorEmail;
        DateOnly eventDate;
        string rawToken;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<ReservationVendorLegDto>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var failedLeg = await dbContext.ReservationVendorLegs
                .Include(l => l.Reservation)
                .FirstOrDefaultAsync(l => l.Id == failedLegId, cancellationToken);

            if (failedLeg is null || failedLeg.Reservation is null)
            {
                return VendorResult.Fail<ReservationVendorLegDto>(
                    StatusCodes.Status404NotFound,
                    "Original add-on leg not found for this venue.");
            }

            if (!string.Equals(failedLeg.LegStatus, VendorLegStatuses.Declined, StringComparison.Ordinal)
                && !string.Equals(failedLeg.LegStatus, VendorLegStatuses.Expired, StringComparison.Ordinal))
            {
                return VendorResult.Fail<ReservationVendorLegDto>(
                    StatusCodes.Status409Conflict,
                    "Only Declined or Expired vendor legs can be replaced with a substitute vendor.");
            }

            if (failedLeg.ReplacedByLegId.HasValue)
            {
                return VendorResult.Fail<ReservationVendorLegDto>(
                    StatusCodes.Status409Conflict,
                    "This vendor leg already has a substitute leg assigned.");
            }

            var offering = await dbContext.VendorOfferings
                .AsNoTracking()
                .Include(o => o.VenueVendor)
                .ThenInclude(v => v!.VendorAccount)
                .FirstOrDefaultAsync(o => o.Id == request.ReplacementOfferingId, cancellationToken);

            if (offering is null
                || !offering.IsActive
                || offering.VenueVendor is null
                || !string.Equals(offering.VenueVendor.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal))
            {
                return VendorResult.Fail<ReservationVendorLegDto>(
                    StatusCodes.Status400BadRequest,
                    "Replacement offering must be an active offering from an Approved vendor at this venue.");
            }

            var now = _timeProvider.GetUtcNow();
            var policy = VendorCatalogService.ResolveVenuePolicy(tenant.VendorPolicyJson, _policyDefaults);
            var reservation = failedLeg.Reservation;
            eventDate = reservation.EventDate;

            var calc = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
                PricingModel: offering.PricingModel,
                UnitPriceCents: offering.UnitPriceCents,
                Quantity: request.Quantity,
                GuestCount: reservation.GuestCount ?? failedLeg.GuestCountSnapshot,
                DurationHours: reservation.EventDurationHours ?? failedLeg.DurationHoursSnapshot ?? 4m,
                MinimumGuestCount: offering.MinimumGuestCount,
                MinimumChargeCents: offering.MinimumChargeCents));

            var vendorName = !string.IsNullOrWhiteSpace(offering.VenueVendor.DisplayNameOverride)
                ? offering.VenueVendor.DisplayNameOverride
                : offering.VenueVendor.VendorAccount?.BusinessName ?? "Preferred Vendor";

            rawToken = GenerateSecureToken();
            newLeg = new ReservationVendorLeg
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                ReservationId = reservation.Id,
                VenueVendorId = offering.VenueVendorId,
                VendorOfferingId = offering.Id,
                OfferingNameSnapshot = offering.Name,
                VendorNameSnapshot = vendorName,
                CategorySnapshot = offering.Category,
                PricingModelSnapshot = offering.PricingModel,
                UnitPriceCentsSnapshot = offering.UnitPriceCents,
                Quantity = request.Quantity,
                GuestCountSnapshot = string.Equals(offering.PricingModel, VendorPricingModels.PerGuest, StringComparison.Ordinal)
                    ? calc.EffectiveGuestCount
                    : reservation.GuestCount,
                DurationHoursSnapshot = calc.EffectiveDurationHours,
                MinimumGuestCountSnapshot = offering.MinimumGuestCount,
                MinimumChargeCentsSnapshot = offering.MinimumChargeCents,
                SubtotalCents = calc.SubtotalCents,
                RefundedCents = 0,
                LegStatus = VendorLegStatuses.PendingVendorConfirmation,
                DecisionReason = NormalizeOptional(request.Reason, 500),
                ResponseTokenHash = HashToken(rawToken),
                HoldExpiresAtUtc = now.AddHours(Math.Max(1, policy.VendorConfirmationHoldHours)),
                FinalCountDeadlineDate = string.Equals(offering.PricingModel, VendorPricingModels.PerGuest, StringComparison.Ordinal)
                    ? eventDate.AddDays(-Math.Max(0, offering.FinalCountDeadlineDaysBeforeEvent ?? policy.DefaultFinalCountDeadlineDaysBeforeEvent))
                    : null,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            failedLeg.ReplacedByLegId = newLeg.Id;
            failedLeg.UpdatedAtUtc = now;

            dbContext.ReservationVendorLegs.Add(newLeg);
            dbContext.SettlementLedgerEntries.Add(new SettlementLedgerEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                ReservationId = reservation.Id,
                VenueVendorId = newLeg.VenueVendorId,
                ReservationVendorLegId = newLeg.Id,
                EntryType = SettlementEntryTypes.LegCharge,
                AmountCents = newLeg.SubtotalCents,
                Description = $"Substitute vendor leg — {newLeg.OfferingNameSnapshot} ({newLeg.VendorNameSnapshot})",
                IsPaid = false,
                CreatedAtUtc = now
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await ReevaluateReservationHardRequirementsAsync(dbContext, reservation, cancellationToken);
            await EventSheetVendorSync.SyncMarketplaceLegStateAsync(
                dbContext,
                failedLeg,
                now,
                _currentUserService.UserId,
                EventSheetActorRoles.VenueManager,
                _currentUserService.FullName ?? _currentUserService.Email ?? "Venue Staff",
                statusOverride: "Replaced",
                cancellationToken: cancellationToken);
            await EventSheetVendorSync.SyncMarketplaceLegStateAsync(
                dbContext,
                newLeg,
                now,
                _currentUserService.UserId,
                EventSheetActorRoles.VenueManager,
                _currentUserService.FullName ?? _currentUserService.Email ?? "Venue Staff",
                cancellationToken: cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);

            vendorEmail = offering.VenueVendor.VendorAccount?.Email;
        }

        if (!string.IsNullOrWhiteSpace(vendorEmail))
        {
            var respondUrl = BuildAbsoluteUrl(tenant, $"/vendor/respond?token={Uri.EscapeDataString(rawToken)}");
            await TrySendNotificationAsync(
                tenant.Id,
                vendorEmail,
                NotificationTemplates.VendorBookingRequest,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["VendorName"] = newLeg.VendorNameSnapshot,
                    ["OfferingName"] = newLeg.OfferingNameSnapshot,
                    ["EventDate"] = eventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["AmountDisplay"] = FormatCents(newLeg.SubtotalCents),
                    ["HoldExpiresAtUtc"] = newLeg.HoldExpiresAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture),
                    ["RespondUrl"] = respondUrl
                },
                newLeg.VendorNameSnapshot,
                cancellationToken);
        }

        return VendorResult.Ok(MapLeg(newLeg), StatusCodes.Status201Created);
    }

    private async Task<VendorResult<VendorLegDecisionResponse>> ProcessVendorDecisionAsync(
        AppDbContext dbContext,
        Tenant tenant,
        ReservationVendorLeg leg,
        bool accept,
        string? rawReason,
        Guid? assignedRosterPersonId,
        Guid? respondedByUserId,
        CancellationToken cancellationToken)
    {
        var targetStatus = accept ? VendorLegStatuses.Confirmed : VendorLegStatuses.Declined;
        var reservation = leg.Reservation;
        if (reservation is null)
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status404NotFound,
                "Associated reservation was not found.");
        }

        // Idempotent replay check: same terminal decision returns 200 OK with AlreadyProcessed = true.
        if (string.Equals(leg.LegStatus, targetStatus, StringComparison.Ordinal))
        {
            return VendorResult.Ok(new VendorLegDecisionResponse(
                leg.Id,
                leg.ReservationId,
                leg.LegStatus,
                AlreadyProcessed: true,
                leg.RefundedCents,
                ExternalRefundId: null,
                reservation.ComplianceStatus,
                reservation.ComplianceSummary,
                leg.RespondedAtUtc));
        }

        if (!string.Equals(leg.LegStatus, VendorLegStatuses.PendingVendorConfirmation, StringComparison.Ordinal))
        {
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status409Conflict,
                $"This booking request has already been {leg.LegStatus}.");
        }

        var now = _timeProvider.GetUtcNow();

        // Never accept an overdue hold — expire it cleanly instead.
        if (leg.HoldExpiresAtUtc <= now)
        {
            await ExpireSingleLegAsync(dbContext, tenant, leg, now, cancellationToken);
            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status409Conflict,
                "This 48-hour booking hold has expired and the add-on leg has been refunded.");
        }

        var reason = NormalizeOptional(rawReason, 500);
        Guid? validatedRosterPersonId = assignedRosterPersonId;

        // Policy Default #2 (CompanyAndNamedIndividual):
        // Bartending leg confirmation requires an assigned rostered individual with a verified license valid on EventDate,
        // or a logged venue waiver for a Bartending rule on this reservation.
        if (accept && string.Equals(leg.CategorySnapshot, VendorCategories.Bartending, StringComparison.OrdinalIgnoreCase))
        {
            var policy = VendorCatalogService.ResolveVenuePolicy(tenant.VendorPolicyJson, _policyDefaults);
            if (string.Equals(policy.CredentialPolicyMode, CredentialPolicyModes.CompanyAndNamedIndividual, StringComparison.Ordinal))
            {
                var hasBartendingWaiver = await dbContext.ReservationRequirementWaivers
                    .AsNoTracking()
                    .Include(w => w.Rule)
                    .AnyAsync(
                        w => w.ReservationId == reservation.Id
                             && w.Rule != null
                             && (w.Rule.RequiredCategory == VendorCategories.Bartending
                                 || w.Rule.RequiredDocumentType == VendorDocumentTypes.BartenderLicense),
                        cancellationToken);

                if (validatedRosterPersonId.HasValue)
                {
                    var person = await dbContext.VendorRosterPeople
                        .AsNoTracking()
                        .FirstOrDefaultAsync(
                            p => p.Id == validatedRosterPersonId.Value
                                 && p.VenueVendorId == leg.VenueVendorId
                                 && p.IsActive,
                            cancellationToken);

                    if (person is null)
                    {
                        return VendorResult.Fail<VendorLegDecisionResponse>(
                            StatusCodes.Status400BadRequest,
                            "Assigned rostered bartender was not found for this vendor.");
                    }

                    var eval = VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                        person.VerificationStatus,
                        person.LicenseExpiresOn,
                        reservation.EventDate,
                        $"Bartender license ({person.FullName})");

                    if (!eval.IsValidForEvent && !hasBartendingWaiver)
                    {
                        return VendorResult.Fail<VendorLegDecisionResponse>(
                            StatusCodes.Status400BadRequest,
                            $"Cannot confirm bartending leg: {eval.Message} Assign a verified rostered bartender valid on {reservation.EventDate:yyyy-MM-dd} or request a logged venue waiver.");
                    }
                }
                else if (!hasBartendingWaiver)
                {
                    return VendorResult.Fail<VendorLegDecisionResponse>(
                        StatusCodes.Status400BadRequest,
                        $"Cannot confirm bartending leg without an assigned rostered individual holding a venue-verified bartender license valid on {reservation.EventDate:yyyy-MM-dd} (or a logged venue waiver).");
                }
            }
        }

        var claimed = await dbContext.ReservationVendorLegs
            .Where(l => l.Id == leg.Id && l.LegStatus == VendorLegStatuses.PendingVendorConfirmation)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(l => l.LegStatus, targetStatus)
                    .SetProperty(l => l.DecisionReason, reason)
                    .SetProperty(l => l.AssignedRosterPersonId, accept ? validatedRosterPersonId : leg.AssignedRosterPersonId)
                    .SetProperty(l => l.RespondedAtUtc, now)
                    .SetProperty(l => l.RespondedByUserId, respondedByUserId)
                    .SetProperty(l => l.UpdatedAtUtc, now),
                cancellationToken);

        if (claimed == 0)
        {
            var refreshed = await dbContext.ReservationVendorLegs
                .AsNoTracking()
                .FirstOrDefaultAsync(l => l.Id == leg.Id, cancellationToken);
            if (refreshed is not null && string.Equals(refreshed.LegStatus, targetStatus, StringComparison.Ordinal))
            {
                return VendorResult.Ok(new VendorLegDecisionResponse(
                    refreshed.Id,
                    refreshed.ReservationId,
                    refreshed.LegStatus,
                    AlreadyProcessed: true,
                    refreshed.RefundedCents,
                    ExternalRefundId: null,
                    reservation.ComplianceStatus,
                    reservation.ComplianceSummary,
                    refreshed.RespondedAtUtc));
            }

            return VendorResult.Fail<VendorLegDecisionResponse>(
                StatusCodes.Status409Conflict,
                "This booking request was already decided.");
        }

        leg.LegStatus = targetStatus;
        leg.DecisionReason = reason;
        if (accept)
        {
            leg.AssignedRosterPersonId = validatedRosterPersonId;
        }
        leg.RespondedAtUtc = now;
        leg.RespondedByUserId = respondedByUserId;
        leg.UpdatedAtUtc = now;

        string? refundId = null;
        var refundedDelta = 0;

        if (!accept)
        {
            refundedDelta = Math.Max(0, leg.SubtotalCents - leg.RefundedCents);
            refundId = await IssueLegRefundAndLedgerAsync(
                dbContext,
                tenant,
                leg,
                refundedDelta,
                $"Vendor declined — full refund for {leg.OfferingNameSnapshot}",
                now,
                cancellationToken);
        }

        await ReevaluateReservationHardRequirementsAsync(dbContext, reservation, cancellationToken);
        await EventSheetVendorSync.SyncMarketplaceLegStateAsync(
            dbContext,
            leg,
            now,
            respondedByUserId,
            EventSheetActorRoles.Vendor,
            leg.VendorNameSnapshot,
            cancellationToken: cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        var template = accept ? NotificationTemplates.VendorLegAccepted : NotificationTemplates.VendorLegDeclined;
        var customerEmail = reservation.Lead?.Email;
        if (!string.IsNullOrWhiteSpace(customerEmail))
        {
            await TrySendLegDecisionNotificationAsync(
                tenant.Id,
                customerEmail,
                template,
                leg,
                reservation.EventDate,
                refundedDelta,
                reason,
                cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(tenant.ContactEmail))
        {
            await TrySendLegDecisionNotificationAsync(
                tenant.Id,
                tenant.ContactEmail,
                template,
                leg,
                reservation.EventDate,
                refundedDelta,
                reason,
                cancellationToken);
        }

        return VendorResult.Ok(new VendorLegDecisionResponse(
            leg.Id,
            leg.ReservationId,
            leg.LegStatus,
            AlreadyProcessed: false,
            leg.RefundedCents,
            refundId,
            reservation.ComplianceStatus,
            reservation.ComplianceSummary,
            leg.RespondedAtUtc));
    }

    private async Task<(bool ExpiredNow, int RefundedAmountCents)> ExpireSingleLegAsync(
        AppDbContext dbContext,
        Tenant tenant,
        ReservationVendorLeg leg,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        const string expiryReason = "Vendor hold expired without response";

        var claimed = await dbContext.ReservationVendorLegs
            .Where(l => l.Id == leg.Id && l.LegStatus == VendorLegStatuses.PendingVendorConfirmation)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(l => l.LegStatus, VendorLegStatuses.Expired)
                    .SetProperty(l => l.DecisionReason, expiryReason)
                    .SetProperty(l => l.RespondedAtUtc, now)
                    .SetProperty(l => l.UpdatedAtUtc, now),
                cancellationToken);

        if (claimed == 0)
        {
            return (false, 0);
        }

        leg.LegStatus = VendorLegStatuses.Expired;
        leg.DecisionReason = expiryReason;
        leg.RespondedAtUtc = now;
        leg.UpdatedAtUtc = now;

        var refundAmount = Math.Max(0, leg.SubtotalCents - leg.RefundedCents);
        await IssueLegRefundAndLedgerAsync(
            dbContext,
            tenant,
            leg,
            refundAmount,
            $"Vendor hold expired — full refund for {leg.OfferingNameSnapshot}",
            now,
            cancellationToken);

        if (leg.Reservation is not null)
        {
            await ReevaluateReservationHardRequirementsAsync(dbContext, leg.Reservation, cancellationToken);
        }

        await EventSheetVendorSync.SyncMarketplaceLegStateAsync(
            dbContext,
            leg,
            now,
            actorUserId: null,
            actorRole: EventSheetActorRoles.System,
            actorDisplayName: "System",
            cancellationToken: cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        var eventDate = leg.Reservation?.EventDate ?? default;
        var customerEmail = leg.Reservation?.Lead?.Email;
        if (!string.IsNullOrWhiteSpace(customerEmail))
        {
            await TrySendLegDecisionNotificationAsync(
                tenant.Id,
                customerEmail,
                NotificationTemplates.VendorLegExpired,
                leg,
                eventDate,
                refundAmount,
                expiryReason,
                cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(tenant.ContactEmail))
        {
            await TrySendLegDecisionNotificationAsync(
                tenant.Id,
                tenant.ContactEmail,
                NotificationTemplates.VendorLegExpired,
                leg,
                eventDate,
                refundAmount,
                expiryReason,
                cancellationToken);
        }

        return (true, refundAmount);
    }

    private async Task<string?> IssueLegRefundAndLedgerAsync(
        AppDbContext dbContext,
        Tenant tenant,
        ReservationVendorLeg leg,
        int refundAmountCents,
        string description,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (refundAmountCents <= 0)
        {
            return null;
        }

        string? externalRefundId = null;

        var succeededPayments = await dbContext.Payments
            .AsNoTracking()
            .Where(p => p.ReservationId == leg.ReservationId
                        && p.Status == PaymentStatuses.Succeeded
                        && p.ExternalPaymentId != null)
            .ToListAsync(cancellationToken);
        var payment = succeededPayments.OrderByDescending(p => p.CreatedAtUtc).FirstOrDefault();

        if (payment is not null && !string.IsNullOrWhiteSpace(payment.ExternalPaymentId))
        {
            var providerConfig = ParseProviderConfig(tenant.ProviderConfigJson);
            var provider = _paymentProviderFactory.CreateProvider(providerConfig);
            var refundResult = await provider.CreateRefundAsync(
                new ProviderRefundRequest(
                    ExternalPaymentId: payment.ExternalPaymentId,
                    AmountCents: refundAmountCents,
                    IdempotencyKey: $"leg-refund-{leg.Id:N}",
                    Reason: "requested_by_customer"),
                cancellationToken);
            externalRefundId = refundResult.ExternalRefundId;
        }

        leg.RefundedCents = Math.Min(leg.SubtotalCents, leg.RefundedCents + refundAmountCents);

        var alreadyLogged = await dbContext.SettlementLedgerEntries
            .AsNoTracking()
            .AnyAsync(
                e => e.ReservationVendorLegId == leg.Id && e.EntryType == SettlementEntryTypes.LegRefund,
                cancellationToken);

        if (!alreadyLogged)
        {
            dbContext.SettlementLedgerEntries.Add(new SettlementLedgerEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                ReservationId = leg.ReservationId,
                VenueVendorId = leg.VenueVendorId,
                ReservationVendorLegId = leg.Id,
                EntryType = SettlementEntryTypes.LegRefund,
                AmountCents = -refundAmountCents,
                Description = description,
                IsPaid = false,
                PaymentReference = externalRefundId,
                CreatedAtUtc = now
            });
        }

        return externalRefundId;
    }

    private async Task ReevaluateReservationHardRequirementsAsync(
        AppDbContext dbContext,
        EventReservation reservation,
        CancellationToken cancellationToken)
    {
        await dbContext.SaveChangesAsync(cancellationToken);
        var eval = await _requirementRuleService.EvaluateReservationAsync(
            reservation.Id,
            persistStatus: true,
            cancellationToken);
        if (eval.Succeeded && eval.Value is not null)
        {
            reservation.ComplianceStatus = eval.Value.ComplianceStatus;
            reservation.ComplianceSummary = eval.Value.ComplianceSummary;
        }
    }

    public static int ComputeCustomerCancellationRefundCents(
        int refundableCents,
        DateOnly eventDate,
        DateOnly todayLocal,
        VendorCancellationPolicyTemplate policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (refundableCents <= 0)
        {
            return 0;
        }

        var daysBeforeEvent = eventDate.DayNumber - todayLocal.DayNumber;
        int percent;
        if (daysBeforeEvent > policy.FullRefundMinDaysBeforeEvent)
        {
            percent = 100;
        }
        else if (daysBeforeEvent >= policy.PartialRefundMinDaysBeforeEvent)
        {
            percent = Math.Clamp(policy.PartialRefundPercent, 0, 100);
        }
        else
        {
            percent = Math.Clamp(policy.InsideWindowRefundPercent, 0, 100);
        }

        return (int)Math.Round(refundableCents * (percent / 100m), MidpointRounding.AwayFromZero);
    }

    private async Task TrySendLegDecisionNotificationAsync(
        Guid tenantId,
        string toEmail,
        string templateType,
        ReservationVendorLeg leg,
        DateOnly eventDate,
        int refundedCents,
        string? reason,
        CancellationToken cancellationToken)
    {
        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["VendorName"] = leg.VendorNameSnapshot,
            ["OfferingName"] = leg.OfferingNameSnapshot,
            ["EventDate"] = eventDate == default ? "upcoming event" : eventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };
        if (refundedCents > 0)
        {
            tokens["RefundDisplay"] = FormatCents(refundedCents);
        }

        if (!string.IsNullOrWhiteSpace(reason))
        {
            tokens["DecisionReason"] = reason;
        }

        await TrySendNotificationAsync(tenantId, toEmail, templateType, tokens, null, cancellationToken);
    }

    private async Task TrySendNotificationAsync(
        Guid tenantId,
        string toEmail,
        string templateType,
        IReadOnlyDictionary<string, string> tokens,
        string? toName,
        CancellationToken cancellationToken)
    {
        try
        {
            await _notificationService.SendTemplatedEmailAsync(
                new SendTemplatedEmailRequest(toEmail, templateType, tokens, toName),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogLegNotificationFailed(_logger, templateType, tenantId, ex);
        }
    }

    private async Task<Tenant?> GetActiveTenantAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        var tenantId = _tenantContext.TenantId.Value;
        return await dbContext.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
    }

    private Guid? ResolveAuthenticatedVendorUserId()
    {
        if (!_currentUserService.IsAuthenticated
            || !_currentUserService.UserId.HasValue
            || _currentUserService.TenantId.HasValue
            || !_currentUserService.IsInRole(AppRoles.Vendor))
        {
            return null;
        }

        return _currentUserService.UserId.Value;
    }

    private TenantPaymentProviderConfig ParseProviderConfig(string? json)
    {
        var fallback = new TenantPaymentProviderConfig(_paymentOptions.DefaultProvider);
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallback;
        }

        try
        {
            var root = JsonNode.Parse(json) as JsonObject;
            if (root is null || !root.TryGetPropertyValue(PaymentsJsonSection, out var section) || section is null)
            {
                return fallback;
            }

            var parsed = section.Deserialize<TenantPaymentProviderConfig>(JsonOptions);
            if (parsed is null)
            {
                return fallback;
            }

            var provider = string.IsNullOrWhiteSpace(parsed.Provider) ? _paymentOptions.DefaultProvider : parsed.Provider.Trim();
            return parsed with { Provider = provider };
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static DateOnly GetVenueLocalDate(DateTimeOffset utcNow, string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
                return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return DateOnly.FromDateTime(utcNow.UtcDateTime);
    }

    private static string BuildAbsoluteUrl(Tenant tenant, string relativeUrl)
    {
        var primaryDomain = tenant.Domains
            .OrderByDescending(d => d.IsPrimary)
            .ThenByDescending(d => d.SslVerified)
            .Select(d => d.HostName)
            .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));

        return string.IsNullOrWhiteSpace(primaryDomain) ? relativeUrl : $"https://{primaryDomain}{relativeUrl}";
    }

    private static string GenerateSecureToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    private static string HashToken(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

    private static string FormatCents(int cents) =>
        (cents / 100m).ToString("C2", CultureInfo.GetCultureInfo("en-US"));

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static ReservationVendorLegDto MapLeg(ReservationVendorLeg l) =>
        new(
            l.Id,
            l.ReservationId,
            l.VenueVendorId,
            l.VendorOfferingId,
            l.VendorNameSnapshot,
            l.OfferingNameSnapshot,
            l.CategorySnapshot,
            l.PricingModelSnapshot,
            l.UnitPriceCentsSnapshot,
            l.Quantity,
            l.GuestCountSnapshot,
            l.DurationHoursSnapshot,
            l.MinimumGuestCountSnapshot,
            l.MinimumChargeCentsSnapshot,
            l.SubtotalCents,
            l.RefundedCents,
            l.LegStatus,
            l.DecisionReason,
            l.HoldExpiresAtUtc,
            l.RespondedAtUtc,
            l.FinalCountDeadlineDate,
            l.ReplacedByLegId,
            l.CreatedAtUtc);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to dispatch vendor booking notification '{TemplateType}' for tenant {TenantId}.")]
    private static partial void LogLegNotificationFailed(ILogger logger, string templateType, Guid tenantId, Exception ex);
}
