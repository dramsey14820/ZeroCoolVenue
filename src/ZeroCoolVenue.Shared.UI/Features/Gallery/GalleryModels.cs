namespace ZeroCoolVenue.Shared.UI.Features.Gallery;

public static class MediaStorageProviders
{
    public const string LocalDisk = "LocalDisk";
    public const string AzureBlob = "AzureBlob";
    public const string AwsS3 = "AwsS3";
    public const string CloudflareR2 = "CloudflareR2";
    public const string ExternalEmbed = "ExternalEmbed";
}

public static class MediaTypes
{
    public const string Image = "Image";
    public const string Video = "Video";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Image,
        Video
    };
}

public static class MediaUsageScopes
{
    public const string Gallery = "Gallery";
    public const string CmsAsset = "CmsAsset";
    public const string Both = "Both";
    public const string EventSheet = "EventSheet";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Gallery,
        CmsAsset,
        Both,
        EventSheet
    };
}

public static class VideoProviders
{
    public const string Uploaded = "Uploaded";
    public const string YouTube = "YouTube";
    public const string Vimeo = "Vimeo";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Uploaded,
        YouTube,
        Vimeo
    };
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
    DateTimeOffset CreatedAtUtc,
    string UsageScope = MediaUsageScopes.Gallery,
    string? VideoProvider = null,
    string? EmbedUrl = null);

public sealed record UploadGalleryMediaRequest(
    string Title,
    string Category,
    string AltText,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    int SortOrder = 0,
    bool IsPublished = true,
    string UsageScope = MediaUsageScopes.Gallery,
    string? ThumbnailUrl = null);

public sealed record UploadMediaPosterRequest(
    string FileName,
    string ContentType,
    long FileSizeBytes);

public sealed record CreateVideoEmbedRequest(
    string Title,
    string Category,
    string AltText,
    string VideoUrl,
    string UsageScope = MediaUsageScopes.Gallery,
    string? ThumbnailUrl = null,
    int SortOrder = 0,
    bool IsPublished = true);

public sealed record MediaLibraryFilter(
    string? UsageScope = null,
    string? MediaType = null,
    string? Category = null,
    string? Search = null);

public sealed record UpdateGalleryMediaRequest(
    string Title,
    string Category,
    string AltText,
    int SortOrder,
    bool IsPublished,
    string? UsageScope = null,
    string? ThumbnailUrl = null);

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
    Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> QueryAdminMediaAsync(
        MediaLibraryFilter? filter = null, CancellationToken cancellationToken = default);
    Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetTenantGalleryAsync(
        Guid tenantId, CancellationToken cancellationToken = default);
    Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> QueryTenantMediaAsync(
        Guid tenantId, MediaLibraryFilter? filter = null, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UploadMediaAsync(
        UploadGalleryMediaRequest request, Stream content, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UploadMediaWithPosterAsync(
        UploadGalleryMediaRequest request,
        Stream content,
        UploadMediaPosterRequest? posterRequest,
        Stream? posterContent,
        CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UploadTenantMediaAsync(
        Guid tenantId, UploadGalleryMediaRequest request, Stream content, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UploadTenantMediaWithPosterAsync(
        Guid tenantId,
        UploadGalleryMediaRequest request,
        Stream content,
        UploadMediaPosterRequest? posterRequest,
        Stream? posterContent,
        CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> CreateVideoEmbedAsync(
        CreateVideoEmbedRequest request, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> CreateTenantVideoEmbedAsync(
        Guid tenantId, CreateVideoEmbedRequest request, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UploadVideoPosterAsync(
        Guid mediaId, UploadMediaPosterRequest request, Stream posterContent, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UpdateMediaAsync(
        Guid mediaId, UpdateGalleryMediaRequest request, CancellationToken cancellationToken = default);
    Task<GalleryResult> DeleteMediaAsync(Guid mediaId, CancellationToken cancellationToken = default);
    Task<GalleryResult<StorageProviderConfigResponse>> GetStorageConfigAsync(
        CancellationToken cancellationToken = default);
    Task<GalleryResult<StorageProviderConfigResponse>> UpdateStorageConfigAsync(
        UpdateStorageProviderConfigRequest request, CancellationToken cancellationToken = default);
}
