namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public sealed record PublicRatingBucketDto(
    int Stars,
    int Count,
    decimal Percentage);

public sealed record PublicReviewsAggregateDto(
    decimal AverageRating,
    int VerifiedReviewCount,
    IReadOnlyList<PublicRatingBucketDto> Distribution);

public sealed record PublicReviewCardDto(
    Guid Id,
    string Source,
    string? ManualSourceLabel,
    int? Rating,
    string ReviewText,
    string AuthorDisplayName,
    string? AuthorLocale,
    DateOnly? EventDate,
    string? PackageName,
    string? SpaceLabel,
    bool IsFeatured,
    DateTimeOffset SubmittedAtUtc,
    IReadOnlyList<ReviewPhotoDto>? Photos = null);

public sealed record PublicReviewsPageResponse(
    bool IsEnabled,
    bool HideWhenEmpty,
    bool ShowAggregateRating,
    bool ShowRatingDistribution,
    PublicReviewsAggregateDto? Aggregate,
    IReadOnlyList<PublicReviewCardDto> Items,
    int TotalDisplayedCount,
    int Page,
    int PageSize,
    int TotalPages);

public interface IPublicReviewsService
{
    Task<ReviewResult<PublicReviewsPageResponse>> GetPublicReviewsAsync(
        int page = 1,
        int pageSize = 6,
        CancellationToken cancellationToken = default);
}
