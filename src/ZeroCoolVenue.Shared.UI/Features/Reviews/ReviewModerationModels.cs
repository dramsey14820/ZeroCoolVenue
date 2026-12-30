namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public sealed record ReviewModerationFilterRequest(
    string? Status = null,
    string? Source = null,
    bool SpamOnly = false);

public sealed record ReviewHeaderStatsDto(
    int PendingCount,
    int ApprovedVerifiedCount,
    decimal? AverageVerifiedRating,
    int RejectedCount,
    int WithdrawnCount,
    int SpamFlaggedPendingCount,
    int LowRatingFollowUpCount,
    int TotalRequestsSent,
    int TotalVerifiedSubmitted,
    decimal? ResponseRatePercent);

public sealed record ModerationReviewItemDto(
    Guid Id,
    string Source,
    string? ManualSourceLabel,
    int? Rating,
    string ReviewText,
    string AuthorDisplayName,
    string AuthorDisplayMode,
    string? AuthorLocale,
    DateOnly? EventDate,
    string? PackageNameSnapshot,
    string? SpaceLabelSnapshot,
    string Status,
    bool IsFeatured,
    bool IsSpamFlagged,
    string? SpamSignalSummary,
    bool NeedsLowRatingFollowUp,
    string? InternalRejectionReason,
    string? InternalRejectionNote,
    DateTimeOffset? ConsentedAtUtc,
    DateTimeOffset SubmittedAtUtc,
    DateTimeOffset? ModeratedAtUtc,
    IReadOnlyList<ReviewPhotoDto>? Photos = null,
    bool ManualPermissionAttested = false);

public sealed record ReviewAuditEntryDto(
    Guid Id,
    Guid? ReviewId,
    Guid? ReviewRequestId,
    Guid? ActorUserId,
    string ActorRole,
    string Action,
    string? FromStatus,
    string? ToStatus,
    string? ReasonCode,
    string Summary,
    DateTimeOffset CreatedAtUtc);

public sealed record ReviewModerationQueueResponse(
    ReviewHeaderStatsDto Stats,
    IReadOnlyList<ModerationReviewItemDto> Items,
    IReadOnlyList<ReviewAuditEntryDto> RecentAuditEntries,
    bool CanModerate);

public sealed record CreateManualTestimonialRequest(
    string ReviewText,
    string AuthorDisplayName,
    string ManualSourceLabel,
    bool PermissionAttested,
    int? Rating = null,
    DateOnly? DateReceived = null,
    string? AuthorLocale = null,
    bool PublishImmediately = true);

public sealed record RejectReviewRequest(string ReasonCode, string? InternalNote = null);

public sealed record SetReviewFeaturedRequest(bool IsFeatured);

public sealed record WithdrawReviewRequest(string? Reason = null);

public sealed record DeleteReviewRequest(string? Reason = null);

/// <summary>
/// Moderation queue & audit contract for post-event reviews.
/// Intentionally exposes ZERO methods to edit customer ratings, written review text, author display name, or photos.
/// </summary>
public interface IReviewModerationService
{
    Task<ReviewResult<ReviewModerationQueueResponse>> GetModerationQueueAsync(
        ReviewModerationFilterRequest? filter = null,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ModerationReviewItemDto>> AddManualTestimonialAsync(
        CreateManualTestimonialRequest request,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ModerationReviewItemDto>> ApproveReviewAsync(
        Guid reviewId,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ModerationReviewItemDto>> RejectReviewAsync(
        Guid reviewId,
        RejectReviewRequest request,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ModerationReviewItemDto>> SetFeaturedAsync(
        Guid reviewId,
        SetReviewFeaturedRequest request,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ModerationReviewItemDto>> WithdrawReviewAsync(
        Guid reviewId,
        WithdrawReviewRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<ReviewResult> DeleteReviewAsync(
        Guid reviewId,
        DeleteReviewRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<IReadOnlyList<ReviewAuditEntryDto>>> GetReviewAuditLogAsync(
        Guid? reviewId = null,
        int take = 50,
        CancellationToken cancellationToken = default);
}
