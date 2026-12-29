using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Features.Tours;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Reviews;

public sealed partial class ReviewDispatchService : IReviewDispatchService
{
    private const int MaxRawTokenLength = 256;

    private static readonly HashSet<string> EligibleBookingStatuses = new(StringComparer.Ordinal)
    {
        ReservationStatuses.DateHeld,
        ReservationStatuses.Contracted,
        ReservationStatuses.Completed
    };

    private static readonly HashSet<string> LiveRequestStatuses = new(StringComparer.Ordinal)
    {
        ReviewRequestStatuses.Created,
        ReviewRequestStatuses.Sent,
        ReviewRequestStatuses.Reminded
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUser;
    private readonly IVenueMembershipService _membershipService;
    private readonly INotificationService _notificationService;
    private readonly IUiStringLocalizer _uiStringLocalizer;
    private readonly ReviewPolicyOptions _policyOptions;
    private readonly TenancyOptions _tenancyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReviewDispatchService> _logger;

    public ReviewDispatchService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUser,
        IVenueMembershipService membershipService,
        INotificationService notificationService,
        IUiStringLocalizer uiStringLocalizer,
        IOptions<ReviewPolicyOptions> policyOptions,
        IOptions<TenancyOptions> tenancyOptions,
        TimeProvider timeProvider,
        ILogger<ReviewDispatchService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(uiStringLocalizer);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(tenancyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _membershipService = membershipService;
        _notificationService = notificationService;
        _uiStringLocalizer = uiStringLocalizer;
        _policyOptions = policyOptions.Value;
        _tenancyOptions = tenancyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<ReviewDispatchSweepResult> DispatchPendingAndRemindersAsync(
        ReviewDispatchSweepOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveOptions = options ?? new ReviewDispatchSweepOptions();
        var nowUtc = _timeProvider.GetUtcNow();
        await _uiStringLocalizer.PreloadAsync(cancellationToken);

        await using var readDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        IQueryable<Tenant> tenantQuery = readDb.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(t => t.Domains)
            .Where(t => t.IsActive);

        if (effectiveOptions.TenantId.HasValue)
        {
            var filterId = effectiveOptions.TenantId.Value;
            tenantQuery = tenantQuery.Where(t => t.Id == filterId);
        }

        var tenants = await tenantQuery
            .OrderBy(t => t.Id)
            .ToListAsync(cancellationToken);

        if (tenants.Count == 0)
        {
            return new ReviewDispatchSweepResult(effectiveOptions.DryRun, 0, 0, 0, 0, 0);
        }

        var tenantIds = tenants.Select(t => t.Id).ToList();
        var settingsMap = await readDb.VenueReviewSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => tenantIds.Contains(s.TenantId))
            .ToDictionaryAsync(s => s.TenantId, cancellationToken);

        var sendWindowStart = Math.Clamp(_policyOptions.PreferredSendWindowStartHourLocal, 0, 23);
        var sendWindowEnd = Math.Clamp(_policyOptions.PreferredSendWindowEndHourLocal, 1, 24);

        var venuesEvaluated = 0;
        var initialSent = 0;
        var remindersSent = 0;
        var invalidated = 0;
        var failed = 0;

        foreach (var tenant in tenants)
        {
            venuesEvaluated++;

            if (!settingsMap.TryGetValue(tenant.Id, out var settings) || !settings.Enabled)
            {
                continue;
            }

            var tz = TourSlotEngine.ResolveTimeZone(tenant.TimeZoneId);
            var localNow = TimeZoneInfo.ConvertTime(nowUtc, tz);
            if (!effectiveOptions.IgnoreLocalSendWindow
                && (localNow.Hour < sendWindowStart || localNow.Hour >= sendWindowEnd))
            {
                continue;
            }

            var todayLocal = DateOnly.FromDateTime(localNow.DateTime);
            var baseHostUrl = SetupGoLivePublishingHelper
                .BuildVenueHostUrl(tenant, _tenancyOptions, preview: false)
                .TrimEnd('/');

            var candidateIds = await readDb.ReviewRequests
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(rr => rr.TenantId == tenant.Id
                             && (rr.Status == ReviewRequestStatuses.Created
                                 || (rr.Status == ReviewRequestStatuses.Sent
                                     && settings.ReminderEnabled
                                     && rr.ReminderSentAtUtc == null)))
                .OrderBy(rr => rr.Id)
                .Select(rr => rr.Id)
                .ToListAsync(cancellationToken);

            if (candidateIds.Count == 0)
            {
                continue;
            }

            var optOutHashes = (await readDb.ReviewOptOuts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(o => o.TenantId == tenant.Id)
                .Select(o => o.EmailHash)
                .ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var requestId in candidateIds)
            {
                await using var workDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var req = await workDb.ReviewRequests
                    .IgnoreQueryFilters()
                    .Include(rr => rr.Reservation)
                        .ThenInclude(r => r!.Lead)
                    .FirstOrDefaultAsync(rr => rr.Id == requestId && rr.TenantId == tenant.Id, cancellationToken);

                if (req is null)
                {
                    continue;
                }

                var isInitial = string.Equals(req.Status, ReviewRequestStatuses.Created, StringComparison.Ordinal);
                var isReminderCandidate = string.Equals(req.Status, ReviewRequestStatuses.Sent, StringComparison.Ordinal)
                    && settings.ReminderEnabled
                    && !req.ReminderSentAtUtc.HasValue;

                if (!isInitial && !isReminderCandidate)
                {
                    continue;
                }

                if (req.ExpiresAtUtc.HasValue && req.ExpiresAtUtc.Value <= nowUtc)
                {
                    if (!effectiveOptions.DryRun)
                    {
                        req.Status = ReviewRequestStatuses.Expired;
                        req.UpdatedAtUtc = nowUtc;
                        await workDb.SaveChangesAsync(cancellationToken);
                    }

                    invalidated++;
                    continue;
                }

                var alreadyReviewed = await workDb.Reviews
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(
                        r => r.TenantId == tenant.Id
                             && r.ReservationId == req.ReservationId
                             && r.Status != ReviewStatuses.Withdrawn,
                        cancellationToken);

                if (alreadyReviewed)
                {
                    if (!effectiveOptions.DryRun)
                    {
                        req.Status = ReviewRequestStatuses.Submitted;
                        req.SubmittedAtUtc ??= nowUtc;
                        req.UpdatedAtUtc = nowUtc;
                        await workDb.SaveChangesAsync(cancellationToken);
                    }

                    invalidated++;
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(req.CustomerEmailHash) && optOutHashes.Contains(req.CustomerEmailHash))
                {
                    if (!effectiveOptions.DryRun)
                    {
                        req.Status = ReviewRequestStatuses.OptedOut;
                        req.RevokedAtUtc = nowUtc;
                        req.UpdatedAtUtc = nowUtc;
                        await workDb.SaveChangesAsync(cancellationToken);
                    }

                    invalidated++;
                    continue;
                }

                var reservation = req.Reservation;
                if (reservation is null || !await IsBookingCurrentlyEligibleAsync(workDb, tenant.Id, reservation, cancellationToken))
                {
                    if (!effectiveOptions.DryRun)
                    {
                        req.Status = ReviewRequestStatuses.Revoked;
                        req.RevokedAtUtc = nowUtc;
                        req.UpdatedAtUtc = nowUtc;
                        await workDb.SaveChangesAsync(cancellationToken);
                    }

                    invalidated++;
                    continue;
                }

                if (!ReviewTokenUtility.IsValidEmail(req.CustomerEmailSnapshot))
                {
                    if (!effectiveOptions.DryRun)
                    {
                        req.Status = ReviewRequestStatuses.Revoked;
                        req.RevokedAtUtc = nowUtc;
                        req.FailureReason = "Customer email is invalid.";
                        req.UpdatedAtUtc = nowUtc;
                        await workDb.SaveChangesAsync(cancellationToken);
                    }

                    invalidated++;
                    continue;
                }

                if (isReminderCandidate)
                {
                    var reminderDelayDays = Math.Max(settings.ReminderDelayDays, settings.RequestDelayDays + 1);
                    if (todayLocal < reservation.EventDate.AddDays(reminderDelayDays))
                    {
                        continue;
                    }
                }

                if (effectiveOptions.DryRun)
                {
                    if (isInitial)
                    {
                        initialSent++;
                    }
                    else
                    {
                        remindersSent++;
                    }

                    continue;
                }

                var sentOk = await SendAndPersistRequestEmailAsync(
                    workDb,
                    tenant,
                    reservation,
                    req,
                    baseHostUrl,
                    isReminder: !isInitial,
                    actorUserId: null,
                    actorRole: "System",
                    nowUtc,
                    cancellationToken);

                if (sentOk)
                {
                    if (isInitial)
                    {
                        initialSent++;
                    }
                    else
                    {
                        remindersSent++;
                    }
                }
                else
                {
                    failed++;
                }
            }
        }

        return new ReviewDispatchSweepResult(
            DryRun: effectiveOptions.DryRun,
            VenuesEvaluated: venuesEvaluated,
            InitialEmailsSent: initialSent,
            ReminderEmailsSent: remindersSent,
            RequestsInvalidated: invalidated,
            FailedDeliveries: failed);
    }

    public async Task<ReviewResult<ReviewOptOutResponse>> OptOutByTokenAsync(
        string rawOptOutToken,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || _tenantContext.IsPlatformRoot || !_tenantContext.TenantId.HasValue)
        {
            return ReviewResult.Ok(new ReviewOptOutResponse(
                ReviewOptOutStates.Invalid,
                string.Empty,
                LocalizationDefaults.DefaultCultureCode));
        }

        var tenantId = _tenantContext.TenantId.Value;
        var venueName = string.IsNullOrWhiteSpace(_tenantContext.Name) ? "This Venue" : _tenantContext.Name.Trim();

        if (string.IsNullOrWhiteSpace(rawOptOutToken))
        {
            return ReviewResult.Ok(new ReviewOptOutResponse(
                ReviewOptOutStates.Invalid,
                venueName,
                LocalizationDefaults.DefaultCultureCode));
        }

        var trimmed = rawOptOutToken.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxRawTokenLength)
        {
            return ReviewResult.Ok(new ReviewOptOutResponse(
                ReviewOptOutStates.Invalid,
                venueName,
                LocalizationDefaults.DefaultCultureCode));
        }

        var optOutHash = ReviewTokenUtility.HashToken(trimmed);
        var nowUtc = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        // Intentionally does NOT require ExpiresAtUtc > nowUtc: opt-out links work without login
        // even after the review submission link has expired.
        var reviewRequest = await dbContext.ReviewRequests
            .FirstOrDefaultAsync(
                rr => rr.TenantId == tenantId && rr.OptOutTokenHash == optOutHash,
                cancellationToken);

        if (reviewRequest is null || string.IsNullOrWhiteSpace(reviewRequest.CustomerEmailHash))
        {
            return ReviewResult.Ok(new ReviewOptOutResponse(
                ReviewOptOutStates.Invalid,
                venueName,
                LocalizationDefaults.DefaultCultureCode));
        }

        var locale = NormalizeLocale(reviewRequest.Locale);
        var emailHash = reviewRequest.CustomerEmailHash;
        var priorRequestStatus = reviewRequest.Status;

        var existingOptOut = await dbContext.ReviewOptOuts
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.TenantId == tenantId && o.EmailHash == emailHash, cancellationToken);

        var liveRequests = await dbContext.ReviewRequests
            .Where(rr => rr.TenantId == tenantId
                         && rr.CustomerEmailHash == emailHash
                         && LiveRequestStatuses.Contains(rr.Status))
            .ToListAsync(cancellationToken);

        foreach (var live in liveRequests)
        {
            live.Status = ReviewRequestStatuses.OptedOut;
            live.RevokedAtUtc = nowUtc;
            live.UpdatedAtUtc = nowUtc;
        }

        if (existingOptOut is not null)
        {
            if (liveRequests.Count > 0)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            return ReviewResult.Ok(new ReviewOptOutResponse(
                ReviewOptOutStates.AlreadyOptedOut,
                venueName,
                locale));
        }

        var source = reviewRequest.ReminderSentAtUtc.HasValue
            ? ReviewOptOutSources.ReminderLink
            : ReviewOptOutSources.EmailLink;

        dbContext.ReviewOptOuts.Add(new ReviewOptOut
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EmailHash = emailHash,
            Source = source,
            OptedOutAtUtc = nowUtc
        });

        dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewRequestId = reviewRequest.Id,
            ActorUserId = null,
            ActorRole = "Customer",
            Action = ReviewAuditActions.OptOutRecorded,
            FromStatus = priorRequestStatus,
            ToStatus = ReviewRequestStatuses.OptedOut,
            Summary = $"Customer opted out of venue review requests via {source} ({liveRequests.Count} live request(s) deactivated).",
            MetadataJson = JsonSerializer.Serialize(new { source, deactivatedCount = liveRequests.Count }),
            CreatedAtUtc = nowUtc
        });

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            return ReviewResult.Ok(new ReviewOptOutResponse(
                ReviewOptOutStates.AlreadyOptedOut,
                venueName,
                locale));
        }

        return ReviewResult.Ok(new ReviewOptOutResponse(
            ReviewOptOutStates.OptedOut,
            venueName,
            locale));
    }

    public async Task<ReviewResult<IReadOnlyDictionary<Guid, BookingReviewStatusResponse>>> GetBookingReviewStatusesAsync(
        IReadOnlyList<Guid> reservationIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reservationIds);

        var auth = await AuthorizeVenueStaffAsync(requireWrite: false, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail<IReadOnlyDictionary<Guid, BookingReviewStatusResponse>>(auth.StatusCode, auth.ErrorMessage!);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var distinctIds = reservationIds.Distinct().ToList();
        if (distinctIds.Count == 0)
        {
            return ReviewResult.Ok<IReadOnlyDictionary<Guid, BookingReviewStatusResponse>>(
                new Dictionary<Guid, BookingReviewStatusResponse>());
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var settings = await dbContext.VenueReviewSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);
        var reviewsEnabled = settings?.Enabled ?? false;

        var reservations = await dbContext.EventReservations
            .AsNoTracking()
            .Include(r => r.Lead)
            .Where(r => r.TenantId == tenantId && distinctIds.Contains(r.Id))
            .ToListAsync(cancellationToken);

        var requests = await dbContext.ReviewRequests
            .AsNoTracking()
            .Where(rr => rr.TenantId == tenantId && distinctIds.Contains(rr.ReservationId))
            .ToListAsync(cancellationToken);

        var reviewedIds = (await dbContext.Reviews
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId
                        && r.ReservationId.HasValue
                        && distinctIds.Contains(r.ReservationId.Value)
                        && r.Status != ReviewStatuses.Withdrawn)
            .Select(r => r.ReservationId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var optOutHashes = (await dbContext.ReviewOptOuts
            .AsNoTracking()
            .Where(o => o.TenantId == tenantId)
            .Select(o => o.EmailHash)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var paymentsByRes = (await dbContext.Payments
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.ReservationId.HasValue && distinctIds.Contains(p.ReservationId.Value))
            .Select(p => new { ReservationId = p.ReservationId!.Value, p.Status, p.AmountCents })
            .ToListAsync(cancellationToken))
            .GroupBy(p => p.ReservationId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var requestsByRes = requests
            .GroupBy(rr => rr.ReservationId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(rr => rr.UpdatedAtUtc).First());

        var map = new Dictionary<Guid, BookingReviewStatusResponse>(reservations.Count);
        foreach (var res in reservations)
        {
            var rawEmail = res.Lead?.Email;
            var hasValidEmail = ReviewTokenUtility.IsValidEmail(rawEmail);
            var emailHash = hasValidEmail ? ReviewTokenUtility.HashEmail(rawEmail!) : string.Empty;
            var isOptedOut = !string.IsNullOrWhiteSpace(emailHash) && optOutHashes.Contains(emailHash);
            var hasReview = reviewedIds.Contains(res.Id);

            requestsByRes.TryGetValue(res.Id, out var latestReq);

            var status = hasReview
                ? ReviewRequestStatuses.Submitted
                : isOptedOut
                    ? ReviewRequestStatuses.OptedOut
                    : latestReq?.Status ?? "NotSent";

            var isFullyRefunded = false;
            if (paymentsByRes.TryGetValue(res.Id, out var payList) && payList.Count > 0)
            {
                var hasRefunded = payList.Any(p => string.Equals(p.Status, PaymentStatuses.Refunded, StringComparison.Ordinal));
                var succeeded = payList
                    .Where(p => string.Equals(p.Status, PaymentStatuses.Succeeded, StringComparison.Ordinal))
                    .Sum(p => (long)p.AmountCents);
                isFullyRefunded = hasRefunded && succeeded <= 0;
            }

            var bookingEligible = EligibleBookingStatuses.Contains(res.Status) && !isFullyRefunded && hasValidEmail;
            var canManualSend = reviewsEnabled && bookingEligible && !isOptedOut && !hasReview;
            var isResend = latestReq is not null
                && (latestReq.SentAtUtc.HasValue
                    || string.Equals(latestReq.Status, ReviewRequestStatuses.Sent, StringComparison.Ordinal)
                    || string.Equals(latestReq.Status, ReviewRequestStatuses.Reminded, StringComparison.Ordinal)
                    || string.Equals(latestReq.Status, ReviewRequestStatuses.Expired, StringComparison.Ordinal)
                    || string.Equals(latestReq.Status, ReviewRequestStatuses.Revoked, StringComparison.Ordinal));

            map[res.Id] = new BookingReviewStatusResponse(
                ReservationId: res.Id,
                Status: status,
                IsOptedOut: isOptedOut,
                ReviewsEnabled: reviewsEnabled,
                CanManualSend: canManualSend,
                IsResend: isResend,
                SentAtUtc: latestReq?.SentAtUtc,
                ReminderSentAtUtc: latestReq?.ReminderSentAtUtc,
                SubmittedAtUtc: latestReq?.SubmittedAtUtc);
        }

        return ReviewResult.Ok<IReadOnlyDictionary<Guid, BookingReviewStatusResponse>>(map);
    }

    public async Task<ReviewResult<ManualSendReviewResponse>> ManualSendOrResendAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueStaffAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail<ManualSendReviewResponse>(auth.StatusCode, auth.ErrorMessage!);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var nowUtc = _timeProvider.GetUtcNow();
        await _uiStringLocalizer.PreloadAsync(cancellationToken);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

        if (tenant is null)
        {
            return ReviewResult.Fail<ManualSendReviewResponse>(StatusCodes.Status404NotFound, "Active venue not found.");
        }

        var settings = await dbContext.VenueReviewSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);

        if (settings is null || !settings.Enabled)
        {
            return ReviewResult.Fail<ManualSendReviewResponse>(
                StatusCodes.Status400BadRequest,
                "Post-event reviews are currently disabled for this venue.");
        }

        var reservation = await dbContext.EventReservations
            .Include(r => r.Lead)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == reservationId, cancellationToken);

        if (reservation is null)
        {
            return ReviewResult.Fail<ManualSendReviewResponse>(
                StatusCodes.Status404NotFound,
                "Reservation not found for this venue.");
        }

        if (!await IsBookingCurrentlyEligibleAsync(dbContext, tenantId, reservation, cancellationToken))
        {
            return ReviewResult.Fail<ManualSendReviewResponse>(
                StatusCodes.Status400BadRequest,
                "This booking is not eligible for a review request (cancelled, no-show, unpaid, or fully refunded).");
        }

        var rawEmail = reservation.Lead?.Email;
        if (!ReviewTokenUtility.IsValidEmail(rawEmail))
        {
            return ReviewResult.Fail<ManualSendReviewResponse>(
                StatusCodes.Status400BadRequest,
                "This booking does not have a valid customer email address.");
        }

        var normalizedEmail = ReviewTokenUtility.NormalizeEmail(rawEmail);
        var emailHash = ReviewTokenUtility.HashEmail(normalizedEmail);

        var isOptedOut = await dbContext.ReviewOptOuts
            .AsNoTracking()
            .AnyAsync(o => o.TenantId == tenantId && o.EmailHash == emailHash, cancellationToken);

        if (isOptedOut)
        {
            return ReviewResult.Fail<ManualSendReviewResponse>(
                StatusCodes.Status409Conflict,
                "Customer has opted out of review requests for this venue.");
        }

        var alreadyReviewed = await dbContext.Reviews
            .AsNoTracking()
            .AnyAsync(
                r => r.TenantId == tenantId
                     && r.ReservationId == reservationId
                     && r.Status != ReviewStatuses.Withdrawn,
                cancellationToken);

        if (alreadyReviewed)
        {
            return ReviewResult.Fail<ManualSendReviewResponse>(
                StatusCodes.Status409Conflict,
                "A review has already been submitted for this booking.");
        }

        var baseHostUrl = SetupGoLivePublishingHelper
            .BuildVenueHostUrl(tenant, _tenancyOptions, preview: false)
            .TrimEnd('/');

        var tokenExpiryDays = Math.Clamp(
            settings.TokenExpiryDays,
            _policyOptions.MinTokenExpiryDays,
            _policyOptions.MaxTokenExpiryDays);
        var tz = TourSlotEngine.ResolveTimeZone(tenant.TimeZoneId);
        var eventBasedExpiry = ComputeEndOfLocalDayUtc(reservation.EventDate.AddDays(tokenExpiryDays), tz);
        var manualMinExpiry = nowUtc.AddDays(tokenExpiryDays);
        var effectiveExpiry = eventBasedExpiry > manualMinExpiry ? eventBasedExpiry : manualMinExpiry;

        var liveRequest = await dbContext.ReviewRequests
            .FirstOrDefaultAsync(
                rr => rr.TenantId == tenantId
                      && rr.ReservationId == reservationId
                      && LiveRequestStatuses.Contains(rr.Status),
                cancellationToken);

        var isReminder = false;
        ReviewRequest targetRequest;

        if (liveRequest is not null && string.Equals(liveRequest.Status, ReviewRequestStatuses.Created, StringComparison.Ordinal))
        {
            liveRequest.IsManualSend = true;
            liveRequest.ExpiresAtUtc = effectiveExpiry;
            liveRequest.UpdatedAtUtc = nowUtc;
            targetRequest = liveRequest;
        }
        else if (liveRequest is not null
                 && string.Equals(liveRequest.Status, ReviewRequestStatuses.Sent, StringComparison.Ordinal)
                 && (!liveRequest.ExpiresAtUtc.HasValue || liveRequest.ExpiresAtUtc.Value > nowUtc))
        {
            // Keep existing TokenHash valid and issue a fresh ReminderTokenHash.
            isReminder = true;
            liveRequest.IsManualSend = true;
            liveRequest.UpdatedAtUtc = nowUtc;
            targetRequest = liveRequest;
        }
        else
        {
            if (liveRequest is not null)
            {
                var priorStatus = liveRequest.Status;
                liveRequest.Status = ReviewRequestStatuses.Revoked;
                liveRequest.RevokedAtUtc = nowUtc;
                liveRequest.UpdatedAtUtc = nowUtc;
                dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ReviewRequestId = liveRequest.Id,
                    ActorUserId = _currentUser.UserId,
                    ActorRole = auth.ActorRole!,
                    Action = ReviewAuditActions.RequestRevoked,
                    FromStatus = priorStatus,
                    ToStatus = ReviewRequestStatuses.Revoked,
                    Summary = "Revoked previous review request prior to manual resend.",
                    MetadataJson = "{}",
                    CreatedAtUtc = nowUtc
                });
                // Persist revocation before inserting the replacement live request to satisfy the filtered unique index.
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            targetRequest = new ReviewRequest
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                ReservationId = reservationId,
                CustomerEmailSnapshot = normalizedEmail,
                CustomerEmailHash = emailHash,
                Locale = NormalizeLocale(reservation.BookingLocale),
                Status = ReviewRequestStatuses.Created,
                IsManualSend = true,
                ExpiresAtUtc = effectiveExpiry,
                CreatedByUserId = _currentUser.UserId,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };
            dbContext.ReviewRequests.Add(targetRequest);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var sentOk = await SendAndPersistRequestEmailAsync(
            dbContext,
            tenant,
            reservation,
            targetRequest,
            baseHostUrl,
            isReminder,
            actorUserId: _currentUser.UserId,
            actorRole: auth.ActorRole!,
            nowUtc,
            cancellationToken);

        if (!sentOk)
        {
            return ReviewResult.Fail<ManualSendReviewResponse>(
                StatusCodes.Status502BadGateway,
                targetRequest.FailureReason ?? "Failed to dispatch review email.");
        }

        return ReviewResult.Ok(new ManualSendReviewResponse(
            ReviewRequestId: targetRequest.Id,
            ReservationId: reservationId,
            Status: targetRequest.Status,
            IsReminder: isReminder,
            SentAtUtc: nowUtc));
    }

    private async Task<bool> SendAndPersistRequestEmailAsync(
        AppDbContext dbContext,
        Tenant tenant,
        EventReservation reservation,
        ReviewRequest reviewRequest,
        string baseHostUrl,
        bool isReminder,
        Guid? actorUserId,
        string actorRole,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var rawReviewToken = ReviewTokenUtility.GenerateSecureToken();
        var rawOptOutToken = ReviewTokenUtility.GenerateSecureToken();
        var reviewTokenHash = ReviewTokenUtility.HashToken(rawReviewToken);
        var optOutTokenHash = ReviewTokenUtility.HashToken(rawOptOutToken);

        var locale = NormalizeLocale(reviewRequest.Locale);
        var direction = LocalizationDirectionHelper.GetDirection(locale);
        var reviewUrl = $"{baseHostUrl}/reviews/submit/{rawReviewToken}";
        var optOutUrl = $"{baseHostUrl}/reviews/opt-out/{rawOptOutToken}";

        var guestName = ResolveGreetingName(reservation.Lead?.FullName);
        var formattedEventDate = FormatDateForLocale(reservation.EventDate, locale);
        var formattedExpiryDate = reviewRequest.ExpiresAtUtc.HasValue
            ? FormatDateForLocale(DateOnly.FromDateTime(reviewRequest.ExpiresAtUtc.Value.UtcDateTime), locale)
            : string.Empty;

        var subject = FormatLocalized(
            isReminder ? UiStringKeys.ReviewEmailReminderSubjectFormat : UiStringKeys.ReviewEmailRequestSubjectFormat,
            locale,
            tenant.Name);
        var heading = FormatLocalized(
            isReminder ? UiStringKeys.ReviewEmailReminderHeadingFormat : UiStringKeys.ReviewEmailRequestHeadingFormat,
            locale,
            tenant.Name);
        var greeting = FormatLocalized(UiStringKeys.ReviewEmailGreetingFormat, locale, guestName);
        var bodyText = FormatLocalized(
            isReminder ? UiStringKeys.ReviewEmailReminderBodyFormat : UiStringKeys.ReviewEmailRequestBodyFormat,
            locale,
            tenant.Name,
            formattedEventDate);
        var packageLine = string.IsNullOrWhiteSpace(reservation.PackageName)
            ? string.Empty
            : FormatLocalized(UiStringKeys.ReviewEmailPackageLineFormat, locale, reservation.PackageName.Trim());
        var ctaLabel = _uiStringLocalizer.Get(UiStringKeys.ReviewEmailCtaLabel, locale);
        var expiryNote = string.IsNullOrWhiteSpace(formattedExpiryDate)
            ? string.Empty
            : FormatLocalized(UiStringKeys.ReviewEmailExpiryNoteFormat, locale, formattedExpiryDate);
        var reminderFooter = isReminder
            ? _uiStringLocalizer.Get(UiStringKeys.ReviewEmailReminderFooterNote, locale)
            : string.Empty;
        var optOutIntro = _uiStringLocalizer.Get(UiStringKeys.ReviewEmailOptOutIntro, locale);
        var optOutLinkLabel = _uiStringLocalizer.Get(UiStringKeys.ReviewEmailOptOutLinkLabel, locale);

        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Locale"] = locale,
            ["Direction"] = direction,
            ["Subject"] = subject,
            ["Heading"] = heading,
            ["Greeting"] = greeting,
            ["BodyText"] = bodyText,
            ["PackageLine"] = packageLine,
            ["CtaLabel"] = ctaLabel,
            ["ReviewUrl"] = reviewUrl,
            ["ExpiryNote"] = expiryNote,
            ["ReminderFooterNote"] = reminderFooter,
            ["OptOutIntro"] = optOutIntro,
            ["OptOutLinkLabel"] = optOutLinkLabel,
            ["OptOutUrl"] = optOutUrl
        };

        var templateType = isReminder
            ? NotificationTemplates.ReviewReminder
            : NotificationTemplates.ReviewRequest;

        var dispatch = await _notificationService.SendTemplatedEmailForTenantAsync(
            tenant.Id,
            new SendTemplatedEmailRequest(
                ToEmail: reviewRequest.CustomerEmailSnapshot,
                TemplateType: templateType,
                Tokens: tokens,
                ToName: reservation.Lead?.FullName),
            cancellationToken);

        var delivered = dispatch.Succeeded
            && dispatch.Value is not null
            && string.Equals(dispatch.Value.Status, "Sent", StringComparison.Ordinal);

        if (!delivered)
        {
            var err = dispatch.ErrorMessage ?? dispatch.Value?.ErrorMessage ?? "Email delivery failed.";
            reviewRequest.FailureReason = err.Length <= 500 ? err : err[..500];
            reviewRequest.UpdatedAtUtc = nowUtc;
            await dbContext.SaveChangesAsync(cancellationToken);
            LogDispatchFailed(_logger, tenant.Id, reviewRequest.Id, err);
            return false;
        }

        var previousStatus = reviewRequest.Status;
        if (isReminder)
        {
            // Preserve TokenHash from the T+2 email so BOTH T+2 and T+7 links stay valid until submit/revoke/opt-out/expiry.
            reviewRequest.ReminderTokenHash = reviewTokenHash;
            reviewRequest.OptOutTokenHash = optOutTokenHash;
            reviewRequest.Status = ReviewRequestStatuses.Reminded;
            reviewRequest.ReminderSentAtUtc = nowUtc;
        }
        else
        {
            reviewRequest.TokenHash = reviewTokenHash;
            reviewRequest.OptOutTokenHash = optOutTokenHash;
            reviewRequest.Status = ReviewRequestStatuses.Sent;
            reviewRequest.SentAtUtc = nowUtc;
        }

        reviewRequest.FailureReason = null;
        reviewRequest.UpdatedAtUtc = nowUtc;

        dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            ReviewRequestId = reviewRequest.Id,
            ActorUserId = actorUserId,
            ActorRole = actorRole,
            Action = isReminder ? ReviewAuditActions.RequestReminded : ReviewAuditActions.RequestSent,
            FromStatus = previousStatus,
            ToStatus = reviewRequest.Status,
            Summary = isReminder
                ? $"Sent localized review reminder ({locale}) for booking on {reservation.EventDate:yyyy-MM-dd}."
                : $"Sent localized review request ({locale}) for booking on {reservation.EventDate:yyyy-MM-dd}.",
            MetadataJson = JsonSerializer.Serialize(new
            {
                locale,
                isReminder,
                isManualSend = reviewRequest.IsManualSend,
                notificationLogId = dispatch.Value!.LogId
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<(bool Succeeded, int StatusCode, string? ErrorMessage, string? ActorRole)> AuthorizeVenueStaffAsync(
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.UserId.HasValue)
        {
            return (false, StatusCodes.Status401Unauthorized, "Authentication is required.", null);
        }

        if (!_tenantContext.TenantId.HasValue)
        {
            return (false, StatusCodes.Status400BadRequest, "An active venue context is required.", null);
        }

        if (_currentUser.IsInRole(AppRoles.Vendor) || _currentUser.IsInRole(AppRoles.VenueCustomer))
        {
            return (false, StatusCodes.Status403Forbidden, "You do not have permission to manage review requests.", null);
        }

        if (_currentUser.IsAdministrator)
        {
            return (true, StatusCodes.Status200OK, null, AppRoles.Administrator);
        }

        var membership = await _membershipService.GetMembershipAsync(
            _currentUser.UserId.Value,
            _tenantContext.TenantId.Value,
            cancellationToken);

        if (membership is null || !membership.IsActive || !VenueMembershipRoles.CanRead(membership.Role))
        {
            return (false, StatusCodes.Status403Forbidden, "You do not have access to this venue.", null);
        }

        if (requireWrite && !VenueMembershipRoles.MeetsMinimum(membership.Role, VenueMembershipRoles.Manager))
        {
            return (false, StatusCodes.Status403Forbidden, "Manager or Owner role is required to send review links.", null);
        }

        return (true, StatusCodes.Status200OK, null, membership.Role);
    }

    private static async Task<bool> IsBookingCurrentlyEligibleAsync(
        AppDbContext dbContext,
        Guid tenantId,
        EventReservation reservation,
        CancellationToken cancellationToken)
    {
        if (!EligibleBookingStatuses.Contains(reservation.Status))
        {
            return false;
        }

        var payments = await dbContext.Payments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.ReservationId == reservation.Id)
            .Select(p => new { p.Status, p.AmountCents })
            .ToListAsync(cancellationToken);

        if (payments.Count > 0)
        {
            var hasRefunded = payments.Any(p => string.Equals(p.Status, PaymentStatuses.Refunded, StringComparison.Ordinal));
            var succeededCents = payments
                .Where(p => string.Equals(p.Status, PaymentStatuses.Succeeded, StringComparison.Ordinal))
                .Sum(p => (long)p.AmountCents);

            if (hasRefunded && succeededCents <= 0)
            {
                return false;
            }
        }

        return true;
    }

    private string FormatLocalized(string key, string locale, params object[] args)
    {
        var template = _uiStringLocalizer.Get(key, locale);
        if (args.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(TryGetCulture(locale), template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    private static string FormatDateForLocale(DateOnly date, string locale) =>
        date.ToString("MMMM d, yyyy", TryGetCulture(locale));

    private static CultureInfo TryGetCulture(string locale)
    {
        try
        {
            return CultureInfo.GetCultureInfo(locale);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    private static string ResolveGreetingName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "Guest";
        }

        var first = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(first) ? "Guest" : first;
    }

    private static string NormalizeLocale(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
        {
            return LocalizationDefaults.DefaultCultureCode;
        }

        var trimmed = locale.Trim();
        return trimmed.Length <= 20 ? trimmed : trimmed[..20];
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to deliver review email for tenant {TenantId}, request {RequestId}: {ErrorMessage}")]
    private static partial void LogDispatchFailed(ILogger logger, Guid tenantId, Guid requestId, string errorMessage);
}
