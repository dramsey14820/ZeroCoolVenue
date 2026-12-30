namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public static class ReviewPhotoConstants
{
    public const int MaxFullDimensionPx = 1600;
    public const int MaxThumbnailDimensionPx = 480;
    public const int MaxInputDimensionPx = 10000;
    public const long MaxInputPixels = 50_000_000;

    public static IReadOnlySet<string> AllowedContentTypes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    public static bool IsAllowedContentType(string? contentType) =>
        !string.IsNullOrWhiteSpace(contentType) && AllowedContentTypes.Contains(contentType.Trim());
}

public sealed record ReviewPhotoDto(
    Guid Id,
    string PublicUrl,
    string? ThumbnailUrl,
    string ContentType,
    long FileSizeBytes,
    int SortOrder,
    bool ExifStripped);

public sealed record ReviewPhotoUploadInput(
    string FileName,
    string ContentType,
    byte[] Content);

public sealed record SanitizedReviewPhotoResult(
    byte[] FullBytes,
    byte[] ThumbnailBytes,
    string ContentType,
    string FileExtension,
    int FullWidth,
    int FullHeight,
    int ThumbnailWidth,
    int ThumbnailHeight,
    bool ExifStripped);

public interface IReviewPhotoSanitizer
{
    Task<ReviewResult<SanitizedReviewPhotoResult>> SanitizeAsync(
        ReviewPhotoUploadInput input,
        long maxPhotoSizeBytes,
        CancellationToken cancellationToken = default);
}
