using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Storage;

public sealed class MediaStorageProviderFactory : IMediaStorageProviderFactory
{
    public const string SecretProtectorPurpose = "ZeroCoolVenue.TenantStorageSecrets.v1";

    private readonly MediaStorageOptions _options;
    private readonly IWebHostEnvironment _environment;
    private readonly IDataProtector _protector;

    public MediaStorageProviderFactory(
        IOptions<MediaStorageOptions> options,
        IWebHostEnvironment environment,
        IDataProtectionProvider dataProtectionProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);

        _options = options.Value;
        _environment = environment;
        _protector = dataProtectionProvider.CreateProtector(SecretProtectorPurpose);
    }

    public IMediaStorageProvider CreateProvider(TenantStorageConfig? tenantConfig)
    {
        var providerName = string.IsNullOrWhiteSpace(tenantConfig?.Provider)
            ? _options.DefaultProvider
            : tenantConfig.Provider.Trim();

        return providerName switch
        {
            MediaStorageProviders.LocalDisk => CreateLocalDiskProvider(),
            MediaStorageProviders.AzureBlob => CreateAzureBlobProvider(tenantConfig),
            MediaStorageProviders.AwsS3 => CreateAwsS3Provider(tenantConfig),
            MediaStorageProviders.CloudflareR2 => CreateCloudflareR2Provider(tenantConfig),
            _ => throw new ArgumentException($"Unsupported media storage provider '{providerName}'.", nameof(tenantConfig))
        };
    }

    private LocalDiskMediaStorageProvider CreateLocalDiskProvider()
    {
        var rootPath = Path.IsPathRooted(_options.LocalRootPath)
            ? _options.LocalRootPath
            : Path.Combine(_environment.ContentRootPath, _options.LocalRootPath);

        return new LocalDiskMediaStorageProvider(rootPath, _options.LocalPublicBaseUrl);
    }

    private AzureBlobMediaStorageProvider CreateAzureBlobProvider(TenantStorageConfig? config)
    {
        if (config is null ||
            string.IsNullOrWhiteSpace(config.BucketOrContainerName) ||
            string.IsNullOrWhiteSpace(config.ProtectedAccessKey))
        {
            throw new InvalidOperationException("AzureBlob storage provider requires a container name and connection string.");
        }

        var connectionString = _protector.Unprotect(config.ProtectedAccessKey);
        return new AzureBlobMediaStorageProvider(
            connectionString,
            config.BucketOrContainerName,
            config.PublicBaseUrl);
    }

    private S3CompatibleMediaStorageProvider CreateAwsS3Provider(TenantStorageConfig? config)
    {
        if (config is null ||
            string.IsNullOrWhiteSpace(config.BucketOrContainerName) ||
            string.IsNullOrWhiteSpace(config.ProtectedAccessKey) ||
            string.IsNullOrWhiteSpace(config.ProtectedSecretKey))
        {
            throw new InvalidOperationException("AwsS3 storage provider requires a bucket name, access key, and secret key.");
        }

        var accessKey = _protector.Unprotect(config.ProtectedAccessKey);
        var secretKey = _protector.Unprotect(config.ProtectedSecretKey);

        return new S3CompatibleMediaStorageProvider(
            providerName: MediaStorageProviders.AwsS3,
            bucketName: config.BucketOrContainerName,
            accessKey: accessKey,
            secretKey: secretKey,
            region: config.Region,
            serviceUrl: config.EndpointOrAccountId,
            publicBaseUrl: config.PublicBaseUrl);
    }

    private S3CompatibleMediaStorageProvider CreateCloudflareR2Provider(TenantStorageConfig? config)
    {
        if (config is null ||
            string.IsNullOrWhiteSpace(config.BucketOrContainerName) ||
            string.IsNullOrWhiteSpace(config.EndpointOrAccountId) ||
            string.IsNullOrWhiteSpace(config.ProtectedAccessKey) ||
            string.IsNullOrWhiteSpace(config.ProtectedSecretKey))
        {
            throw new InvalidOperationException("CloudflareR2 storage provider requires a bucket name, account ID, access key, and secret key.");
        }

        var accessKey = _protector.Unprotect(config.ProtectedAccessKey);
        var secretKey = _protector.Unprotect(config.ProtectedSecretKey);
        var endpoint = config.EndpointOrAccountId.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? config.EndpointOrAccountId
            : $"https://{config.EndpointOrAccountId.Trim()}.r2.cloudflarestorage.com";

        return new S3CompatibleMediaStorageProvider(
            providerName: MediaStorageProviders.CloudflareR2,
            bucketName: config.BucketOrContainerName,
            accessKey: accessKey,
            secretKey: secretKey,
            region: string.IsNullOrWhiteSpace(config.Region) ? "auto" : config.Region,
            serviceUrl: endpoint,
            publicBaseUrl: config.PublicBaseUrl);
    }
}
