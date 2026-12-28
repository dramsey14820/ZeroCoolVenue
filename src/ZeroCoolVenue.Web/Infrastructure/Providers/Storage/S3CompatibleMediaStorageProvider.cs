using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Storage;

public sealed class S3CompatibleMediaStorageProvider : IMediaStorageProvider
{
    private readonly string _providerName;
    private readonly string _bucketName;
    private readonly string _accessKey;
    private readonly string _secretKey;
    private readonly string? _region;
    private readonly string? _serviceUrl;
    private readonly string? _publicBaseUrl;
    private readonly bool _isCloudflareR2;

    public S3CompatibleMediaStorageProvider(
        string providerName,
        string bucketName,
        string accessKey,
        string secretKey,
        string? region = null,
        string? serviceUrl = null,
        string? publicBaseUrl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(bucketName);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretKey);

        _providerName = providerName;
        _bucketName = bucketName;
        _accessKey = accessKey;
        _secretKey = secretKey;
        _region = string.IsNullOrWhiteSpace(region) ? "us-east-1" : region.Trim();
        _serviceUrl = string.IsNullOrWhiteSpace(serviceUrl) ? null : serviceUrl.Trim();
        _publicBaseUrl = string.IsNullOrWhiteSpace(publicBaseUrl) ? null : publicBaseUrl.TrimEnd('/');
        _isCloudflareR2 = string.Equals(providerName, MediaStorageProviders.CloudflareR2, StringComparison.Ordinal);
    }

    public string ProviderName => _providerName;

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

        using var client = CreateClient();
        var putRequest = new PutObjectRequest
        {
            BucketName = _bucketName,
            Key = storageKey,
            InputStream = request.Content,
            ContentType = request.ContentType,
            AutoCloseStream = false,
            DisablePayloadSigning = _isCloudflareR2
        };

        await client.PutObjectAsync(putRequest, cancellationToken);

        var publicUrl = _publicBaseUrl is not null
            ? $"{_publicBaseUrl}/{storageKey}"
            : _serviceUrl is not null
                ? $"{_serviceUrl.TrimEnd('/')}/{_bucketName}/{storageKey}"
                : $"https://{_bucketName}.s3.{_region}.amazonaws.com/{storageKey}";

        return new MediaStorageUploadResult(ProviderName, storageKey, publicUrl);
    }

    public async Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        MediaStorageKeyBuilder.ValidateStorageKey(storageKey);

        using var client = CreateClient();
        var deleteRequest = new DeleteObjectRequest
        {
            BucketName = _bucketName,
            Key = storageKey
        };

        await client.DeleteObjectAsync(deleteRequest, cancellationToken);
    }

    private AmazonS3Client CreateClient()
    {
        var credentials = new BasicAWSCredentials(_accessKey, _secretKey);
        var config = new AmazonS3Config
        {
            ForcePathStyle = _isCloudflareR2 || _serviceUrl is not null
        };

        if (_serviceUrl is not null)
        {
            config.ServiceURL = _serviceUrl;
        }
        else
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(_region);
        }

        return new AmazonS3Client(credentials, config);
    }
}
