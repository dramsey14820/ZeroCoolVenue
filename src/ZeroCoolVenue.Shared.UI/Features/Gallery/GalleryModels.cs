namespace ZeroCoolVenue.Shared.UI.Features.Gallery;

public static class MediaStorageProviders
{
    public const string LocalDisk = "LocalDisk";
    public const string AzureBlob = "AzureBlob";
    public const string AwsS3 = "AwsS3";
    public const string CloudflareR2 = "CloudflareR2";
}

public sealed record GalleryMediaItemResponse(
    Guid Id,
    string Title,
    string Category,
    string MediaType,
    string StorageProvider,
    string StorageKey,
    string PublicUrl,
    string? ThumbnailUrl,
    string AltText,
    int SortOrder,
    bool IsPublished,
    DateTimeOffset CreatedAtUtc);

public sealed record UploadGalleryMediaRequest(
    string Title,
    string Category,
    string AltText,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    int SortOrder = 0,
    bool IsPublished = true);

public sealed record UpdateGalleryMediaRequest(
    string Title,
    string Category,
    string AltText,
    int SortOrder,
    bool IsPublished);

public sealed record StorageProviderConfigResponse(
    string Provider,
    string? BucketOrContainerName,
    string? EndpointOrAccountId,
    string? Region,
    string? PublicBaseUrl,
    bool HasCredentials);

public sealed record UpdateStorageProviderConfigRequest(
    string Provider,
    string? BucketOrContainerName,
    string? EndpointOrAccountId,
    string? Region,
    string? PublicBaseUrl,
    string? AccessKeyOrConnectionString,
    string? SecretAccessKey);

public sealed record GalleryResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static GalleryResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static GalleryResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static GalleryResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static GalleryResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record GalleryResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IGalleryMediaService
{
    Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetPublishedGalleryAsync(
        string? category = null, CancellationToken cancellationToken = default);
    Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetAdminGalleryAsync(
        CancellationToken cancellationToken = default);
    Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetTenantGalleryAsync(
        Guid tenantId, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UploadMediaAsync(
        UploadGalleryMediaRequest request, Stream content, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UploadTenantMediaAsync(
        Guid tenantId, UploadGalleryMediaRequest request, Stream content, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UpdateMediaAsync(
        Guid mediaId, UpdateGalleryMediaRequest request, CancellationToken cancellationToken = default);
    Task<GalleryResult> DeleteMediaAsync(Guid mediaId, CancellationToken cancellationToken = default);
    Task<GalleryResult<StorageProviderConfigResponse>> GetStorageConfigAsync(
        CancellationToken cancellationToken = default);
    Task<GalleryResult<StorageProviderConfigResponse>> UpdateStorageConfigAsync(
        UpdateStorageProviderConfigRequest request, CancellationToken cancellationToken = default);
}
