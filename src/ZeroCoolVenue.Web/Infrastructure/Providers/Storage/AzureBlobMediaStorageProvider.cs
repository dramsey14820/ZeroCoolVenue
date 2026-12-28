using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Storage;

public sealed class AzureBlobMediaStorageProvider : IMediaStorageProvider
{
    private readonly BlobContainerClient _containerClient;
    private readonly string? _publicBaseUrl;

    public AzureBlobMediaStorageProvider(
        string connectionString,
        string containerName,
        string? publicBaseUrl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);

        _containerClient = new BlobContainerClient(connectionString, containerName);
        _publicBaseUrl = string.IsNullOrWhiteSpace(publicBaseUrl)
            ? null
            : publicBaseUrl.TrimEnd('/');
    }

    public string ProviderName => MediaStorageProviders.AzureBlob;

    public async Task<MediaStorageUploadResult> UploadAsync(
        MediaStorageUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Content);

        var storageKey = !string.IsNullOrWhiteSpace(request.ExplicitStorageKey)
            ? request.ExplicitStorageKey
            : MediaStorageKeyBuilder.BuildTenantKey(request.TenantSlug, request.Folder, request.FileName);
        MediaStorageKeyBuilder.ValidateStorageKey(storageKey);
        var blobClient = _containerClient.GetBlobClient(storageKey);

        var uploadOptions = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = request.ContentType
            }
        };

        await blobClient.UploadAsync(request.Content, uploadOptions, cancellationToken);

        var publicUrl = _publicBaseUrl is not null
            ? $"{_publicBaseUrl}/{storageKey}"
            : blobClient.Uri.ToString();

        return new MediaStorageUploadResult(ProviderName, storageKey, publicUrl);
    }

    public async Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        MediaStorageKeyBuilder.ValidateStorageKey(storageKey);

        var blobClient = _containerClient.GetBlobClient(storageKey);
        await blobClient.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
    }
}
