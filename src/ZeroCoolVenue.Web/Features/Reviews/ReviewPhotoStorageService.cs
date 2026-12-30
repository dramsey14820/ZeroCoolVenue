using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;

namespace ZeroCoolVenue.Web.Features.Reviews;

public sealed record StoredReviewPhotoArtifact(
    Guid PhotoId,
    string StorageProvider,
    string StorageKey,
    string ThumbnailStorageKey,
    string PublicUrl,
    string ThumbnailUrl,
    string ContentType,
    long FileSizeBytes,
    int SortOrder,
    bool ExifStripped);

public sealed record ReviewPhotoBlobRef(
    string StorageKey,
    string? ThumbnailStorageKey);

public interface IReviewPhotoStorageService
{
    Task<IReadOnlyList<StoredReviewPhotoArtifact>> UploadPhotosAsync(
        Tenant tenant,
        Guid reviewId,
        IReadOnlyList<SanitizedReviewPhotoResult> sanitizedPhotos,
        CancellationToken cancellationToken = default);

    Task DeletePhotoBlobsAsync(
        Tenant? tenant,
        IEnumerable<ReviewPhotoBlobRef> blobs,
        CancellationToken cancellationToken = default);
}

public sealed partial class ReviewPhotoStorageService : IReviewPhotoStorageService
{
    private const string StorageJsonSection = "Storage";

    private readonly IMediaStorageProviderFactory _providerFactory;
    private readonly ILogger<ReviewPhotoStorageService> _logger;

    public ReviewPhotoStorageService(
        IMediaStorageProviderFactory providerFactory,
        ILogger<ReviewPhotoStorageService> logger)
    {
        ArgumentNullException.ThrowIfNull(providerFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _providerFactory = providerFactory;
        _logger = logger;
    }

    public async Task<IReadOnlyList<StoredReviewPhotoArtifact>> UploadPhotosAsync(
        Tenant tenant,
        Guid reviewId,
        IReadOnlyList<SanitizedReviewPhotoResult> sanitizedPhotos,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(sanitizedPhotos);

        if (sanitizedPhotos.Count == 0)
        {
            return [];
        }

        var normalizedSlug = tenant.Slug.Trim().ToLowerInvariant();
        var provider = _providerFactory.CreateProvider(ParseStorageConfig(tenant.ProviderConfigJson));
        var uploadedKeys = new List<string>(sanitizedPhotos.Count * 2);
        var artifacts = new List<StoredReviewPhotoArtifact>(sanitizedPhotos.Count);

        try
        {
            for (var i = 0; i < sanitizedPhotos.Count; i++)
            {
                var photo = sanitizedPhotos[i];
                var photoId = Guid.NewGuid();
                var fullKey = $"tenants/{normalizedSlug}/reviews/{reviewId:N}/{photoId:N}{photo.FileExtension}";
                var thumbKey = $"tenants/{normalizedSlug}/reviews/{reviewId:N}/{photoId:N}-thumb{photo.FileExtension}";

                MediaStorageKeyBuilder.ValidateStorageKey(fullKey);
                MediaStorageKeyBuilder.ValidateStorageKey(thumbKey);

                await using var fullStream = new MemoryStream(photo.FullBytes, writable: false);
                var fullUpload = await provider.UploadAsync(
                    new MediaStorageUploadRequest(
                        TenantSlug: normalizedSlug,
                        Folder: "reviews",
                        FileName: $"{photoId:N}{photo.FileExtension}",
                        ContentType: photo.ContentType,
                        Content: fullStream,
                        ExplicitStorageKey: fullKey),
                    cancellationToken);
                uploadedKeys.Add(fullUpload.StorageKey);

                await using var thumbStream = new MemoryStream(photo.ThumbnailBytes, writable: false);
                var thumbUpload = await provider.UploadAsync(
                    new MediaStorageUploadRequest(
                        TenantSlug: normalizedSlug,
                        Folder: "reviews",
                        FileName: $"{photoId:N}-thumb{photo.FileExtension}",
                        ContentType: photo.ContentType,
                        Content: thumbStream,
                        ExplicitStorageKey: thumbKey),
                    cancellationToken);
                uploadedKeys.Add(thumbUpload.StorageKey);

                artifacts.Add(new StoredReviewPhotoArtifact(
                    PhotoId: photoId,
                    StorageProvider: fullUpload.ProviderName,
                    StorageKey: fullUpload.StorageKey,
                    ThumbnailStorageKey: thumbUpload.StorageKey,
                    PublicUrl: fullUpload.PublicUrl,
                    ThumbnailUrl: thumbUpload.PublicUrl,
                    ContentType: photo.ContentType,
                    FileSizeBytes: photo.FullBytes.LongLength,
                    SortOrder: i,
                    ExifStripped: photo.ExifStripped));
            }

            return artifacts;
        }
        catch
        {
            foreach (var key in uploadedKeys)
            {
                await TryDeleteKeyAsync(provider, normalizedSlug, key, cancellationToken);
            }

            throw;
        }
    }

    public async Task DeletePhotoBlobsAsync(
        Tenant? tenant,
        IEnumerable<ReviewPhotoBlobRef> blobs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(blobs);

        if (tenant is null || string.IsNullOrWhiteSpace(tenant.Slug))
        {
            return;
        }

        var blobList = blobs.ToList();
        if (blobList.Count == 0)
        {
            return;
        }

        var normalizedSlug = tenant.Slug.Trim().ToLowerInvariant();
        var provider = _providerFactory.CreateProvider(ParseStorageConfig(tenant.ProviderConfigJson));

        foreach (var blob in blobList)
        {
            if (!string.IsNullOrWhiteSpace(blob.StorageKey))
            {
                await TryDeleteKeyAsync(provider, normalizedSlug, blob.StorageKey, cancellationToken);
            }

            if (!string.IsNullOrWhiteSpace(blob.ThumbnailStorageKey))
            {
                await TryDeleteKeyAsync(provider, normalizedSlug, blob.ThumbnailStorageKey, cancellationToken);
            }
        }
    }

    private async Task TryDeleteKeyAsync(
        IMediaStorageProvider provider,
        string normalizedSlug,
        string storageKey,
        CancellationToken cancellationToken)
    {
        var expectedPrefix = $"tenants/{normalizedSlug}/reviews/";
        if (!storageKey.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await provider.DeleteAsync(storageKey, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPhotoBlobDeleteFailed(_logger, storageKey, normalizedSlug, ex);
        }
    }

    private static TenantStorageConfig? ParseStorageConfig(string? providerConfigJson)
    {
        if (string.IsNullOrWhiteSpace(providerConfigJson))
        {
            return null;
        }

        try
        {
            var root = JsonNode.Parse(providerConfigJson) as JsonObject;
            var storageNode = root?[StorageJsonSection];
            return storageNode?.Deserialize<TenantStorageConfig>();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort deletion of review photo blob {StorageKey} for tenant {TenantSlug} failed.")]
    private static partial void LogPhotoBlobDeleteFailed(ILogger logger, string storageKey, string tenantSlug, Exception ex);
}
