using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Reviews;

public sealed partial class ReviewSubmissionService : IReviewSubmissionService
{
    private const int MaxRawTokenLength = 256;
    private const int MaxAuthorDisplayNameLength = 150;
    private const int MaxSpaceLabelLength = 200;
    private const int MaxLocaleLength = 20;

    private static readonly HashSet<string> LiveRequestStatuses = new(StringComparer.Ordinal)
    {
        ReviewRequestStatuses.Created,
        ReviewRequestStatuses.Sent,
        ReviewRequestStatuses.Reminded
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly IReviewCaptchaVerifier _captchaVerifier;
    private readonly ReviewPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReviewSubmissionService> _logger;
    private readonly INotificationService? _notificationService;
    private readonly TenancyOptions _tenancyOptions;
    private readonly IReviewPhotoSanitizer? _photoSanitizer;
    private readonly IReviewPhotoStorageService? _photoStorageService;

    public ReviewSubmissionService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        IReviewCaptchaVerifier captchaVerifier,
        IOptions<ReviewPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<ReviewSubmissionService> logger,
        INotificationService? notificationService = null,
        IOptions<TenancyOptions>? tenancyOptions = null,
        IReviewPhotoSanitizer? photoSanitizer = null,
        IReviewPhotoStorageService? photoStorageService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(captchaVerifier);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _captchaVerifier = captchaVerifier;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
        _notificationService = notificationService;
        _tenancyOptions = tenancyOptions?.Value ?? new TenancyOptions();
        _photoSanitizer = photoSanitizer;
        _photoStorageService = photoStorageService;
    }

    public async Task<ReviewResult<ReviewFormContextResponse>> GetFormByTokenAsync(
        string rawToken,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActiveTenant(out var tenantId, out var venueName))
        {
            return ReviewResult.Ok(CreateStateResponse(
                ReviewTokenLookupStates.Invalid,
                venueName: string.Empty,
                locale: LocalizationDefaults.DefaultCultureCode));
        }

        if (!TryHashRawToken(rawToken, out var tokenHash))
        {
            return ReviewResult.Ok(CreateStateResponse(
                ReviewTokenLookupStates.Invalid,
                venueName,
                LocalizationDefaults.DefaultCultureCode));
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var request = await dbContext.ReviewRequests
            .AsNoTracking()
            .Include(rr => rr.Reservation)
                .ThenInclude(r => r!.Lead)
            .FirstOrDefaultAsync(
                rr => rr.TenantId == tenantId
                      && (rr.TokenHash == tokenHash || rr.ReminderTokenHash == tokenHash),
                cancellationToken);

        if (request is null)
        {
            return ReviewResult.Ok(CreateStateResponse(
                ReviewTokenLookupStates.Invalid,
                venueName,
                LocalizationDefaults.DefaultCultureCode));
        }

        var locale = NormalizeLocale(request.Locale);
        var stateEvaluation = await EvaluateTokenStateAsync(dbContext, tenantId, request, nowUtc, cancellationToken);
        if (!string.Equals(stateEvaluation.State, ReviewTokenLookupStates.Valid, StringComparison.Ordinal))
        {
            return ReviewResult.Ok(CreateStateResponse(stateEvaluation.State, venueName, locale));
        }

        var reservation = request.Reservation!;
        var spaceLabel = await ResolveSpaceLabelAsync(dbContext, tenantId, reservation.SelectedSpaceIdsJson, cancellationToken);
        var (fullNamePreview, initialPreview) = BuildNamePreviews(reservation.Lead?.FullName);

        return ReviewResult.Ok(new ReviewFormContextResponse(
            State: ReviewTokenLookupStates.Valid,
            VenueName: venueName,
            Locale: locale,
            EventDate: reservation.EventDate,
            PackageName: string.IsNullOrWhiteSpace(reservation.PackageName) ? null : reservation.PackageName.Trim(),
            SpaceLabel: spaceLabel,
            FullNamePreview: fullNamePreview,
            FirstAndLastInitialPreview: initialPreview,
            MaxReviewTextLength: _policyOptions.MaxReviewTextLength,
            CaptchaEnabled: _policyOptions.CaptchaEnabled,
            AutoPublish: stateEvaluation.Settings?.AutoPublish ?? false,
            PhotosAllowed: stateEvaluation.Settings?.PhotosAllowed ?? false,
            MaxPhotosPerReview: _policyOptions.MaxPhotosPerReview,
            MaxPhotoSizeBytes: _policyOptions.MaxPhotoSizeBytes));
    }

    public async Task<ReviewResult<SubmitPublicReviewResponse>> SubmitByTokenAsync(
        string rawToken,
        SubmitPublicReviewRequest request,
        string? remoteIp = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetActiveTenant(out var tenantId, out _))
        {
            return ReviewResult.Fail<SubmitPublicReviewResponse>(
                StatusCodes.Status404NotFound,
                "This review link is not valid for this venue.");
        }

        if (!TryHashRawToken(rawToken, out var tokenHash))
        {
            return ReviewResult.Fail<SubmitPublicReviewResponse>(
                StatusCodes.Status404NotFound,
                "This review link is not valid.");
        }

        var validationError = ValidateSubmissionRequest(request);
        if (validationError is not null)
        {
            return ReviewResult.Fail<SubmitPublicReviewResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        var captchaResult = await _captchaVerifier.VerifyAsync(
            request.CaptchaToken,
            remoteIp,
            cancellationToken);
        if (!captchaResult.Succeeded)
        {
            return ReviewResult.Fail<SubmitPublicReviewResponse>(
                StatusCodes.Status400BadRequest,
                captchaResult.ErrorMessage ?? "Captcha verification failed.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var reviewRequest = await dbContext.ReviewRequests
            .Include(rr => rr.Reservation)
                .ThenInclude(r => r!.Lead)
            .FirstOrDefaultAsync(
                rr => rr.TenantId == tenantId
                      && (rr.TokenHash == tokenHash || rr.ReminderTokenHash == tokenHash),
                cancellationToken);

        if (reviewRequest is null)
        {
            return ReviewResult.Fail<SubmitPublicReviewResponse>(
                StatusCodes.Status404NotFound,
                "This review link is not valid for this venue.");
        }

        var stateEvaluation = await EvaluateTokenStateAsync(dbContext, tenantId, reviewRequest, nowUtc, cancellationToken);
        if (!string.Equals(stateEvaluation.State, ReviewTokenLookupStates.Valid, StringComparison.Ordinal))
        {
            return stateEvaluation.State switch
            {
                ReviewTokenLookupStates.AlreadySubmitted => ReviewResult.Fail<SubmitPublicReviewResponse>(
                    StatusCodes.Status409Conflict,
                    "A review has already been submitted for this booking."),
                ReviewTokenLookupStates.Expired => ReviewResult.Fail<SubmitPublicReviewResponse>(
                    StatusCodes.Status410Gone,
                    "This review link has expired."),
                ReviewTokenLookupStates.OptedOut => ReviewResult.Fail<SubmitPublicReviewResponse>(
                    StatusCodes.Status410Gone,
                    "You have opted out of review requests from this venue."),
                ReviewTokenLookupStates.Revoked => ReviewResult.Fail<SubmitPublicReviewResponse>(
                    StatusCodes.Status410Gone,
                    "This review link is no longer active."),
                _ => ReviewResult.Fail<SubmitPublicReviewResponse>(
                    StatusCodes.Status404NotFound,
                    "This review link is not valid.")
            };
        }

        var reservation = reviewRequest.Reservation!;
        var settings = stateEvaluation.Settings!;
        var incomingPhotos = request.Photos ?? [];

        if (incomingPhotos.Count > 0)
        {
            if (!settings.PhotosAllowed)
            {
                return ReviewResult.Fail<SubmitPublicReviewResponse>(
                    StatusCodes.Status400BadRequest,
                    "Photo uploads are not enabled for this venue.");
            }

            if (incomingPhotos.Count > _policyOptions.MaxPhotosPerReview)
            {
                return ReviewResult.Fail<SubmitPublicReviewResponse>(
                    StatusCodes.Status400BadRequest,
                    $"You can attach up to {_policyOptions.MaxPhotosPerReview} photos per review.");
            }

            if (_photoSanitizer is null || _photoStorageService is null)
            {
                return ReviewResult.Fail<SubmitPublicReviewResponse>(
                    StatusCodes.Status503ServiceUnavailable,
                    "Photo processing is currently unavailable.");
            }
        }

        var sanitizedPhotos = new List<SanitizedReviewPhotoResult>(incomingPhotos.Count);
        foreach (var photoInput in incomingPhotos)
        {
            var sanitized = await _photoSanitizer!.SanitizeAsync(
                photoInput,
                _policyOptions.MaxPhotoSizeBytes,
                cancellationToken);
            if (!sanitized.Succeeded || sanitized.Value is null)
            {
                return ReviewResult.Fail<SubmitPublicReviewResponse>(
                    sanitized.StatusCode,
                    sanitized.ErrorMessage ?? "One or more photos failed validation.");
            }

            sanitizedPhotos.Add(sanitized.Value);
        }

        Tenant? tenantForPhotos = null;
        if (sanitizedPhotos.Count > 0)
        {
            tenantForPhotos = await dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

            if (tenantForPhotos is null)
            {
                return ReviewResult.Fail<SubmitPublicReviewResponse>(
                    StatusCodes.Status404NotFound,
                    "Venue tenant was not found.");
            }
        }

        var trimmedReviewText = request.ReviewText.Trim();
        var normalizedMode = request.AuthorDisplayMode.Trim();
        var authorLocale = NormalizeLocale(
            string.IsNullOrWhiteSpace(request.AuthorLocale) ? reviewRequest.Locale : request.AuthorLocale);

        var normalizedCandidate = ReviewSpamSignalDetector.NormalizeForDuplicateCheck(trimmedReviewText);
        var existingTexts = await dbContext.Reviews
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.Status != ReviewStatuses.Withdrawn)
            .OrderByDescending(r => r.Id)
            .Take(500)
            .Select(r => r.ReviewText)
            .ToListAsync(cancellationToken);

        var isDuplicateText = existingTexts.Any(existing =>
            string.Equals(
                ReviewSpamSignalDetector.NormalizeForDuplicateCheck(existing),
                normalizedCandidate,
                StringComparison.Ordinal));

        var spamEvaluation = ReviewSpamSignalDetector.Evaluate(
            trimmedReviewText,
            request.WebsiteHoneypot,
            isDuplicateText);

        // Hard honesty guardrail: NO minimum-rating gating. All ratings (1-5) follow the exact same
        // publication path. Spam-flagged reviews always wait in Pending for human moderation.
        var initialReviewStatus = !spamEvaluation.IsFlagged && settings.AutoPublish
            ? ReviewStatuses.Approved
            : ReviewStatuses.Pending;

        var spaceLabel = await ResolveSpaceLabelAsync(dbContext, tenantId, reservation.SelectedSpaceIdsJson, cancellationToken);
        var authorDisplayName = ResolveAuthorDisplayName(reservation.Lead?.FullName, normalizedMode);
        var previousRequestStatus = reviewRequest.Status;

        var review = new Review
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SubjectType = reviewRequest.SubjectType,
            SubjectId = reviewRequest.SubjectId,
            ReservationId = reservation.Id,
            ReviewRequestId = reviewRequest.Id,
            Source = ReviewSources.VerifiedBooking,
            Rating = request.Rating,
            ReviewText = trimmedReviewText,
            AuthorDisplayName = authorDisplayName,
            AuthorDisplayMode = normalizedMode,
            AuthorLocale = authorLocale,
            EventDate = reservation.EventDate,
            PackageNameSnapshot = string.IsNullOrWhiteSpace(reservation.PackageName) ? null : reservation.PackageName.Trim(),
            SpaceLabelSnapshot = spaceLabel,
            Status = initialReviewStatus,
            IsFeatured = false,
            IsSpamFlagged = spamEvaluation.IsFlagged,
            SpamSignalSummary = spamEvaluation.SignalSummary,
            ConsentedAtUtc = nowUtc,
            SubmittedAtUtc = nowUtc,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        // Keep TokenHash and ReminderTokenHash on the Submitted row so revisiting either link
        // renders the localized AlreadySubmitted page while single-use checks block any replay.
        reviewRequest.Status = ReviewRequestStatuses.Submitted;
        reviewRequest.SubmittedAtUtc = nowUtc;
        reviewRequest.UpdatedAtUtc = nowUtc;

        IReadOnlyList<StoredReviewPhotoArtifact> uploadedPhotos = [];
        if (sanitizedPhotos.Count > 0 && tenantForPhotos is not null)
        {
            uploadedPhotos = await _photoStorageService!.UploadPhotosAsync(
                tenantForPhotos,
                review.Id,
                sanitizedPhotos,
                cancellationToken);

            foreach (var artifact in uploadedPhotos)
            {
                dbContext.ReviewPhotos.Add(new ReviewPhoto
                {
                    Id = artifact.PhotoId,
                    TenantId = tenantId,
                    ReviewId = review.Id,
                    StorageProvider = artifact.StorageProvider,
                    StorageKey = artifact.StorageKey,
                    ThumbnailStorageKey = artifact.ThumbnailStorageKey,
                    PublicUrl = artifact.PublicUrl,
                    ThumbnailUrl = artifact.ThumbnailUrl,
                    ContentType = artifact.ContentType,
                    FileSizeBytes = artifact.FileSizeBytes,
                    SortOrder = artifact.SortOrder,
                    ExifStripped = artifact.ExifStripped,
                    CreatedAtUtc = nowUtc
                });
            }
        }

        var auditMetadata = JsonSerializer.Serialize(new
        {
            rating = review.Rating,
            displayMode = review.AuthorDisplayMode,
            authorLocale = review.AuthorLocale,
            isSpamFlagged = review.IsSpamFlagged,
            spamSignals = review.SpamSignalSummary,
            autoPublished = string.Equals(initialReviewStatus, ReviewStatuses.Approved, StringComparison.Ordinal),
            photoCount = uploadedPhotos.Count
        });

        var auditEntry = new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewId = review.Id,
            ReviewRequestId = reviewRequest.Id,
            ActorUserId = null,
            ActorRole = "Customer",
            Action = ReviewAuditActions.ReviewSubmitted,
            FromStatus = previousRequestStatus,
            ToStatus = initialReviewStatus,
            Summary = spamEvaluation.IsFlagged
                ? $"Customer submitted verified {review.Rating}-star review (flagged for moderation)."
                : $"Customer submitted verified {review.Rating}-star review ({initialReviewStatus}).",
            MetadataJson = auditMetadata,
            CreatedAtUtc = nowUtc
        };

        dbContext.Reviews.Add(review);
        dbContext.ReviewAuditEntries.Add(auditEntry);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            await CleanupUploadedPhotosAsync(tenantForPhotos, uploadedPhotos, cancellationToken);
            LogConcurrentReviewSubmission(_logger, tenantId, reservation.Id);
            return ReviewResult.Fail<SubmitPublicReviewResponse>(
                StatusCodes.Status409Conflict,
                "A review has already been submitted for this booking.");
        }
        catch
        {
            await CleanupUploadedPhotosAsync(tenantForPhotos, uploadedPhotos, cancellationToken);
            throw;
        }

        if (string.Equals(review.Status, ReviewStatuses.Pending, StringComparison.Ordinal))
        {
            await TryNotifyVenueOfPendingReviewAsync(tenantId, review, cancellationToken);
        }

        return ReviewResult.Ok(
            new SubmitPublicReviewResponse(
                ReviewId: review.Id,
                Status: review.Status,
                IsPublishedImmediately: string.Equals(review.Status, ReviewStatuses.Approved, StringComparison.Ordinal),
                SubmittedAtUtc: nowUtc,
                PhotoCount: uploadedPhotos.Count),
            StatusCodes.Status201Created);
    }

    private string? ValidateSubmissionRequest(SubmitPublicReviewRequest request)
    {
        if (request.Rating < 1 || request.Rating > 5)
        {
            return "Rating must be between 1 and 5 stars.";
        }

        if (string.IsNullOrWhiteSpace(request.ReviewText))
        {
            return "Review text is required.";
        }

        var trimmedText = request.ReviewText.Trim();
        if (trimmedText.Length > _policyOptions.MaxReviewTextLength)
        {
            return $"Review text cannot exceed {_policyOptions.MaxReviewTextLength} characters.";
        }

        if (!ReviewDisplayNameModes.IsValid(request.AuthorDisplayMode))
        {
            return "AuthorDisplayMode must be FullName, FirstAndLastInitial, or Anonymous.";
        }

        if (!request.ConsentAccepted)
        {
            return "Explicit publication consent is required to submit a review.";
        }

        return null;
    }

    private static async Task<(string State, VenueReviewSettings? Settings)> EvaluateTokenStateAsync(
        AppDbContext dbContext,
        Guid tenantId,
        ReviewRequest reviewRequest,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (string.Equals(reviewRequest.Status, ReviewRequestStatuses.Submitted, StringComparison.Ordinal))
        {
            return (ReviewTokenLookupStates.AlreadySubmitted, null);
        }

        var hasExistingReview = await dbContext.Reviews
            .AsNoTracking()
            .AnyAsync(
                r => r.TenantId == tenantId
                     && r.ReservationId == reviewRequest.ReservationId
                     && r.Status != ReviewStatuses.Withdrawn,
                cancellationToken);

        if (hasExistingReview)
        {
            return (ReviewTokenLookupStates.AlreadySubmitted, null);
        }

        if (string.Equals(reviewRequest.Status, ReviewRequestStatuses.OptedOut, StringComparison.Ordinal))
        {
            return (ReviewTokenLookupStates.OptedOut, null);
        }

        if (!string.IsNullOrWhiteSpace(reviewRequest.CustomerEmailHash))
        {
            var isOptedOut = await dbContext.ReviewOptOuts
                .AsNoTracking()
                .AnyAsync(
                    o => o.TenantId == tenantId && o.EmailHash == reviewRequest.CustomerEmailHash,
                    cancellationToken);

            if (isOptedOut)
            {
                return (ReviewTokenLookupStates.OptedOut, null);
            }
        }

        if (string.Equals(reviewRequest.Status, ReviewRequestStatuses.Revoked, StringComparison.Ordinal)
            || string.Equals(reviewRequest.Status, ReviewRequestStatuses.Skipped, StringComparison.Ordinal))
        {
            return (ReviewTokenLookupStates.Revoked, null);
        }

        var settings = await dbContext.VenueReviewSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);

        if (settings is null || !settings.Enabled)
        {
            return (ReviewTokenLookupStates.Revoked, null);
        }

        var reservation = reviewRequest.Reservation;
        if (reservation is null
            || string.Equals(reservation.Status, ReservationStatuses.Cancelled, StringComparison.Ordinal)
            || string.Equals(reservation.Status, ReservationStatuses.NoShow, StringComparison.Ordinal)
            || string.Equals(reservation.Status, ReservationStatuses.PendingDeposit, StringComparison.Ordinal))
        {
            return (ReviewTokenLookupStates.Revoked, null);
        }

        var payments = await dbContext.Payments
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
                return (ReviewTokenLookupStates.Revoked, null);
            }
        }

        if (string.Equals(reviewRequest.Status, ReviewRequestStatuses.Expired, StringComparison.Ordinal)
            || (reviewRequest.ExpiresAtUtc.HasValue && reviewRequest.ExpiresAtUtc.Value <= nowUtc))
        {
            return (ReviewTokenLookupStates.Expired, null);
        }

        if (!LiveRequestStatuses.Contains(reviewRequest.Status))
        {
            return (ReviewTokenLookupStates.Revoked, null);
        }

        return (ReviewTokenLookupStates.Valid, settings);
    }

    private bool TryGetActiveTenant(out Guid tenantId, out string venueName)
    {
        if (_tenantContext.IsResolved && !_tenantContext.IsPlatformRoot && _tenantContext.TenantId.HasValue)
        {
            tenantId = _tenantContext.TenantId.Value;
            venueName = string.IsNullOrWhiteSpace(_tenantContext.Name) ? "This Venue" : _tenantContext.Name.Trim();
            return true;
        }

        tenantId = Guid.Empty;
        venueName = string.Empty;
        return false;
    }

    private static bool TryHashRawToken(string? rawToken, out string tokenHash)
    {
        tokenHash = string.Empty;
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return false;
        }

        var trimmed = rawToken.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxRawTokenLength)
        {
            return false;
        }

        tokenHash = ReviewTokenUtility.HashToken(trimmed);
        return true;
    }

    private ReviewFormContextResponse CreateStateResponse(string state, string venueName, string locale) =>
        new(
            State: state,
            VenueName: venueName,
            Locale: locale,
            EventDate: null,
            PackageName: null,
            SpaceLabel: null,
            FullNamePreview: null,
            FirstAndLastInitialPreview: null,
            MaxReviewTextLength: _policyOptions.MaxReviewTextLength,
            CaptchaEnabled: _policyOptions.CaptchaEnabled,
            AutoPublish: false,
            PhotosAllowed: false,
            MaxPhotosPerReview: _policyOptions.MaxPhotosPerReview,
            MaxPhotoSizeBytes: _policyOptions.MaxPhotoSizeBytes);

    private async Task CleanupUploadedPhotosAsync(
        Tenant? tenant,
        IReadOnlyList<StoredReviewPhotoArtifact> uploadedPhotos,
        CancellationToken cancellationToken)
    {
        if (_photoStorageService is null || tenant is null || uploadedPhotos.Count == 0)
        {
            return;
        }

        await _photoStorageService.DeletePhotoBlobsAsync(
            tenant,
            uploadedPhotos.Select(p => new ReviewPhotoBlobRef(p.StorageKey, p.ThumbnailStorageKey)),
            cancellationToken);
    }

    private static async Task<string?> ResolveSpaceLabelAsync(
        AppDbContext dbContext,
        Guid tenantId,
        string? selectedSpaceIdsJson,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(selectedSpaceIdsJson))
        {
            return null;
        }

        List<Guid>? spaceIds;
        try
        {
            spaceIds = JsonSerializer.Deserialize<List<Guid>>(selectedSpaceIdsJson);
        }
        catch (JsonException)
        {
            return null;
        }

        if (spaceIds is null || spaceIds.Count == 0)
        {
            return null;
        }

        var names = await dbContext.VenueSpaces
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && spaceIds.Contains(s.Id))
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Name)
            .Select(s => s.Name)
            .ToListAsync(cancellationToken);

        if (names.Count == 0)
        {
            return null;
        }

        var joined = string.Join(", ", names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()));
        if (string.IsNullOrWhiteSpace(joined))
        {
            return null;
        }

        return joined.Length <= MaxSpaceLabelLength ? joined : joined[..MaxSpaceLabelLength];
    }

    private static (string FullName, string FirstAndLastInitial) BuildNamePreviews(string? rawFullName)
    {
        if (string.IsNullOrWhiteSpace(rawFullName))
        {
            return ("Verified Guest", "Verified Guest");
        }

        var parts = rawFullName
            .Trim()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length == 0)
        {
            return ("Verified Guest", "Verified Guest");
        }

        var full = string.Join(' ', parts);
        if (full.Length > MaxAuthorDisplayNameLength)
        {
            full = full[..MaxAuthorDisplayNameLength];
        }

        if (parts.Length == 1)
        {
            return (full, full);
        }

        var firstName = parts[0];
        var lastInitial = parts[^1][0];
        var initialFormat = $"{firstName} {char.ToUpperInvariant(lastInitial)}.";
        if (initialFormat.Length > MaxAuthorDisplayNameLength)
        {
            initialFormat = initialFormat[..MaxAuthorDisplayNameLength];
        }

        return (full, initialFormat);
    }

    private static string ResolveAuthorDisplayName(string? rawFullName, string authorDisplayMode)
    {
        if (string.Equals(authorDisplayMode, ReviewDisplayNameModes.Anonymous, StringComparison.Ordinal))
        {
            return "Anonymous";
        }

        var (fullName, initialFormat) = BuildNamePreviews(rawFullName);
        return string.Equals(authorDisplayMode, ReviewDisplayNameModes.FullName, StringComparison.Ordinal)
            ? fullName
            : initialFormat;
    }

    private static string NormalizeLocale(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
        {
            return LocalizationDefaults.DefaultCultureCode;
        }

        var trimmed = locale.Trim();
        return trimmed.Length <= MaxLocaleLength ? trimmed : trimmed[..MaxLocaleLength];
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

    private async Task TryNotifyVenueOfPendingReviewAsync(
        Guid tenantId,
        Review review,
        CancellationToken cancellationToken)
    {
        if (_notificationService is null)
        {
            return;
        }

        try
        {
            await using var readDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var tenant = await readDb.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(t => t.Domains)
                .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

            if (tenant is null)
            {
                return;
            }

            var ownerEmail = await SetupGoLivePublishingHelper.ResolveOwnerNotificationEmailAsync(
                readDb,
                tenant,
                cancellationToken);

            if (!ReviewTokenUtility.IsValidEmail(ownerEmail))
            {
                return;
            }

            var queueUrl = SetupGoLivePublishingHelper
                .BuildVenueHostUrl(tenant, _tenancyOptions, preview: false)
                .TrimEnd('/') + "/admin/reviews";

            var needsFollowUp = review.Rating.HasValue && review.Rating.Value <= 2;
            var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Rating"] = review.Rating?.ToString(CultureInfo.InvariantCulture) ?? "—",
                ["AuthorDisplayName"] = review.AuthorDisplayName,
                ["EventDate"] = review.EventDate?.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture) ?? string.Empty,
                ["PackageName"] = review.PackageNameSnapshot ?? string.Empty,
                ["SpamSignalSummary"] = review.SpamSignalSummary ?? string.Empty,
                ["NeedsLowRatingFollowUp"] = needsFollowUp ? "true" : "false",
                ["QueueUrl"] = queueUrl
            };

            await _notificationService.SendTemplatedEmailForTenantAsync(
                tenantId,
                new SendTemplatedEmailRequest(
                    ToEmail: ownerEmail!.Trim(),
                    TemplateType: NotificationTemplates.NewPendingReview,
                    Tokens: tokens),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPendingNotificationFailed(_logger, tenantId, review.Id, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Rejected duplicate concurrent review submission for tenant {TenantId}, reservation {ReservationId}.")]
    private static partial void LogConcurrentReviewSubmission(ILogger logger, Guid tenantId, Guid reservationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to send new-pending review notification for tenant {TenantId}, review {ReviewId}.")]
    private static partial void LogPendingNotificationFailed(ILogger logger, Guid tenantId, Guid reviewId, Exception ex);
}
