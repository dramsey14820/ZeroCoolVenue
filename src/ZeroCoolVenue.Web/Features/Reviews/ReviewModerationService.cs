using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Reviews;

/// <summary>
/// Moderation queue & audit service for venue reviews.
/// Enforces the honesty guardrail: ZERO edit methods exist for rating, review text, author display name, or photos.
/// </summary>
public sealed class ReviewModerationService : IReviewModerationService
{
    private const int MaxNoteLength = 1000;
    private const int MaxAuthorNameLength = 150;
    private const int MaxLocaleLength = 20;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUser;
    private readonly IVenueMembershipService _membershipService;
    private readonly TimeProvider _timeProvider;
    private readonly IReviewPhotoStorageService? _photoStorageService;
    private readonly ReviewPolicyOptions _policyOptions;

    public ReviewModerationService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUser,
        IVenueMembershipService membershipService,
        TimeProvider timeProvider,
        IReviewPhotoStorageService? photoStorageService = null,
        IOptions<ReviewPolicyOptions>? policyOptions = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _membershipService = membershipService;
        _timeProvider = timeProvider;
        _photoStorageService = photoStorageService;
        _policyOptions = policyOptions?.Value ?? new ReviewPolicyOptions();
    }

    public async Task<ReviewResult<ReviewModerationQueueResponse>> GetModerationQueueAsync(
        ReviewModerationFilterRequest? filter = null,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeAsync(requireWrite: false, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail<ReviewModerationQueueResponse>(auth.StatusCode, auth.ErrorMessage!);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var effectiveFilter = filter ?? new ReviewModerationFilterRequest();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var allReviews = await dbContext.Reviews
            .AsNoTracking()
            .Include(r => r.Photos)
            .Where(r => r.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        var totalRequestsSent = await dbContext.ReviewRequests
            .AsNoTracking()
            .CountAsync(rr => rr.TenantId == tenantId && rr.SentAtUtc != null, cancellationToken);

        var stats = BuildHeaderStats(allReviews, totalRequestsSent);

        IEnumerable<Review> filtered = allReviews;
        if (!string.IsNullOrWhiteSpace(effectiveFilter.Status)
            && !string.Equals(effectiveFilter.Status.Trim(), "All", StringComparison.OrdinalIgnoreCase))
        {
            var targetStatus = effectiveFilter.Status.Trim();
            filtered = filtered.Where(r => string.Equals(r.Status, targetStatus, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(effectiveFilter.Source)
            && !string.Equals(effectiveFilter.Source.Trim(), "All", StringComparison.OrdinalIgnoreCase))
        {
            var targetSource = effectiveFilter.Source.Trim();
            filtered = filtered.Where(r => string.Equals(r.Source, targetSource, StringComparison.OrdinalIgnoreCase));
        }

        if (effectiveFilter.SpamOnly)
        {
            filtered = filtered.Where(r => r.IsSpamFlagged);
        }

        // Pending first, then newest submitted first.
        var items = filtered
            .OrderBy(r => GetQueuePriority(r.Status))
            .ThenByDescending(r => r.SubmittedAtUtc)
            .Select(MapItem)
            .ToList();

        var recentAudits = (await dbContext.ReviewAuditEntries
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId)
            .ToListAsync(cancellationToken))
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(50)
            .Select(MapAudit)
            .ToList();

        return ReviewResult.Ok(new ReviewModerationQueueResponse(
            Stats: stats,
            Items: items,
            RecentAuditEntries: recentAudits,
            CanModerate: auth.CanModerate));
    }

    public async Task<ReviewResult<ModerationReviewItemDto>> AddManualTestimonialAsync(
        CreateManualTestimonialRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (!request.PermissionAttested)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status400BadRequest,
                "Explicit customer permission attestation is required before recording a manual testimonial.");
        }

        if (!ManualTestimonialSources.IsValid(request.ManualSourceLabel))
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status400BadRequest,
                "A valid testimonial source is required (Email, InPerson, Google, Facebook, or Other).");
        }

        var trimmedText = request.ReviewText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedText))
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status400BadRequest,
                "Testimonial text is required.");
        }

        var maxTextLength = Math.Max(100, _policyOptions.MaxReviewTextLength);
        if (trimmedText.Length > maxTextLength)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status400BadRequest,
                $"Testimonial text cannot exceed {maxTextLength} characters.");
        }

        var trimmedAuthor = request.AuthorDisplayName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedAuthor))
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status400BadRequest,
                "Author display name is required.");
        }

        if (trimmedAuthor.Length > MaxAuthorNameLength)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status400BadRequest,
                $"Author display name cannot exceed {MaxAuthorNameLength} characters.");
        }

        if (request.Rating.HasValue && request.Rating.Value is < 1 or > 5)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status400BadRequest,
                "Optional star rating must be between 1 and 5.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var submittedAtUtc = nowUtc;
        if (request.DateReceived.HasValue)
        {
            var latestAllowedDate = DateOnly.FromDateTime(nowUtc.UtcDateTime).AddDays(1);
            if (request.DateReceived.Value > latestAllowedDate)
            {
                return ReviewResult.Fail<ModerationReviewItemDto>(
                    StatusCodes.Status400BadRequest,
                    "Date received cannot be in the future.");
            }

            submittedAtUtc = new DateTimeOffset(
                request.DateReceived.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                TimeSpan.Zero);
        }

        var trimmedSource = request.ManualSourceLabel.Trim();
        var normalizedLocale = NormalizeOptional(request.AuthorLocale, MaxLocaleLength)
            ?? LocalizationDefaults.DefaultCultureCode;
        var tenantId = _tenantContext.TenantId!.Value;
        var status = request.PublishImmediately ? ReviewStatuses.Approved : ReviewStatuses.Pending;

        var review = new Review
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SubjectType = ReviewSubjectTypes.Venue,
            SubjectId = tenantId,
            ReservationId = null,
            ReviewRequestId = null,
            Source = ReviewSources.Manual,
            ManualSourceLabel = trimmedSource,
            ManualPermissionAttested = true,
            Rating = request.Rating,
            ReviewText = trimmedText,
            AuthorDisplayName = trimmedAuthor,
            AuthorDisplayMode = ReviewDisplayNameModes.FullName,
            AuthorLocale = normalizedLocale,
            EventDate = null,
            PackageNameSnapshot = null,
            SpaceLabelSnapshot = null,
            Status = status,
            IsFeatured = false,
            IsSpamFlagged = false,
            SpamSignalSummary = null,
            ConsentedAtUtc = nowUtc,
            SubmittedAtUtc = submittedAtUtc,
            ModeratedByUserId = request.PublishImmediately ? _currentUser.UserId : null,
            ModeratedAtUtc = request.PublishImmediately ? nowUtc : null,
            CreatedByUserId = _currentUser.UserId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        dbContext.Reviews.Add(review);
        dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewId = review.Id,
            ReviewRequestId = null,
            ActorUserId = _currentUser.UserId,
            ActorRole = auth.ActorRole!,
            Action = ReviewAuditActions.ManualTestimonialAdded,
            FromStatus = null,
            ToStatus = status,
            Summary = $"Recorded manual testimonial from {trimmedSource} (permission attested; excluded from verified aggregate).",
            MetadataJson = JsonSerializer.Serialize(new
            {
                source = ReviewSources.Manual,
                manualSourceLabel = trimmedSource,
                rating = request.Rating,
                permissionAttested = true,
                dateReceived = request.DateReceived?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                publishImmediately = request.PublishImmediately
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return ReviewResult.Ok(MapItem(review));
    }

    public async Task<ReviewResult<ModerationReviewItemDto>> ApproveReviewAsync(
        Guid reviewId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var nowUtc = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var review = await dbContext.Reviews
            .Include(r => r.Photos)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == reviewId, cancellationToken);

        if (review is null)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(StatusCodes.Status404NotFound, "Review not found.");
        }

        if (string.Equals(review.Status, ReviewStatuses.Withdrawn, StringComparison.Ordinal))
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status409Conflict,
                "Withdrawn reviews cannot be approved.");
        }

        if (string.Equals(review.Status, ReviewStatuses.Approved, StringComparison.Ordinal))
        {
            return ReviewResult.Ok(MapItem(review));
        }

        var previousStatus = review.Status;
        review.Status = ReviewStatuses.Approved;
        review.InternalRejectionReason = null;
        review.InternalRejectionNote = null;
        review.ModeratedByUserId = _currentUser.UserId;
        review.ModeratedAtUtc = nowUtc;
        review.UpdatedAtUtc = nowUtc;

        dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewId = review.Id,
            ReviewRequestId = review.ReviewRequestId,
            ActorUserId = _currentUser.UserId,
            ActorRole = auth.ActorRole!,
            Action = ReviewAuditActions.ReviewApproved,
            FromStatus = previousStatus,
            ToStatus = ReviewStatuses.Approved,
            Summary = $"Approved {review.Source} review ({review.Rating?.ToString(CultureInfo.InvariantCulture) ?? "unrated"}★).",
            MetadataJson = JsonSerializer.Serialize(new { review.Source, review.Rating, review.IsSpamFlagged }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return ReviewResult.Ok(MapItem(review));
    }

    public async Task<ReviewResult<ModerationReviewItemDto>> RejectReviewAsync(
        Guid reviewId,
        RejectReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (!ReviewRejectionReasons.IsValid(request.ReasonCode))
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status400BadRequest,
                "A valid internal rejection reason code is required (Spam, Abusive, ContainsPrivateInfo, NotAboutThisVenue, or Other).");
        }

        var trimmedReason = request.ReasonCode.Trim();
        var trimmedNote = NormalizeOptional(request.InternalNote, MaxNoteLength);
        var tenantId = _tenantContext.TenantId!.Value;
        var nowUtc = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var review = await dbContext.Reviews
            .Include(r => r.Photos)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == reviewId, cancellationToken);

        if (review is null)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(StatusCodes.Status404NotFound, "Review not found.");
        }

        if (string.Equals(review.Status, ReviewStatuses.Withdrawn, StringComparison.Ordinal))
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status409Conflict,
                "Withdrawn reviews cannot be rejected.");
        }

        var previousStatus = review.Status;
        review.Status = ReviewStatuses.Rejected;
        review.IsFeatured = false;
        review.InternalRejectionReason = trimmedReason;
        review.InternalRejectionNote = trimmedNote;
        review.ModeratedByUserId = _currentUser.UserId;
        review.ModeratedAtUtc = nowUtc;
        review.UpdatedAtUtc = nowUtc;

        dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewId = review.Id,
            ReviewRequestId = review.ReviewRequestId,
            ActorUserId = _currentUser.UserId,
            ActorRole = auth.ActorRole!,
            Action = ReviewAuditActions.ReviewRejected,
            FromStatus = previousStatus,
            ToStatus = ReviewStatuses.Rejected,
            ReasonCode = trimmedReason,
            Summary = $"Rejected review with internal reason '{trimmedReason}'.",
            MetadataJson = JsonSerializer.Serialize(new { reasonCode = trimmedReason, hasNote = trimmedNote is not null }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return ReviewResult.Ok(MapItem(review));
    }

    public async Task<ReviewResult<ModerationReviewItemDto>> SetFeaturedAsync(
        Guid reviewId,
        SetReviewFeaturedRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var nowUtc = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var review = await dbContext.Reviews
            .Include(r => r.Photos)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == reviewId, cancellationToken);

        if (review is null)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(StatusCodes.Status404NotFound, "Review not found.");
        }

        if (request.IsFeatured && !string.Equals(review.Status, ReviewStatuses.Approved, StringComparison.Ordinal))
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(
                StatusCodes.Status400BadRequest,
                "Only approved reviews can be featured.");
        }

        if (review.IsFeatured == request.IsFeatured)
        {
            return ReviewResult.Ok(MapItem(review));
        }

        review.IsFeatured = request.IsFeatured;
        review.ModeratedByUserId = _currentUser.UserId;
        review.ModeratedAtUtc = nowUtc;
        review.UpdatedAtUtc = nowUtc;

        dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewId = review.Id,
            ReviewRequestId = review.ReviewRequestId,
            ActorUserId = _currentUser.UserId,
            ActorRole = auth.ActorRole!,
            Action = request.IsFeatured ? ReviewAuditActions.ReviewFeatured : ReviewAuditActions.ReviewUnfeatured,
            FromStatus = review.Status,
            ToStatus = review.Status,
            Summary = request.IsFeatured ? "Marked approved review as featured." : "Removed featured flag from review.",
            MetadataJson = JsonSerializer.Serialize(new { isFeatured = request.IsFeatured }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return ReviewResult.Ok(MapItem(review));
    }

    public async Task<ReviewResult<ModerationReviewItemDto>> WithdrawReviewAsync(
        Guid reviewId,
        WithdrawReviewRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var nowUtc = _timeProvider.GetUtcNow();
        var reason = NormalizeOptional(request?.Reason, 300);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var review = await dbContext.Reviews
            .Include(r => r.Photos)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == reviewId, cancellationToken);

        if (review is null)
        {
            return ReviewResult.Fail<ModerationReviewItemDto>(StatusCodes.Status404NotFound, "Review not found.");
        }

        if (string.Equals(review.Status, ReviewStatuses.Withdrawn, StringComparison.Ordinal))
        {
            return ReviewResult.Ok(MapItem(review));
        }

        var blobsToDelete = review.Photos
            .Select(p => new ReviewPhotoBlobRef(p.StorageKey, p.ThumbnailStorageKey))
            .ToList();
        Tenant? tenantForCleanup = null;
        if (blobsToDelete.Count > 0)
        {
            tenantForCleanup = await dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

            dbContext.ReviewPhotos.RemoveRange(review.Photos);
            review.Photos.Clear();
        }

        var previousStatus = review.Status;
        review.Status = ReviewStatuses.Withdrawn;
        review.IsFeatured = false;
        review.ModeratedByUserId = _currentUser.UserId;
        review.ModeratedAtUtc = nowUtc;
        review.UpdatedAtUtc = nowUtc;

        dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewId = review.Id,
            ReviewRequestId = review.ReviewRequestId,
            ActorUserId = _currentUser.UserId,
            ActorRole = auth.ActorRole!,
            Action = ReviewAuditActions.ReviewWithdrawn,
            FromStatus = previousStatus,
            ToStatus = ReviewStatuses.Withdrawn,
            Summary = reason is null
                ? "Withdrew review from public display."
                : $"Withdrew review from public display: {reason}",
            MetadataJson = JsonSerializer.Serialize(new { reason, deletedPhotoCount = blobsToDelete.Count }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        if (_photoStorageService is not null && blobsToDelete.Count > 0)
        {
            await _photoStorageService.DeletePhotoBlobsAsync(tenantForCleanup, blobsToDelete, cancellationToken);
        }

        return ReviewResult.Ok(MapItem(review));
    }

    public async Task<ReviewResult> DeleteReviewAsync(
        Guid reviewId,
        DeleteReviewRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var nowUtc = _timeProvider.GetUtcNow();
        var reason = NormalizeOptional(request?.Reason, 300);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var review = await dbContext.Reviews
            .Include(r => r.Photos)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Id == reviewId, cancellationToken);

        if (review is null)
        {
            return ReviewResult.Fail(StatusCodes.Status404NotFound, "Review not found.");
        }

        var blobsToDelete = review.Photos
            .Select(p => new ReviewPhotoBlobRef(p.StorageKey, p.ThumbnailStorageKey))
            .ToList();
        Tenant? tenantForCleanup = null;
        if (blobsToDelete.Count > 0)
        {
            tenantForCleanup = await dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        }

        var previousStatus = review.Status;
        var source = review.Source;
        var rating = review.Rating;
        var requestId = review.ReviewRequestId;

        dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewId = review.Id,
            ReviewRequestId = requestId,
            ActorUserId = _currentUser.UserId,
            ActorRole = auth.ActorRole!,
            Action = ReviewAuditActions.ReviewDeleted,
            FromStatus = previousStatus,
            ToStatus = "Deleted",
            Summary = reason is null
                ? $"Deleted {source} review (prior status: {previousStatus})."
                : $"Deleted {source} review (prior status: {previousStatus}): {reason}",
            MetadataJson = JsonSerializer.Serialize(new { source, rating, reason, deletedPhotoCount = blobsToDelete.Count }),
            CreatedAtUtc = nowUtc
        });

        dbContext.Reviews.Remove(review);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (_photoStorageService is not null && blobsToDelete.Count > 0)
        {
            await _photoStorageService.DeletePhotoBlobsAsync(tenantForCleanup, blobsToDelete, cancellationToken);
        }

        return ReviewResult.Ok();
    }

    public async Task<ReviewResult<IReadOnlyList<ReviewAuditEntryDto>>> GetReviewAuditLogAsync(
        Guid? reviewId = null,
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeAsync(requireWrite: false, cancellationToken);
        if (!auth.Succeeded)
        {
            return ReviewResult.Fail<IReadOnlyList<ReviewAuditEntryDto>>(auth.StatusCode, auth.ErrorMessage!);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var clampedTake = Math.Clamp(take, 1, 200);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.ReviewAuditEntries
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId);

        if (reviewId.HasValue)
        {
            var targetReviewId = reviewId.Value;
            query = query.Where(a => a.ReviewId == targetReviewId);
        }

        var rows = (await query.ToListAsync(cancellationToken))
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(clampedTake)
            .Select(MapAudit)
            .ToList();

        return ReviewResult.Ok<IReadOnlyList<ReviewAuditEntryDto>>(rows);
    }

    private static ReviewHeaderStatsDto BuildHeaderStats(IReadOnlyList<Review> allReviews, int totalRequestsSent)
    {
        var pendingCount = allReviews.Count(r => string.Equals(r.Status, ReviewStatuses.Pending, StringComparison.Ordinal));
        var rejectedCount = allReviews.Count(r => string.Equals(r.Status, ReviewStatuses.Rejected, StringComparison.Ordinal));
        var withdrawnCount = allReviews.Count(r => string.Equals(r.Status, ReviewStatuses.Withdrawn, StringComparison.Ordinal));
        var spamFlaggedPending = allReviews.Count(r =>
            r.IsSpamFlagged && string.Equals(r.Status, ReviewStatuses.Pending, StringComparison.Ordinal));
        var lowRatingFollowUp = allReviews.Count(r =>
            r.Rating.HasValue
            && r.Rating.Value <= 2
            && !string.Equals(r.Status, ReviewStatuses.Rejected, StringComparison.Ordinal)
            && !string.Equals(r.Status, ReviewStatuses.Withdrawn, StringComparison.Ordinal));

        // Strict honesty rule: verified average and count include ONLY approved VerifiedBooking reviews (never manual testimonials).
        var approvedVerified = allReviews
            .Where(r => string.Equals(r.Status, ReviewStatuses.Approved, StringComparison.Ordinal)
                        && string.Equals(r.Source, ReviewSources.VerifiedBooking, StringComparison.Ordinal)
                        && r.Rating.HasValue)
            .ToList();

        decimal? avgRating = approvedVerified.Count > 0
            ? Math.Round((decimal)approvedVerified.Average(r => r.Rating!.Value), 2, MidpointRounding.AwayFromZero)
            : null;

        var totalVerifiedSubmitted = allReviews.Count(r =>
            string.Equals(r.Source, ReviewSources.VerifiedBooking, StringComparison.Ordinal));

        decimal? responseRate = totalRequestsSent > 0
            ? Math.Round(totalVerifiedSubmitted * 100m / totalRequestsSent, 1, MidpointRounding.AwayFromZero)
            : null;

        return new ReviewHeaderStatsDto(
            PendingCount: pendingCount,
            ApprovedVerifiedCount: approvedVerified.Count,
            AverageVerifiedRating: avgRating,
            RejectedCount: rejectedCount,
            WithdrawnCount: withdrawnCount,
            SpamFlaggedPendingCount: spamFlaggedPending,
            LowRatingFollowUpCount: lowRatingFollowUp,
            TotalRequestsSent: totalRequestsSent,
            TotalVerifiedSubmitted: totalVerifiedSubmitted,
            ResponseRatePercent: responseRate);
    }

    private static int GetQueuePriority(string status) => status switch
    {
        ReviewStatuses.Pending => 0,
        ReviewStatuses.Approved => 1,
        ReviewStatuses.Rejected => 2,
        ReviewStatuses.Withdrawn => 3,
        _ => 4
    };

    private static ModerationReviewItemDto MapItem(Review review) =>
        new(
            Id: review.Id,
            Source: review.Source,
            ManualSourceLabel: review.ManualSourceLabel,
            Rating: review.Rating,
            ReviewText: review.ReviewText,
            AuthorDisplayName: review.AuthorDisplayName,
            AuthorDisplayMode: review.AuthorDisplayMode,
            AuthorLocale: review.AuthorLocale,
            EventDate: review.EventDate,
            PackageNameSnapshot: review.PackageNameSnapshot,
            SpaceLabelSnapshot: review.SpaceLabelSnapshot,
            Status: review.Status,
            IsFeatured: review.IsFeatured,
            IsSpamFlagged: review.IsSpamFlagged,
            SpamSignalSummary: review.SpamSignalSummary,
            NeedsLowRatingFollowUp: review.Rating.HasValue && review.Rating.Value <= 2,
            InternalRejectionReason: review.InternalRejectionReason,
            InternalRejectionNote: review.InternalRejectionNote,
            ConsentedAtUtc: review.ConsentedAtUtc,
            SubmittedAtUtc: review.SubmittedAtUtc,
            ModeratedAtUtc: review.ModeratedAtUtc,
            Photos: review.Photos
                .OrderBy(p => p.SortOrder)
                .ThenBy(p => p.Id)
                .Select(p => new ReviewPhotoDto(
                    Id: p.Id,
                    PublicUrl: p.PublicUrl,
                    ThumbnailUrl: p.ThumbnailUrl,
                    ContentType: p.ContentType,
                    FileSizeBytes: p.FileSizeBytes,
                    SortOrder: p.SortOrder,
                    ExifStripped: p.ExifStripped))
                .ToList(),
            ManualPermissionAttested: review.ManualPermissionAttested);

    private static ReviewAuditEntryDto MapAudit(ReviewAuditEntry entry) =>
        new(
            Id: entry.Id,
            ReviewId: entry.ReviewId,
            ReviewRequestId: entry.ReviewRequestId,
            ActorUserId: entry.ActorUserId,
            ActorRole: entry.ActorRole,
            Action: entry.Action,
            FromStatus: entry.FromStatus,
            ToStatus: entry.ToStatus,
            ReasonCode: entry.ReasonCode,
            Summary: entry.Summary,
            CreatedAtUtc: entry.CreatedAtUtc);

    private async Task<(bool Succeeded, int StatusCode, string? ErrorMessage, string? ActorRole, bool CanModerate)> AuthorizeAsync(
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.UserId.HasValue)
        {
            return (false, StatusCodes.Status401Unauthorized, "Authentication is required.", null, false);
        }

        if (!_tenantContext.TenantId.HasValue)
        {
            return (false, StatusCodes.Status400BadRequest, "An active venue context is required.", null, false);
        }

        if (_currentUser.IsInRole(AppRoles.Vendor) || _currentUser.IsInRole(AppRoles.VenueCustomer))
        {
            return (false, StatusCodes.Status403Forbidden, "You do not have permission to access venue review moderation.", null, false);
        }

        if (_currentUser.IsAdministrator)
        {
            return (true, StatusCodes.Status200OK, null, AppRoles.Administrator, true);
        }

        var membership = await _membershipService.GetMembershipAsync(
            _currentUser.UserId.Value,
            _tenantContext.TenantId.Value,
            cancellationToken);

        if (membership is null || !membership.IsActive || !VenueMembershipRoles.CanRead(membership.Role))
        {
            return (false, StatusCodes.Status403Forbidden, "You do not have access to this venue.", null, false);
        }

        var canModerate = VenueMembershipRoles.MeetsMinimum(membership.Role, VenueMembershipRoles.Manager);
        if (requireWrite && !canModerate)
        {
            return (false, StatusCodes.Status403Forbidden, "Manager or Owner role is required to moderate reviews.", null, false);
        }

        return (true, StatusCodes.Status200OK, null, membership.Role, canModerate);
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
}
