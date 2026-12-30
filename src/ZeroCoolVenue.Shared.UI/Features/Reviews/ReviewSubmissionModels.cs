namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public static class ReviewTokenLookupStates
{
    public const string Valid = "Valid";
    public const string AlreadySubmitted = "AlreadySubmitted";
    public const string Expired = "Expired";
    public const string Revoked = "Revoked";
    public const string OptedOut = "OptedOut";
    public const string Invalid = "Invalid";
}

public static class ReviewRateLimitPolicies
{
    public const string PublicRead = "ReviewPublicRead";
    public const string PublicSubmit = "ReviewPublicSubmit";
}

public sealed record ReviewFormContextResponse(
    string State,
    string VenueName,
    string Locale,
    DateOnly? EventDate,
    string? PackageName,
    string? SpaceLabel,
    string? FullNamePreview,
    string? FirstAndLastInitialPreview,
    int MaxReviewTextLength,
    bool CaptchaEnabled,
    bool AutoPublish,
    bool PhotosAllowed = false,
    int MaxPhotosPerReview = 4,
    long MaxPhotoSizeBytes = 5 * 1024 * 1024);

public sealed record SubmitPublicReviewRequest(
    int Rating,
    string ReviewText,
    string AuthorDisplayMode,
    bool ConsentAccepted,
    string? AuthorLocale = null,
    string? WebsiteHoneypot = null,
    string? CaptchaToken = null,
    IReadOnlyList<ReviewPhotoUploadInput>? Photos = null);

public sealed record SubmitPublicReviewResponse(
    Guid ReviewId,
    string Status,
    bool IsPublishedImmediately,
    DateTimeOffset SubmittedAtUtc,
    int PhotoCount = 0);

public sealed record ReviewCaptchaVerificationResult(
    bool Succeeded,
    string? ErrorMessage = null);

public interface IReviewCaptchaVerifier
{
    Task<ReviewCaptchaVerificationResult> VerifyAsync(
        string? captchaToken,
        string? remoteIp,
        CancellationToken cancellationToken = default);
}

public interface IReviewSubmissionService
{
    Task<ReviewResult<ReviewFormContextResponse>> GetFormByTokenAsync(
        string rawToken,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<SubmitPublicReviewResponse>> SubmitByTokenAsync(
        string rawToken,
        SubmitPublicReviewRequest request,
        string? remoteIp = null,
        CancellationToken cancellationToken = default);
}
