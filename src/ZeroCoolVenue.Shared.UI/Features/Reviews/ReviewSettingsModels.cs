namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public sealed record VenueReviewSettingsResponse(
    Guid TenantId,
    bool IsPersisted,
    bool Enabled,
    int RequestDelayDays,
    bool ReminderEnabled,
    int ReminderDelayDays,
    int TokenExpiryDays,
    bool AutoPublish,
    bool PhotosAllowed,
    bool HideWhenEmpty,
    bool ShowAggregateRating,
    bool ShowRatingDistribution,
    int MinRequestDelayDays,
    int MaxRequestDelayDays,
    int MinTokenExpiryDays,
    int MaxTokenExpiryDays,
    int RetentionMonths,
    DateTimeOffset? UpdatedAtUtc);

public sealed record UpdateVenueReviewSettingsRequest(
    bool Enabled,
    int RequestDelayDays,
    bool ReminderEnabled,
    int ReminderDelayDays,
    int TokenExpiryDays,
    bool AutoPublish,
    bool PhotosAllowed,
    bool HideWhenEmpty,
    bool ShowAggregateRating,
    bool ShowRatingDistribution);

public sealed record ReviewResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static ReviewResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static ReviewResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static ReviewResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static ReviewResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record ReviewResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IReviewSettingsService
{
    Task<ReviewResult<VenueReviewSettingsResponse>> GetSettingsAsync(
        CancellationToken cancellationToken = default);

    Task<ReviewResult<VenueReviewSettingsResponse>> UpdateSettingsAsync(
        UpdateVenueReviewSettingsRequest request,
        CancellationToken cancellationToken = default);
}
