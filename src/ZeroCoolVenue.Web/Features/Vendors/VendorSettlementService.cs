using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed partial class VendorSettlementService : IVendorSettlementService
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
    private readonly IVenueRequirementRuleService _requirementRuleService;
    private readonly INotificationService _notificationService;
    private readonly PaymentOptions _paymentOptions;
    private readonly VendorMarketplacePolicyOptions _policyDefaults;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VendorSettlementService> _logger;

    public VendorSettlementService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IPaymentProviderFactory paymentProviderFactory,
        IVenueRequirementRuleService requirementRuleService,
        INotificationService notificationService,
        IOptions<PaymentOptions> paymentOptions,
        IOptions<VendorMarketplacePolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<VendorSettlementService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(paymentProviderFactory);
        ArgumentNullException.ThrowIfNull(requirementRuleService);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(paymentOptions);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _paymentProviderFactory = paymentProviderFactory;
        _requirementRuleService = requirementRuleService;
        _notificationService = notificationService;
        _paymentOptions = paymentOptions.Value;
        _policyDefaults = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public Task<VendorResult<FinalCountAdjustmentResponse>> AdjustFinalGuestCountAsCustomerAsync(
        Guid reservationId,
        UpdateFinalGuestCountRequest request,
        CancellationToken cancellationToken = default) =>
        AdjustFinalGuestCountInternalAsync(reservationId, request, isCustomerRequest: true, cancellationToken);

    public Task<VendorResult<FinalCountAdjustmentResponse>> AdjustFinalGuestCountAsAdminAsync(
        Guid reservationId,
        UpdateFinalGuestCountRequest request,
        CancellationToken cancellationToken = default) =>
        AdjustFinalGuestCountInternalAsync(reservationId, request, isCustomerRequest: false, cancellationToken);

    public async Task<VendorResult<SettlementSummaryResponse>> GetSettlementSummaryAsync(
        Guid? reservationId = null,
        Guid? venueVendorId = null,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<SettlementSummaryResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        IQueryable<SettlementLedgerEntry> query = dbContext.SettlementLedgerEntries
            .AsNoTracking()
            .Include(e => e.Reservation)
            .ThenInclude(r => r!.Lead)
            .Include(e => e.VenueVendor)
            .ThenInclude(v => v!.VendorAccount);

        if (reservationId.HasValue)
        {
            query = query.Where(e => e.ReservationId == reservationId.Value);
        }

        if (venueVendorId.HasValue)
        {
            query = query.Where(e => e.VenueVendorId == venueVendorId.Value);
        }

        var entries = await query.ToListAsync(cancellationToken);

        var rows = entries
            .GroupBy(e => (e.ReservationId, e.VenueVendorId))
            .Select(BuildSettlementRow)
            .OrderBy(r => r.EventDate)
            .ThenBy(r => r.VendorName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return VendorResult.Ok(new SettlementSummaryResponse(
            TotalCollectedCents: rows.Sum(r => r.CollectedCents),
            TotalRefundsCents: rows.Sum(r => r.RefundsCents),
            TotalAdjustmentsCents: rows.Sum(r => r.AdjustmentsCents),
            TotalNetOwedCents: rows.Sum(r => r.NetOwedCents),
            TotalPaidCents: rows.Sum(r => r.PaidCents),
            TotalUnpaidCents: rows.Sum(r => r.UnpaidCents),
            Rows: rows));
    }

    public async Task<VendorResult<VendorEventSettlementRowDto>> MarkSettlementPaidAsync(
        MarkSettlementPaidRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ReservationId == Guid.Empty || request.VenueVendorId == Guid.Empty)
        {
            return VendorResult.Fail<VendorEventSettlementRowDto>(
                StatusCodes.Status400BadRequest,
                "ReservationId and VenueVendorId are required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<VendorEventSettlementRowDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var entries = await dbContext.SettlementLedgerEntries
            .Include(e => e.Reservation)
            .ThenInclude(r => r!.Lead)
            .Include(e => e.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .Where(e => e.ReservationId == request.ReservationId && e.VenueVendorId == request.VenueVendorId)
            .ToListAsync(cancellationToken);

        if (entries.Count == 0)
        {
            return VendorResult.Fail<VendorEventSettlementRowDto>(
                StatusCodes.Status404NotFound,
                "No settlement ledger entries found for that event and vendor.");
        }

        var now = _timeProvider.GetUtcNow();
        var reference = NormalizeOptional(request.PaymentReference, 200);

        foreach (var entry in entries)
        {
            entry.IsPaid = request.IsPaid;
            entry.PaidAtUtc = request.IsPaid ? now : null;
            entry.MarkedPaidByUserId = request.IsPaid ? _currentUserService.UserId : null;
            entry.PaymentReference = request.IsPaid ? reference : null;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return VendorResult.Ok(BuildSettlementRow(entries));
    }

    public async Task<VendorResult<string>> ExportSettlementCsvAsync(
        Guid? reservationId = null,
        Guid? venueVendorId = null,
        CancellationToken cancellationToken = default)
    {
        var summary = await GetSettlementSummaryAsync(reservationId, venueVendorId, cancellationToken);
        if (!summary.Succeeded || summary.Value is null)
        {
            return VendorResult.Fail<string>(summary.StatusCode, summary.ErrorMessage ?? "Unable to export settlement CSV.");
        }

        return VendorResult.Ok(SettlementCsvFormatter.BuildCsv(summary.Value.Rows));
    }

    public async Task<VendorResult<IReadOnlyList<EventDayRosterDto>>> GetEventDayRostersAsync(
        Guid? reservationId = null,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<IReadOnlyList<EventDayRosterDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var todayLocal = GetVenueLocalDate(_timeProvider.GetUtcNow(), tenant.TimeZoneId);

        IQueryable<EventReservation> resQuery = dbContext.EventReservations
            .AsNoTracking()
            .Include(r => r.Lead)
            .Where(r => r.Status != ReservationStatuses.Cancelled);

        if (reservationId.HasValue)
        {
            resQuery = resQuery.Where(r => r.Id == reservationId.Value);
        }
        else
        {
            resQuery = resQuery.Where(r => r.EventDate >= todayLocal);
        }

        var reservations = await resQuery.ToListAsync(cancellationToken);
        if (reservations.Count == 0)
        {
            return VendorResult.Ok<IReadOnlyList<EventDayRosterDto>>([]);
        }

        var resIds = reservations.Select(r => r.Id).ToList();
        var legs = await dbContext.ReservationVendorLegs
            .AsNoTracking()
            .Include(l => l.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .Include(l => l.AssignedRosterPerson)
            .Where(l => resIds.Contains(l.ReservationId)
                        && (l.LegStatus == VendorLegStatuses.Confirmed || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation))
            .ToListAsync(cancellationToken);

        var vendorIds = legs.Select(l => l.VenueVendorId).Distinct().ToList();
        var docs = vendorIds.Count == 0
            ? []
            : await dbContext.VendorDocuments
                .AsNoTracking()
                .Where(d => vendorIds.Contains(d.VenueVendorId))
                .ToListAsync(cancellationToken);

        var docsByVendor = docs.GroupBy(d => d.VenueVendorId).ToDictionary(g => g.Key, g => g.ToList());
        var legsByRes = legs.GroupBy(l => l.ReservationId).ToDictionary(g => g.Key, g => g.ToList());

        var legIds = legs.Select(l => l.Id).ToList();
        var sheetVendorEntriesByLeg = legIds.Count == 0
            ? new Dictionary<Guid, EventSheetVendorEntry>()
            : await dbContext.EventSheetVendorEntries
                .AsNoTracking()
                .Where(v => v.ReservationVendorLegId != null && legIds.Contains(v.ReservationVendorLegId.Value))
                .ToDictionaryAsync(v => v.ReservationVendorLegId!.Value, v => v, cancellationToken);

        var rosters = new List<EventDayRosterDto>();

        foreach (var res in reservations.OrderBy(r => r.EventDate))
        {
            if (!legsByRes.TryGetValue(res.Id, out var resLegs) || resLegs.Count == 0)
            {
                continue;
            }

            var vendorItems = new List<EventDayVendorRosterItemDto>();
            foreach (var leg in resLegs.OrderBy(l => l.CategorySnapshot, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.VendorNameSnapshot, StringComparer.OrdinalIgnoreCase))
            {
                var vendorDocs = docsByVendor.GetValueOrDefault(leg.VenueVendorId) ?? [];
                var docIssues = new List<string>();
                var validDocs = 0;

                foreach (var group in vendorDocs.GroupBy(d => d.DocumentType, StringComparer.OrdinalIgnoreCase))
                {
                    var anyValid = group.Any(d =>
                        VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                            d.VerificationStatus, d.ExpiresOn, res.EventDate, group.Key).IsValidForEvent);
                    if (anyValid)
                    {
                        validDocs++;
                    }
                    else
                    {
                        var latest = group.OrderByDescending(d => d.UploadedAtUtc).First();
                        var eval = VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                            latest.VerificationStatus, latest.ExpiresOn, res.EventDate, group.Key);
                        docIssues.Add(eval.Message);
                    }
                }

                if (leg.AssignedRosterPerson is not null)
                {
                    var licEval = VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                        leg.AssignedRosterPerson.VerificationStatus,
                        leg.AssignedRosterPerson.LicenseExpiresOn,
                        res.EventDate,
                        $"License ({leg.AssignedRosterPerson.FullName})");
                    if (!licEval.IsValidForEvent)
                    {
                        docIssues.Add(licEval.Message);
                    }
                }

                var docSummary = docIssues.Count > 0
                    ? string.Join(" | ", docIssues)
                    : validDocs > 0
                        ? $"{validDocs} document type(s) verified through {res.EventDate:yyyy-MM-dd}"
                        : "No compliance documents uploaded";

                sheetVendorEntriesByLeg.TryGetValue(leg.Id, out var sheetEntry);

                vendorItems.Add(new EventDayVendorRosterItemDto(
                    LegId: leg.Id,
                    VenueVendorId: leg.VenueVendorId,
                    VendorName: leg.VendorNameSnapshot,
                    Category: leg.CategorySnapshot,
                    ContactName: sheetEntry?.DayOfContactName ?? leg.VenueVendor?.VendorAccount?.ContactName,
                    ContactEmail: sheetEntry?.DayOfContactEmail ?? leg.VenueVendor?.VendorAccount?.Email,
                    ContactPhone: sheetEntry?.DayOfContactPhone ?? leg.VenueVendor?.VendorAccount?.Phone,
                    OfferingName: leg.OfferingNameSnapshot,
                    Quantity: leg.Quantity,
                    GuestCountSnapshot: leg.GuestCountSnapshot ?? res.GuestCount,
                    DurationHoursSnapshot: leg.DurationHoursSnapshot ?? res.EventDurationHours,
                    LegStatus: leg.LegStatus,
                    LoadInNotes: sheetEntry?.LoadInNotes ?? leg.VenueVendor?.LoadInNotes,
                    AssignedRosterPersonName: leg.AssignedRosterPerson?.FullName,
                    AssignedLicenseNumber: leg.AssignedRosterPerson?.LicenseNumber,
                    AssignedLicenseExpiresOn: leg.AssignedRosterPerson?.LicenseExpiresOn,
                    DocumentStatusSummary: docSummary,
                    HasComplianceIssues: docIssues.Count > 0,
                    ArrivalLocal: sheetEntry?.ArrivalLocal,
                    SetupReadyLocal: sheetEntry?.SetupReadyLocal,
                    TeardownStartLocal: sheetEntry?.TeardownStartLocal,
                    DepartureLocal: sheetEntry?.DepartureLocal));
            }

            rosters.Add(new EventDayRosterDto(
                ReservationId: res.Id,
                EventDate: res.EventDate,
                PackageName: res.PackageName,
                CustomerName: res.Lead?.FullName ?? "Event Host",
                GuestCount: res.GuestCount,
                EventDurationHours: res.EventDurationHours,
                ComplianceStatus: res.ComplianceStatus,
                Vendors: vendorItems));
        }

        return VendorResult.Ok<IReadOnlyList<EventDayRosterDto>>(rosters);
    }

    public async Task<VendorResult<FinalCountReminderSweepResult>> SendFinalCountDeadlineRemindersAsync(
        CancellationToken cancellationToken = default)
    {
        Tenant? tenant;
        var toSend = new List<(string Email, string? ToName, string CustomerName, DateOnly EventDate, DateOnly DeadlineDate, int CurrentGuestCount)>();
        var inspected = 0;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<FinalCountReminderSweepResult>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var todayLocal = GetVenueLocalDate(_timeProvider.GetUtcNow(), tenant.TimeZoneId);

            var perGuestLegs = await dbContext.ReservationVendorLegs
                .AsNoTracking()
                .Include(l => l.Reservation)
                .ThenInclude(r => r!.Lead)
                .Where(l => l.PricingModelSnapshot == VendorPricingModels.PerGuest
                            && l.FinalCountDeadlineDate != null
                            && (l.LegStatus == VendorLegStatuses.Confirmed || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation))
                .ToListAsync(cancellationToken);

            var existingSubjects = (await dbContext.NotificationLogs
                .AsNoTracking()
                .Where(n => n.TemplateType == NotificationTemplates.FinalCountDeadlineReminder)
                .Select(n => $"{n.Recipient}|{n.Subject}")
                .ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var group in perGuestLegs.GroupBy(l => l.ReservationId))
            {
                var res = group.First().Reservation;
                if (res is null || res.EventDate < todayLocal)
                {
                    continue;
                }

                inspected++;
                var earliestDeadline = group.Min(l => l.FinalCountDeadlineDate!.Value);
                var daysUntilDeadline = earliestDeadline.DayNumber - todayLocal.DayNumber;
                if (daysUntilDeadline is < 0 or > 3)
                {
                    continue;
                }

                var deadlineStr = earliestDeadline.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var expectedSubject = $"Final Guest Count Deadline Approaching ({deadlineStr}) — {tenant.Name}";
                var customerName = res.Lead?.FullName ?? "Event Host";
                var guestCount = res.GuestCount ?? group.First().GuestCountSnapshot ?? 0;

                if (!string.IsNullOrWhiteSpace(res.Lead?.Email)
                    && !existingSubjects.Contains($"{res.Lead.Email}|{expectedSubject}"))
                {
                    toSend.Add((res.Lead.Email, customerName, customerName, res.EventDate, earliestDeadline, guestCount));
                    existingSubjects.Add($"{res.Lead.Email}|{expectedSubject}");
                }

                if (!string.IsNullOrWhiteSpace(tenant.ContactEmail)
                    && !existingSubjects.Contains($"{tenant.ContactEmail}|{expectedSubject}"))
                {
                    toSend.Add((tenant.ContactEmail, tenant.Name, customerName, res.EventDate, earliestDeadline, guestCount));
                    existingSubjects.Add($"{tenant.ContactEmail}|{expectedSubject}");
                }
            }
        }

        var sentCount = 0;
        foreach (var item in toSend)
        {
            try
            {
                var dispatch = await _notificationService.SendTemplatedEmailAsync(
                    new SendTemplatedEmailRequest(
                        ToEmail: item.Email,
                        TemplateType: NotificationTemplates.FinalCountDeadlineReminder,
                        Tokens: new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["CustomerName"] = item.CustomerName,
                            ["EventDate"] = item.EventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            ["DeadlineDate"] = item.DeadlineDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            ["CurrentGuestCount"] = item.CurrentGuestCount.ToString(CultureInfo.InvariantCulture)
                        },
                        ToName: item.ToName),
                    cancellationToken);

                if (dispatch.Succeeded)
                {
                    sentCount++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFinalCountReminderFailed(_logger, item.Email, ex);
            }
        }

        return VendorResult.Ok(new FinalCountReminderSweepResult(sentCount, inspected));
    }

    private async Task<VendorResult<FinalCountAdjustmentResponse>> AdjustFinalGuestCountInternalAsync(
        Guid reservationId,
        UpdateFinalGuestCountRequest request,
        bool isCustomerRequest,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.NewGuestCount is < 1 or > 10000)
        {
            return VendorResult.Fail<FinalCountAdjustmentResponse>(
                StatusCodes.Status400BadRequest,
                "NewGuestCount must be between 1 and 10,000.");
        }

        if (isCustomerRequest && (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue))
        {
            return VendorResult.Fail<FinalCountAdjustmentResponse>(
                StatusCodes.Status403Forbidden,
                "Customer authentication is required.");
        }

        int previousGuestCount;
        var adjustedLegs = new List<FinalCountLegAdjustmentDto>();
        var totalRefunded = 0;
        var netDelta = 0;
        string? balanceCheckoutUrl = null;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<FinalCountAdjustmentResponse>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var reservation = await dbContext.EventReservations
                .Include(r => r.Lead)
                .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

            if (reservation is null)
            {
                return VendorResult.Fail<FinalCountAdjustmentResponse>(
                    StatusCodes.Status404NotFound,
                    "Event reservation not found for this venue.");
            }

            if (isCustomerRequest && reservation.CustomerUserId != _currentUserService.UserId!.Value)
            {
                return VendorResult.Fail<FinalCountAdjustmentResponse>(
                    StatusCodes.Status403Forbidden,
                    "You can only update final guest counts on your own reservations.");
            }

            var now = _timeProvider.GetUtcNow();
            var todayLocal = GetVenueLocalDate(now, tenant.TimeZoneId);
            var policy = VendorCatalogService.ResolveVenuePolicy(tenant.VendorPolicyJson, _policyDefaults);

            var perGuestLegs = await dbContext.ReservationVendorLegs
                .Where(l => l.ReservationId == reservationId
                            && l.PricingModelSnapshot == VendorPricingModels.PerGuest
                            && (l.LegStatus == VendorLegStatuses.Confirmed || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation))
                .ToListAsync(cancellationToken);

            if (isCustomerRequest)
            {
                foreach (var leg in perGuestLegs)
                {
                    var deadline = leg.FinalCountDeadlineDate
                        ?? reservation.EventDate.AddDays(-Math.Max(0, policy.DefaultFinalCountDeadlineDaysBeforeEvent));
                    if (todayLocal > deadline)
                    {
                        return VendorResult.Fail<FinalCountAdjustmentResponse>(
                            StatusCodes.Status409Conflict,
                            $"The final guest count deadline ({deadline:yyyy-MM-dd}) for '{leg.OfferingNameSnapshot}' has passed. Please contact the venue.");
                    }
                }
            }

            previousGuestCount = reservation.GuestCount ?? 0;
            reservation.GuestCount = request.NewGuestCount;

            var succeededPayment = (await dbContext.Payments
                .AsNoTracking()
                .Where(p => p.ReservationId == reservationId && p.Status == PaymentStatuses.Succeeded && p.ExternalPaymentId != null)
                .ToListAsync(cancellationToken))
                .OrderByDescending(p => p.CreatedAtUtc)
                .FirstOrDefault();

            var providerConfig = ParseProviderConfig(tenant.ProviderConfigJson);
            var paymentProvider = _paymentProviderFactory.CreateProvider(providerConfig);

            foreach (var leg in perGuestLegs)
            {
                var calc = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
                    PricingModel: leg.PricingModelSnapshot,
                    UnitPriceCents: leg.UnitPriceCentsSnapshot,
                    Quantity: leg.Quantity,
                    GuestCount: request.NewGuestCount,
                    DurationHours: leg.DurationHoursSnapshot ?? reservation.EventDurationHours ?? 4m,
                    MinimumGuestCount: leg.MinimumGuestCountSnapshot,
                    MinimumChargeCents: leg.MinimumChargeCentsSnapshot));

                var oldSubtotal = leg.SubtotalCents;
                var newSubtotal = calc.SubtotalCents;
                var delta = newSubtotal - oldSubtotal;

                leg.GuestCountSnapshot = calc.EffectiveGuestCount;
                leg.SubtotalCents = newSubtotal;
                leg.UpdatedAtUtc = now;

                string? refundId = null;

                if (delta != 0)
                {
                    netDelta += delta;

                    if (delta < 0)
                    {
                        var refundAmount = Math.Abs(delta);
                        if (succeededPayment?.ExternalPaymentId is not null)
                        {
                            var cappedRefundCents = Math.Min(refundAmount, Math.Max(0, succeededPayment.AmountCents));
                            if (cappedRefundCents > 0)
                            {
                                var refundResult = await paymentProvider.CreateRefundAsync(
                                    new ProviderRefundRequest(
                                        ExternalPaymentId: succeededPayment.ExternalPaymentId,
                                        AmountCents: cappedRefundCents,
                                        IdempotencyKey: $"finalcount-{leg.Id:N}-{request.NewGuestCount}-{now.ToUnixTimeSeconds()}",
                                        Reason: $"Final guest count reduced to {request.NewGuestCount}"),
                                    cancellationToken);
                                refundId = refundResult.ExternalRefundId;
                                totalRefunded += cappedRefundCents;
                            }
                        }
                        else
                        {
                            totalRefunded += refundAmount;
                        }
                    }

                    dbContext.SettlementLedgerEntries.Add(new SettlementLedgerEntry
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenant.Id,
                        ReservationId = reservation.Id,
                        VenueVendorId = leg.VenueVendorId,
                        ReservationVendorLegId = leg.Id,
                        EntryType = SettlementEntryTypes.FinalCountAdjustment,
                        AmountCents = delta,
                        Description = $"Final guest count adjusted {previousGuestCount} -> {request.NewGuestCount} (billed {calc.EffectiveGuestCount}) — {leg.OfferingNameSnapshot}",
                        IsPaid = false,
                        CreatedAtUtc = now
                    });
                }

                adjustedLegs.Add(new FinalCountLegAdjustmentDto(
                    LegId: leg.Id,
                    VendorName: leg.VendorNameSnapshot,
                    OfferingName: leg.OfferingNameSnapshot,
                    OldSubtotalCents: oldSubtotal,
                    NewSubtotalCents: newSubtotal,
                    DeltaCents: delta,
                    EffectiveGuestCount: calc.EffectiveGuestCount,
                    ExternalRefundId: refundId));
            }

            if (netDelta > 0)
            {
                reservation.TotalContractCents += netDelta;

                var deltaPaymentId = Guid.NewGuid();
                var baseUrl = BuildBaseUrl(tenant);
                var checkoutResult = await paymentProvider.CreateCheckoutSessionAsync(
                    new ProviderCheckoutRequest(
                        PaymentType: PaymentTypes.Balance,
                        AmountCents: netDelta,
                        Currency: _paymentOptions.DefaultCurrency,
                        Description: $"{tenant.Name} — Final Guest Count Adjustment ({reservation.EventDate:yyyy-MM-dd})",
                        CustomerEmail: reservation.Lead?.Email ?? "guest@example.com",
                        SuccessUrl: $"{baseUrl}/payment?status=success&paymentId={deltaPaymentId}",
                        CancelUrl: $"{baseUrl}/payment?status=cancelled&paymentId={deltaPaymentId}",
                        Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["payment_id"] = deltaPaymentId.ToString(),
                            ["reservation_id"] = reservation.Id.ToString(),
                            ["tenant_id"] = tenant.Id.ToString(),
                            ["adjustment_type"] = "final_guest_count"
                        }),
                    cancellationToken);

                dbContext.Payments.Add(new Payment
                {
                    Id = deltaPaymentId,
                    TenantId = tenant.Id,
                    ReservationId = reservation.Id,
                    Provider = checkoutResult.ProviderName,
                    ExternalCheckoutId = checkoutResult.ExternalCheckoutId,
                    PaymentType = PaymentTypes.Balance,
                    AmountCents = netDelta,
                    Currency = _paymentOptions.DefaultCurrency,
                    Status = PaymentStatuses.Pending,
                    CreatedAtUtc = now
                });

                balanceCheckoutUrl = checkoutResult.CheckoutUrl;
            }
            else if (netDelta < 0)
            {
                reservation.TotalContractCents = Math.Max(0, reservation.TotalContractCents + netDelta);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        // Re-evaluate venue requirement rules (e.g. staffing ratios when guest count crosses a threshold)
        var complianceResult = await _requirementRuleService.EvaluateReservationAsync(
            reservationId,
            persistStatus: true,
            cancellationToken);

        var complianceStatus = complianceResult.Succeeded && complianceResult.Value is not null
            ? complianceResult.Value.ComplianceStatus
            : ReservationComplianceStatuses.NotApplicable;
        var complianceSummary = complianceResult.Succeeded ? complianceResult.Value?.ComplianceSummary : null;

        return VendorResult.Ok(new FinalCountAdjustmentResponse(
            ReservationId: reservationId,
            PreviousGuestCount: previousGuestCount,
            NewGuestCount: request.NewGuestCount,
            NetDeltaCents: netDelta,
            TotalRefundedCents: totalRefunded,
            AdditionalBalanceDueCents: netDelta > 0 ? netDelta : 0,
            BalanceCheckoutUrl: balanceCheckoutUrl,
            ComplianceStatus: complianceStatus,
            ComplianceSummary: complianceSummary,
            AdjustedLegs: adjustedLegs));
    }

    private static VendorEventSettlementRowDto BuildSettlementRow(IEnumerable<SettlementLedgerEntry> group)
    {
        var list = group.OrderBy(e => e.CreatedAtUtc).ToList();
        var first = list[0];
        var collected = list.Where(e => string.Equals(e.EntryType, SettlementEntryTypes.LegCharge, StringComparison.Ordinal)).Sum(e => e.AmountCents);
        var refunds = list.Where(e => string.Equals(e.EntryType, SettlementEntryTypes.LegRefund, StringComparison.Ordinal)).Sum(e => e.AmountCents);
        var adjustments = list.Where(e =>
                string.Equals(e.EntryType, SettlementEntryTypes.FinalCountAdjustment, StringComparison.Ordinal)
                || string.Equals(e.EntryType, SettlementEntryTypes.ManualAdjustment, StringComparison.Ordinal))
            .Sum(e => e.AmountCents);
        var netOwed = collected + refunds + adjustments;
        var paid = list.Where(e => e.IsPaid).Sum(e => e.AmountCents);
        var unpaid = netOwed - paid;
        var isFullyPaid = list.All(e => e.IsPaid) || (netOwed <= 0 && list.Count > 0);
        var latestPaid = list.Where(e => e.IsPaid).OrderByDescending(e => e.PaidAtUtc).FirstOrDefault();

        var vendorName = !string.IsNullOrWhiteSpace(first.VenueVendor?.DisplayNameOverride)
            ? first.VenueVendor!.DisplayNameOverride!
            : first.VenueVendor?.VendorAccount?.BusinessName ?? "Vendor";

        return new VendorEventSettlementRowDto(
            ReservationId: first.ReservationId,
            EventDate: first.Reservation?.EventDate ?? default,
            PackageName: first.Reservation?.PackageName ?? "Event Package",
            CustomerName: first.Reservation?.Lead?.FullName ?? "Event Host",
            VenueVendorId: first.VenueVendorId,
            VendorName: vendorName,
            Category: first.VenueVendor?.PrimaryCategory ?? VendorCategories.Other,
            CollectedCents: collected,
            RefundsCents: refunds,
            AdjustmentsCents: adjustments,
            NetOwedCents: netOwed,
            PaidCents: paid,
            UnpaidCents: unpaid,
            IsFullyPaid: isFullyPaid,
            LatestPaymentReference: latestPaid?.PaymentReference,
            LatestPaidAtUtc: latestPaid?.PaidAtUtc,
            Entries: list.Select(e => new SettlementLedgerEntryDto(
                e.Id,
                e.ReservationId,
                e.VenueVendorId,
                e.ReservationVendorLegId,
                e.EntryType,
                e.AmountCents,
                e.Description,
                e.IsPaid,
                e.PaidAtUtc,
                e.MarkedPaidByUserId,
                e.PaymentReference,
                e.CreatedAtUtc)).ToList());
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

    private static string BuildBaseUrl(Tenant tenant)
    {
        var primary = tenant.Domains?.FirstOrDefault(d => d.IsPrimary)?.HostName
            ?? tenant.Domains?.FirstOrDefault()?.HostName
            ?? $"{tenant.Slug}.localhost";
        return $"https://{primary}";
    }

    private async Task<bool> HasActiveTenantAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return false;
        }

        var tenantId = _tenantContext.TenantId.Value;
        return await dbContext.Tenants.AsNoTracking().AnyAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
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

    private static DateOnly GetVenueLocalDate(DateTimeOffset utcNow, string timeZoneId)
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(utcNow.UtcDateTime);
        }
        catch (InvalidTimeZoneException)
        {
            return DateOnly.FromDateTime(utcNow.UtcDateTime);
        }
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to dispatch FinalCountDeadlineReminder to {Email}.")]
    private static partial void LogFinalCountReminderFailed(ILogger logger, string email, Exception ex);
}
