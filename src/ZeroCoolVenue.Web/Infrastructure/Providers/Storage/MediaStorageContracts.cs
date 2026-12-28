using System.Text.RegularExpressions;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Storage;

public sealed record MediaStorageUploadRequest(
    string TenantSlug,
    string Folder,
    string FileName,
    string ContentType,
    Stream Content,
    string? ExplicitStorageKey = null);

public sealed record MediaStorageUploadResult(
    string ProviderName,
    string StorageKey,
    string PublicUrl);

public sealed record TenantStorageConfig(
    string Provider,
    string? BucketOrContainerName = null,
    string? EndpointOrAccountId = null,
    string? Region = null,
    string? PublicBaseUrl = null,
    string? ProtectedAccessKey = null,
    string? ProtectedSecretKey = null);

public sealed class MediaStorageOptions
{
    public const string SectionName = "MediaStorage";

    public string DefaultProvider { get; set; } = "LocalDisk";
    public string LocalRootPath { get; set; } = "wwwroot/uploads";
    public string LocalPublicBaseUrl { get; set; } = "/uploads";
    public long MaxImageBytes { get; set; } = 10 * 1024 * 1024;
    public long MaxVideoBytes { get; set; } = 50 * 1024 * 1024;
}

public interface IMediaStorageProvider
{
    string ProviderName { get; }
    Task<MediaStorageUploadResult> UploadAsync(MediaStorageUploadRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default);
}

public interface IMediaStorageProviderFactory
{
    IMediaStorageProvider CreateProvider(TenantStorageConfig? tenantConfig);
}

public static partial class MediaStorageKeyBuilder
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".webp",
        ".avif",
        ".mp4",
        ".webm"
    };

    public static string BuildTenantKey(string tenantSlug, string folder, string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var normalizedSlug = tenantSlug.Trim().ToLowerInvariant();
        var normalizedFolder = folder.Trim().ToLowerInvariant();

        if (!SegmentPattern().IsMatch(normalizedSlug))
        {
            throw new ArgumentException("Tenant slug contains invalid characters.", nameof(tenantSlug));
        }

        if (!SegmentPattern().IsMatch(normalizedFolder))
        {
            throw new ArgumentException("Storage folder contains invalid characters.", nameof(folder));
        }

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (string.IsNullOrEmpty(ext) || !AllowedExtensions.Contains(ext))
        {
            throw new ArgumentException("Unsupported media file extension.", nameof(fileName));
        }

        return $"tenants/{normalizedSlug}/{normalizedFolder}/{Guid.NewGuid():N}{ext}";
    }

    public static string BuildVendorKey(Guid vendorAccountId, string folder, string fileName)
    {
        if (vendorAccountId == Guid.Empty)
        {
            throw new ArgumentException("VendorAccountId must not be empty.", nameof(vendorAccountId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var normalizedFolder = folder.Trim().ToLowerInvariant();
        if (!SegmentPattern().IsMatch(normalizedFolder))
        {
            throw new ArgumentException("Storage folder contains invalid characters.", nameof(folder));
        }

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (string.IsNullOrEmpty(ext) || !AllowedExtensions.Contains(ext))
        {
            throw new ArgumentException("Unsupported media file extension.", nameof(fileName));
        }

        return $"vendors/{vendorAccountId:N}/{normalizedFolder}/{Guid.NewGuid():N}{ext}";
    }

    public static void ValidateStorageKey(string storageKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);

        var hasValidPrefix = storageKey.StartsWith("tenants/", StringComparison.Ordinal)
            || storageKey.StartsWith("vendors/", StringComparison.Ordinal);

        if (storageKey.StartsWith('/') ||
            storageKey.Contains('\\', StringComparison.Ordinal) ||
            storageKey.Contains("..", StringComparison.Ordinal) ||
            !hasValidPrefix)
        {
            throw new ArgumentException("Invalid storage key.", nameof(storageKey));
        }
    }

    [GeneratedRegex("^[a-z0-9-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SegmentPattern();
}
