using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Features.Tours;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.Reviews;

public sealed partial class ReviewSchedulerService : IReviewSchedulerService
{
    private static readonly HashSet<string> EligibleBookingStatuses = new(StringComparer.Ordinal)
    {
        ReservationStatuses.DateHeld,
        ReservationStatuses.Contracted,
        ReservationStatuses.Completed
    };

    private static readonly HashSet<string> NonSkippedRequestStatuses = new(StringComparer.Ordinal)
    {
        ReviewRequestStatuses.Created,
        ReviewRequestStatuses.Sent,
        ReviewRequestStatuses.Reminded,
        ReviewRequestStatuses.Submitted,
        ReviewRequestStatuses.Expired,
        ReviewRequestStatuses.Revoked,
        ReviewRequestStatuses.OptedOut
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ReviewPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReviewSchedulerService> _logger;

    public ReviewSchedulerService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        IOptions<ReviewPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<ReviewSchedulerService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<ReviewRequestSweepResult> SweepEligibleBookingsAsync(
        ReviewRequestSweepOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveOptions = options ?? new ReviewRequestSweepOptions();
        var nowUtc = _timeProvider.GetUtcNow();

        await using var readDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        IQueryable<Tenant> tenantQuery = readDb.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.IsActive);

        if (effectiveOptions.TenantId.HasValue)
        {
            var filterTenantId = effectiveOptions.TenantId.Value;
            tenantQuery = tenantQuery.Where(t => t.Id == filterTenantId);
        }

        var tenants = await tenantQuery
            .OrderBy(t => t.Id)
            .ToListAsync(cancellationToken);

        if (tenants.Count == 0)
        {
            return new ReviewRequestSweepResult(
                DryRun: effectiveOptions.DryRun,
                VenuesEvaluated: 0,
                VenuesEnabled: 0,
                VenuesOutsideSendWindow: 0,
                ReservationsInspected: 0,
                RequestsCreated: 0,
                SkippedCount: 0,
                ExistingRequestCount: 0,
                Decisions: []);
        }

        var tenantIds = tenants.Select(t => t.Id).ToList();
        var settingsMap = await readDb.VenueReviewSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => tenantIds.Contains(s.TenantId))
            .ToDictionaryAsync(s => s.TenantId, cancellationToken);

        var platformDefaultCulture = await readDb.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive && l.IsDefault)
            .Select(l => l.CultureCode)
            .FirstOrDefaultAsync(cancellationToken)
            ?? LocalizationDefaults.DefaultCultureCode;

        var venuesEvaluated = 0;
        var venuesEnabled = 0;
        var venuesOutsideSendWindow = 0;
        var reservationsInspected = 0;
        var requestsCreated = 0;
        var skippedCount = 0;
        var existingRequestCount = 0;
        var decisions = new List<ReviewRequestDecisionItem>();

        var sendWindowStart = Math.Clamp(_policyOptions.PreferredSendWindowStartHourLocal, 0, 23);
        var sendWindowEnd = Math.Clamp(_policyOptions.PreferredSendWindowEndHourLocal, 1, 24);

        foreach (var tenant in tenants)
        {
            venuesEvaluated++;

            // Disabled venues behave identically to before: zero requests, zero skip rows, zero audits.
            if (!settingsMap.TryGetValue(tenant.Id, out var settings) || !settings.Enabled)
            {
                continue;
            }

            venuesEnabled++;

            var tz = TourSlotEngine.ResolveTimeZone(tenant.TimeZoneId);
            var localNow = TimeZoneInfo.ConvertTime(nowUtc, tz);
            if (!effectiveOptions.IgnoreLocalSendWindow
                && (localNow.Hour < sendWindowStart || localNow.Hour >= sendWindowEnd))
            {
                venuesOutsideSendWindow++;
                continue;
            }

            var todayLocal = DateOnly.FromDateTime(localNow.DateTime);
            var requestDelayDays = Math.Clamp(
                settings.RequestDelayDays,
                _policyOptions.MinRequestDelayDays,
                _policyOptions.MaxRequestDelayDays);
            var tokenExpiryDays = Math.Clamp(
                settings.TokenExpiryDays,
                _policyOptions.MinTokenExpiryDays,
                _policyOptions.MaxTokenExpiryDays);

            var maxEligibleEventDate = todayLocal.AddDays(-requestDelayDays);
            var minEventDateExclusive = todayLocal.AddDays(-tokenExpiryDays);

            var candidateReservations = await readDb.EventReservations
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(r => r.Lead)
                .Where(r => r.TenantId == tenant.Id
                            && r.EventDate <= maxEligibleEventDate
                            && r.EventDate > minEventDateExclusive)
                .OrderBy(r => r.EventDate)
                .ThenBy(r => r.Id)
                .ToListAsync(cancellationToken);

            if (candidateReservations.Count == 0)
            {
                continue;
            }

            var reservationIds = candidateReservations.Select(r => r.Id).ToList();

            var existingRequests = await readDb.ReviewRequests
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(rr => rr.TenantId == tenant.Id && reservationIds.Contains(rr.ReservationId))
                .ToListAsync(cancellationToken);

            var existingRequestsByReservation = existingRequests
                .GroupBy(rr => rr.ReservationId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var reviewedReservationIds = (await readDb.Reviews
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == tenant.Id
                            && r.ReservationId.HasValue
                            && reservationIds.Contains(r.ReservationId.Value)
                            && r.Status != ReviewStatuses.Withdrawn)
                .Select(r => r.ReservationId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken))
                .ToHashSet();

            var paymentsByReservation = (await readDb.Payments
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(p => p.TenantId == tenant.Id
                            && p.ReservationId.HasValue
                            && reservationIds.Contains(p.ReservationId.Value))
                .ToListAsync(cancellationToken))
                .GroupBy(p => p.ReservationId!.Value)
                .ToDictionary(g => g.Key, g => g.ToList());

            var optOutEmailHashes = (await readDb.ReviewOptOuts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(o => o.TenantId == tenant.Id)
                .Select(o => o.EmailHash)
                .ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var reservation in candidateReservations)
            {
                reservationsInspected++;

                existingRequestsByReservation.TryGetValue(reservation.Id, out var priorRequests);
                priorRequests ??= [];

                var existingNonSkipped = priorRequests.FirstOrDefault(rr => NonSkippedRequestStatuses.Contains(rr.Status));
                if (existingNonSkipped is not null)
                {
                    existingRequestCount++;
                    decisions.Add(new ReviewRequestDecisionItem(
                        TenantId: tenant.Id,
                        ReservationId: reservation.Id,
                        Outcome: ReviewSweepOutcomes.ExistingRequest,
                        SkipReason: null,
                        ResolvedLocale: existingNonSkipped.Locale,
                        ReviewRequestId: existingNonSkipped.Id));
                    continue;
                }

                var resolvedLocale = ResolveCustomerLocale(reservation.BookingLocale, platformDefaultCulture);
                var rawEmail = reservation.Lead?.Email;
                var hasValidEmail = ReviewTokenUtility.IsValidEmail(rawEmail);
                var normalizedEmail = hasValidEmail ? ReviewTokenUtility.NormalizeEmail(rawEmail) : string.Empty;
                var emailHash = hasValidEmail ? ReviewTokenUtility.HashEmail(normalizedEmail) : string.Empty;

                var skipReason = EvaluateSkipReason(
                    reservation,
                    reviewedReservationIds,
                    paymentsByReservation,
                    hasValidEmail,
                    emailHash,
                    optOutEmailHashes);

                if (skipReason is not null)
                {
                    var existingSameSkip = priorRequests.FirstOrDefault(rr =>
                        string.Equals(rr.Status, ReviewRequestStatuses.Skipped, StringComparison.Ordinal)
                        && string.Equals(rr.SkipReason, skipReason, StringComparison.Ordinal));

                    if (existingSameSkip is not null)
                    {
                        existingRequestCount++;
                        decisions.Add(new ReviewRequestDecisionItem(
                            TenantId: tenant.Id,
                            ReservationId: reservation.Id,
                            Outcome: ReviewSweepOutcomes.ExistingRequest,
                            SkipReason: skipReason,
                            ResolvedLocale: existingSameSkip.Locale,
                            ReviewRequestId: existingSameSkip.Id));
                        continue;
                    }

                    Guid? persistedSkipId = null;
                    if (!effectiveOptions.DryRun)
                    {
                        var skipRow = new ReviewRequest
                        {
                            Id = Guid.NewGuid(),
                            TenantId = tenant.Id,
                            SubjectType = ReviewSubjectTypes.Venue,
                            SubjectId = tenant.Id,
                            ReservationId = reservation.Id,
                            CustomerEmailSnapshot = normalizedEmail,
                            CustomerEmailHash = emailHash,
                            Locale = resolvedLocale,
                            TokenHash = null,
                            ReminderTokenHash = null,
                            OptOutTokenHash = null,
                            Status = ReviewRequestStatuses.Skipped,
                            SkipReason = skipReason,
                            IsManualSend = false,
                            CreatedAtUtc = nowUtc,
                            UpdatedAtUtc = nowUtc
                        };

                        await using var writeDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                        writeDb.ReviewRequests.Add(skipRow);
                        await writeDb.SaveChangesAsync(cancellationToken);
                        persistedSkipId = skipRow.Id;
                    }

                    skippedCount++;
                    decisions.Add(new ReviewRequestDecisionItem(
                        TenantId: tenant.Id,
                        ReservationId: reservation.Id,
                        Outcome: ReviewSweepOutcomes.Skipped,
                        SkipReason: skipReason,
                        ResolvedLocale: resolvedLocale,
                        ReviewRequestId: persistedSkipId));
                    continue;
                }

                var expiresAtUtc = ComputeEndOfLocalDayUtc(reservation.EventDate.AddDays(tokenExpiryDays), tz);
                if (expiresAtUtc <= nowUtc)
                {
                    continue;
                }

                if (effectiveOptions.DryRun)
                {
                    requestsCreated++;
                    decisions.Add(new ReviewRequestDecisionItem(
                        TenantId: tenant.Id,
                        ReservationId: reservation.Id,
                        Outcome: ReviewSweepOutcomes.Created,
                        SkipReason: null,
                        ResolvedLocale: resolvedLocale,
                        ReviewRequestId: null));
                    continue;
                }

                var newRequest = new ReviewRequest
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    SubjectType = ReviewSubjectTypes.Venue,
                    SubjectId = tenant.Id,
                    ReservationId = reservation.Id,
                    CustomerEmailSnapshot = normalizedEmail,
                    CustomerEmailHash = emailHash,
                    Locale = resolvedLocale,
                    // TokenHash and OptOutTokenHash are minted and hashed at dispatch time in Slice 122.
                    TokenHash = null,
                    ReminderTokenHash = null,
                    OptOutTokenHash = null,
                    Status = ReviewRequestStatuses.Created,
                    SkipReason = null,
                    IsManualSend = false,
                    ExpiresAtUtc = expiresAtUtc,
                    CreatedAtUtc = nowUtc,
                    UpdatedAtUtc = nowUtc
                };

                var auditEntry = new ReviewAuditEntry
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    ReviewRequestId = newRequest.Id,
                    ActorRole = "System",
                    Action = ReviewAuditActions.RequestCreated,
                    FromStatus = null,
                    ToStatus = ReviewRequestStatuses.Created,
                    Summary = $"Scheduled post-event review request for booking on {reservation.EventDate:yyyy-MM-dd}.",
                    MetadataJson = "{}",
                    CreatedAtUtc = nowUtc
                };

                try
                {
                    await using var writeDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                    writeDb.ReviewRequests.Add(newRequest);
                    writeDb.ReviewAuditEntries.Add(auditEntry);
                    await writeDb.SaveChangesAsync(cancellationToken);

                    requestsCreated++;
                    decisions.Add(new ReviewRequestDecisionItem(
                        TenantId: tenant.Id,
                        ReservationId: reservation.Id,
                        Outcome: ReviewSweepOutcomes.Created,
                        SkipReason: null,
                        ResolvedLocale: resolvedLocale,
                        ReviewRequestId: newRequest.Id));
                }
                catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
                {
                    LogConcurrentRequestSkipped(_logger, tenant.Id, reservation.Id);
                    existingRequestCount++;
                    decisions.Add(new ReviewRequestDecisionItem(
                        TenantId: tenant.Id,
                        ReservationId: reservation.Id,
                        Outcome: ReviewSweepOutcomes.ExistingRequest,
                        SkipReason: null,
                        ResolvedLocale: resolvedLocale,
                        ReviewRequestId: null));
                }
            }
        }

        return new ReviewRequestSweepResult(
            DryRun: effectiveOptions.DryRun,
            VenuesEvaluated: venuesEvaluated,
            VenuesEnabled: venuesEnabled,
            VenuesOutsideSendWindow: venuesOutsideSendWindow,
            ReservationsInspected: reservationsInspected,
            RequestsCreated: requestsCreated,
            SkippedCount: skippedCount,
            ExistingRequestCount: existingRequestCount,
            Decisions: decisions);
    }

    private static string? EvaluateSkipReason(
        EventReservation reservation,
        HashSet<Guid> reviewedReservationIds,
        Dictionary<Guid, List<Payment>> paymentsByReservation,
        bool hasValidEmail,
        string emailHash,
        HashSet<string> optOutEmailHashes)
    {
        if (reviewedReservationIds.Contains(reservation.Id))
        {
            return ReviewRequestSkipReasons.AlreadyReviewed;
        }

        if (string.Equals(reservation.Status, ReservationStatuses.Cancelled, StringComparison.Ordinal))
        {
            return ReviewRequestSkipReasons.BookingCancelled;
        }

        if (string.Equals(reservation.Status, ReservationStatuses.NoShow, StringComparison.Ordinal))
        {
            return ReviewRequestSkipReasons.BookingNoShow;
        }

        if (string.Equals(reservation.Status, ReservationStatuses.PendingDeposit, StringComparison.Ordinal)
            || !EligibleBookingStatuses.Contains(reservation.Status))
        {
            return ReviewRequestSkipReasons.BookingUnpaid;
        }

        if (paymentsByReservation.TryGetValue(reservation.Id, out var payments) && payments.Count > 0)
        {
            var hasRefunded = payments.Any(p => string.Equals(p.Status, PaymentStatuses.Refunded, StringComparison.Ordinal));
            var succeededCents = payments
                .Where(p => string.Equals(p.Status, PaymentStatuses.Succeeded, StringComparison.Ordinal))
                .Sum(p => (long)p.AmountCents);

            if (hasRefunded && succeededCents <= 0)
            {
                return ReviewRequestSkipReasons.FullyRefunded;
            }
        }

        if (!hasValidEmail)
        {
            return ReviewRequestSkipReasons.MissingEmail;
        }

        if (optOutEmailHashes.Contains(emailHash))
        {
            return ReviewRequestSkipReasons.OptedOut;
        }

        return null;
    }

    private static string ResolveCustomerLocale(string? bookingLocale, string defaultCulture)
    {
        if (!string.IsNullOrWhiteSpace(bookingLocale))
        {
            var trimmed = bookingLocale.Trim();
            return trimmed.Length <= 20 ? trimmed : trimmed[..20];
        }

        return string.IsNullOrWhiteSpace(defaultCulture)
            ? LocalizationDefaults.DefaultCultureCode
            : defaultCulture.Trim();
    }

    private static DateTimeOffset ComputeEndOfLocalDayUtc(DateOnly localDate, TimeZoneInfo tz)
    {
        var endOfDayLocal = localDate.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified);
        if (tz.IsInvalidTime(endOfDayLocal))
        {
            endOfDayLocal = endOfDayLocal.AddHours(1);
        }

        return new DateTimeOffset(endOfDayLocal, tz.GetUtcOffset(endOfDayLocal)).ToUniversalTime();
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        if (ex.InnerException is PostgresException pgEx
            && string.Equals(pgEx.SqlState, PostgresErrorCodes.UniqueViolation, StringComparison.Ordinal))
        {
            return true;
        }

        var message = ex.InnerException?.Message ?? ex.Message;
        return message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
               || message.Contains("duplicate key value violates unique constraint", StringComparison.OrdinalIgnoreCase);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Skipped duplicate live review request due to concurrent insert for tenant {TenantId}, reservation {ReservationId}.")]
    private static partial void LogConcurrentRequestSkipped(ILogger logger, Guid tenantId, Guid reservationId);
}
