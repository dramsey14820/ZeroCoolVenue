using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Gallery;

public sealed partial class GalleryMediaService : IGalleryMediaService
{
    private const string StorageJsonSection = "Storage";

    private static readonly Dictionary<string, (string MediaType, string[] Extensions)> AllowedMimeTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = ("Image", [".jpg", ".jpeg"]),
            ["image/png"] = ("Image", [".png"]),
            ["image/webp"] = ("Image", [".webp"]),
            ["image/avif"] = ("Image", [".avif"]),
            ["video/mp4"] = ("Video", [".mp4"]),
            ["video/webm"] = ("Video", [".webm"])
        };

    private static readonly HashSet<string> SupportedProviders = new(StringComparer.Ordinal)
    {
        MediaStorageProviders.LocalDisk,
        MediaStorageProviders.AzureBlob,
        MediaStorageProviders.AwsS3,
        MediaStorageProviders.CloudflareR2
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly IMediaStorageProviderFactory _providerFactory;
    private readonly MediaStorageOptions _storageOptions;
    private readonly IDataProtector _protector;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GalleryMediaService> _logger;

    public GalleryMediaService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        IMediaStorageProviderFactory providerFactory,
        IOptions<MediaStorageOptions> storageOptions,
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider timeProvider,
        ILogger<GalleryMediaService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(providerFactory);
        ArgumentNullException.ThrowIfNull(storageOptions);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _providerFactory = providerFactory;
        _storageOptions = storageOptions.Value;
        _protector = dataProtectionProvider.CreateProtector(MediaStorageProviderFactory.SecretProtectorPurpose);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetPublishedGalleryAsync(
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return GalleryResult.Fail<IReadOnlyList<GalleryMediaItemResponse>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.GalleryMedia
            .AsNoTracking()
            .Where(m => m.IsPublished);

        if (!string.IsNullOrWhiteSpace(category))
        {
            var normalizedCategory = category.Trim();
            query = query.Where(m => m.Category == normalizedCategory);
        }

        var entities = await query.ToListAsync(cancellationToken);
        IReadOnlyList<GalleryMediaItemResponse> items = entities
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.CreatedAtUtc)
            .Select(MapItem)
            .ToList();

        return GalleryResult.Ok(items);
    }

    public async Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetAdminGalleryAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return GalleryResult.Fail<IReadOnlyList<GalleryMediaItemResponse>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entities = await dbContext.GalleryMedia
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        IReadOnlyList<GalleryMediaItemResponse> items = entities
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.CreatedAtUtc)
            .Select(MapItem)
            .ToList();

        return GalleryResult.Ok(items);
    }

    public async Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetTenantGalleryAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenantExists = await dbContext.Tenants
            .AsNoTracking()
            .AnyAsync(t => t.Id == tenantId, cancellationToken);

        if (!tenantExists)
        {
            return GalleryResult.Fail<IReadOnlyList<GalleryMediaItemResponse>>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var entities = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        IReadOnlyList<GalleryMediaItemResponse> items = entities
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.CreatedAtUtc)
            .Select(MapItem)
            .ToList();

        return GalleryResult.Ok(items);
    }

    public async Task<GalleryResult<GalleryMediaItemResponse>> UploadMediaAsync(
        UploadGalleryMediaRequest request,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(content);

        Tenant? tenant;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        }

        if (tenant is null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        return await UploadForTenantAsync(tenant, request, content, cancellationToken);
    }

    public async Task<GalleryResult<GalleryMediaItemResponse>> UploadTenantMediaAsync(
        Guid tenantId,
        UploadGalleryMediaRequest request,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(content);

        Tenant? tenant;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await dbContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        }

        if (tenant is null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        return await UploadForTenantAsync(tenant, request, content, cancellationToken);
    }

    private async Task<GalleryResult<GalleryMediaItemResponse>> UploadForTenantAsync(
        Tenant tenant,
        UploadGalleryMediaRequest request,
        Stream content,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateUploadRequest(request, content, out var mediaType);
        if (validationError is not null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        var tenantStorageConfig = ParseStorageConfig(tenant.ProviderConfigJson);
        var provider = _providerFactory.CreateProvider(tenantStorageConfig);
        var folder = string.Equals(request.Category.Trim(), "Homepage", StringComparison.OrdinalIgnoreCase)
            ? "homepage"
            : "gallery";

        var uploadResult = await provider.UploadAsync(
            new MediaStorageUploadRequest(
                TenantSlug: tenant.Slug,
                Folder: folder,
                FileName: request.FileName,
                ContentType: request.ContentType.Trim(),
                Content: content),
            cancellationToken);

        var entity = new GalleryMedia
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Title = request.Title.Trim(),
            Category = request.Category.Trim(),
            MediaType = mediaType,
            StorageProvider = uploadResult.ProviderName,
            StorageKey = uploadResult.StorageKey,
            PublicUrl = uploadResult.PublicUrl,
            ThumbnailUrl = null,
            AltText = request.AltText.Trim(),
            SortOrder = request.SortOrder,
            IsPublished = request.IsPublished,
            CreatedAtUtc = _timeProvider.GetUtcNow()
        };

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        dbContext.GalleryMedia.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        LogMediaUploaded(_logger, entity.Id, tenant.Slug, entity.StorageProvider);

        return GalleryResult.Ok(MapItem(entity), StatusCodes.Status201Created);
    }

    public async Task<GalleryResult<GalleryMediaItemResponse>> UpdateMediaAsync(
        Guid mediaId,
        UpdateGalleryMediaRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.TenantId.HasValue)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not resolved.");
        }

        var validationError = ValidateMetadata(request.Title, request.Category, request.AltText);
        if (validationError is not null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.GalleryMedia
            .SingleOrDefaultAsync(m => m.Id == mediaId, cancellationToken);

        if (entity is null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(
                StatusCodes.Status404NotFound,
                "Gallery media item was not found.");
        }

        entity.Title = request.Title.Trim();
        entity.Category = request.Category.Trim();
        entity.AltText = request.AltText.Trim();
        entity.SortOrder = request.SortOrder;
        entity.IsPublished = request.IsPublished;

        await dbContext.SaveChangesAsync(cancellationToken);

        return GalleryResult.Ok(MapItem(entity));
    }

    public async Task<GalleryResult> DeleteMediaAsync(
        Guid mediaId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        if (tenant is null)
        {
            return GalleryResult.Fail(StatusCodes.Status404NotFound, "Active venue tenant was not found.");
        }

        var entity = await dbContext.GalleryMedia
            .SingleOrDefaultAsync(m => m.Id == mediaId, cancellationToken);

        if (entity is null)
        {
            return GalleryResult.Fail(StatusCodes.Status404NotFound, "Gallery media item was not found.");
        }

        var expectedPrefix = $"tenants/{tenant.Slug}/";
        if (!entity.StorageKey.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return GalleryResult.Fail(StatusCodes.Status403Forbidden, "Storage key does not match the active tenant prefix.");
        }

        var tenantStorageConfig = ParseStorageConfig(tenant.ProviderConfigJson);
        var provider = string.Equals(entity.StorageProvider, MediaStorageProviders.LocalDisk, StringComparison.Ordinal)
            ? _providerFactory.CreateProvider(new TenantStorageConfig(MediaStorageProviders.LocalDisk))
            : _providerFactory.CreateProvider(tenantStorageConfig);

        await provider.DeleteAsync(entity.StorageKey, cancellationToken);

        dbContext.GalleryMedia.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        LogMediaDeleted(_logger, entity.Id, entity.StorageKey, tenant.Slug);

        return GalleryResult.Ok(StatusCodes.Status204NoContent);
    }

    public async Task<GalleryResult<StorageProviderConfigResponse>> GetStorageConfigAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        if (tenant is null)
        {
            return GalleryResult.Fail<StorageProviderConfigResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var storageConfig = ParseStorageConfig(tenant.ProviderConfigJson);
        return GalleryResult.Ok(MapStorageConfig(storageConfig));
    }

    public async Task<GalleryResult<StorageProviderConfigResponse>> UpdateStorageConfigAsync(
        UpdateStorageProviderConfigRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: false, cancellationToken);
        if (tenant is null)
        {
            return GalleryResult.Fail<StorageProviderConfigResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var provider = request.Provider?.Trim() ?? string.Empty;
        if (!SupportedProviders.Contains(provider))
        {
            return GalleryResult.Fail<StorageProviderConfigResponse>(
                StatusCodes.Status400BadRequest,
                "Storage provider must be LocalDisk, AzureBlob, AwsS3, or CloudflareR2.");
        }

        if (!string.IsNullOrWhiteSpace(request.PublicBaseUrl) &&
            !IsSafePublicUrl(request.PublicBaseUrl.Trim()))
        {
            return GalleryResult.Fail<StorageProviderConfigResponse>(
                StatusCodes.Status400BadRequest,
                "PublicBaseUrl must be a relative '/' path or an 'https://' URL.");
        }

        var existing = ParseStorageConfig(tenant.ProviderConfigJson);
        var protectedAccessKey = !string.IsNullOrWhiteSpace(request.AccessKeyOrConnectionString)
            ? _protector.Protect(request.AccessKeyOrConnectionString.Trim())
            : existing?.ProtectedAccessKey;

        var protectedSecretKey = !string.IsNullOrWhiteSpace(request.SecretAccessKey)
            ? _protector.Protect(request.SecretAccessKey.Trim())
            : existing?.ProtectedSecretKey;

        var bucketOrContainer = NormalizeOptional(request.BucketOrContainerName);
        var endpointOrAccountId = NormalizeOptional(request.EndpointOrAccountId);
        var region = NormalizeOptional(request.Region);
        var publicBaseUrl = NormalizeOptional(request.PublicBaseUrl);

        if (provider == MediaStorageProviders.AzureBlob &&
            (string.IsNullOrWhiteSpace(bucketOrContainer) || string.IsNullOrWhiteSpace(protectedAccessKey)))
        {
            return GalleryResult.Fail<StorageProviderConfigResponse>(
                StatusCodes.Status400BadRequest,
                "AzureBlob requires a container name and connection string.");
        }

        if (provider == MediaStorageProviders.AwsS3 &&
            (string.IsNullOrWhiteSpace(bucketOrContainer) ||
             string.IsNullOrWhiteSpace(protectedAccessKey) ||
             string.IsNullOrWhiteSpace(protectedSecretKey)))
        {
            return GalleryResult.Fail<StorageProviderConfigResponse>(
                StatusCodes.Status400BadRequest,
                "AwsS3 requires a bucket name, access key, and secret access key.");
        }

        if (provider == MediaStorageProviders.CloudflareR2 &&
            (string.IsNullOrWhiteSpace(bucketOrContainer) ||
             string.IsNullOrWhiteSpace(endpointOrAccountId) ||
             string.IsNullOrWhiteSpace(protectedAccessKey) ||
             string.IsNullOrWhiteSpace(protectedSecretKey)))
        {
            return GalleryResult.Fail<StorageProviderConfigResponse>(
                StatusCodes.Status400BadRequest,
                "CloudflareR2 requires a bucket name, account ID, access key, and secret access key.");
        }

        var updatedConfig = provider == MediaStorageProviders.LocalDisk
            ? new TenantStorageConfig(
                Provider: MediaStorageProviders.LocalDisk,
                PublicBaseUrl: publicBaseUrl ?? _storageOptions.LocalPublicBaseUrl)
            : new TenantStorageConfig(
                Provider: provider,
                BucketOrContainerName: bucketOrContainer,
                EndpointOrAccountId: endpointOrAccountId,
                Region: region,
                PublicBaseUrl: publicBaseUrl,
                ProtectedAccessKey: protectedAccessKey,
                ProtectedSecretKey: protectedSecretKey);

        tenant.ProviderConfigJson = MergeStorageConfigJson(tenant.ProviderConfigJson, updatedConfig);
        await dbContext.SaveChangesAsync(cancellationToken);

        LogStorageConfigUpdated(_logger, provider, tenant.Slug);

        return GalleryResult.Ok(MapStorageConfig(updatedConfig));
    }

    private async Task<Tenant?> GetActiveTenantAsync(
        AppDbContext dbContext,
        bool asNoTracking,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        var tenantId = _tenantContext.TenantId.Value;
        var query = asNoTracking
            ? dbContext.Tenants.AsNoTracking()
            : dbContext.Tenants;

        return await query.SingleOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
    }

    private string? ValidateUploadRequest(UploadGalleryMediaRequest request, Stream content, out string mediaType)
    {
        mediaType = "Image";

        var metadataError = ValidateMetadata(request.Title, request.Category, request.AltText);
        if (metadataError is not null)
        {
            return metadataError;
        }

        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            return "File name is required.";
        }

        if (string.IsNullOrWhiteSpace(request.ContentType) ||
            !AllowedMimeTypes.TryGetValue(request.ContentType.Trim(), out var mimeSpec))
        {
            return "Unsupported media content type.";
        }

        var extension = Path.GetExtension(request.FileName).ToLowerInvariant();
        if (string.IsNullOrEmpty(extension) || !mimeSpec.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return "File extension does not match the declared media content type.";
        }

        var effectiveSize = content.CanSeek ? Math.Max(request.FileSizeBytes, content.Length) : request.FileSizeBytes;
        if (effectiveSize <= 0)
        {
            return "Uploaded file cannot be empty.";
        }

        mediaType = mimeSpec.MediaType;
        var maxBytes = string.Equals(mediaType, "Video", StringComparison.Ordinal)
            ? _storageOptions.MaxVideoBytes
            : _storageOptions.MaxImageBytes;

        if (effectiveSize > maxBytes)
        {
            return $"File exceeds the maximum allowed size of {maxBytes} bytes.";
        }

        return null;
    }

    private static string? ValidateMetadata(string? title, string? category, string? altText)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 150)
        {
            return "Title is required and must be 150 characters or fewer.";
        }

        if (string.IsNullOrWhiteSpace(category) || category.Trim().Length > 60)
        {
            return "Category is required and must be 60 characters or fewer.";
        }

        if (altText is not null && altText.Trim().Length > 250)
        {
            return "AltText must be 250 characters or fewer.";
        }

        return null;
    }

    private static bool IsSafePublicUrl(string url)
    {
        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
               string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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

    private static string MergeStorageConfigJson(string? existingJson, TenantStorageConfig storageConfig)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(string.IsNullOrWhiteSpace(existingJson) ? "{}" : existingJson) as JsonObject
                ?? new JsonObject();
        }
        catch (JsonException)
        {
            root = new JsonObject();
        }

        root[StorageJsonSection] = JsonSerializer.SerializeToNode(storageConfig);
        return root.ToJsonString();
    }

    private StorageProviderConfigResponse MapStorageConfig(TenantStorageConfig? config)
    {
        if (config is null)
        {
            return new StorageProviderConfigResponse(
                Provider: _storageOptions.DefaultProvider,
                BucketOrContainerName: null,
                EndpointOrAccountId: null,
                Region: null,
                PublicBaseUrl: _storageOptions.LocalPublicBaseUrl,
                HasCredentials: false);
        }

        var hasCredentials = config.Provider switch
        {
            MediaStorageProviders.AzureBlob => !string.IsNullOrWhiteSpace(config.ProtectedAccessKey),
            MediaStorageProviders.AwsS3 or MediaStorageProviders.CloudflareR2 =>
                !string.IsNullOrWhiteSpace(config.ProtectedAccessKey) &&
                !string.IsNullOrWhiteSpace(config.ProtectedSecretKey),
            _ => false
        };

        return new StorageProviderConfigResponse(
            Provider: config.Provider,
            BucketOrContainerName: config.BucketOrContainerName,
            EndpointOrAccountId: config.EndpointOrAccountId,
            Region: config.Region,
            PublicBaseUrl: config.PublicBaseUrl,
            HasCredentials: hasCredentials);
    }

    private static GalleryMediaItemResponse MapItem(GalleryMedia entity) =>
        new(
            Id: entity.Id,
            Title: entity.Title,
            Category: entity.Category,
            MediaType: entity.MediaType,
            StorageProvider: entity.StorageProvider,
            StorageKey: entity.StorageKey,
            PublicUrl: entity.PublicUrl,
            ThumbnailUrl: entity.ThumbnailUrl,
            AltText: entity.AltText,
            SortOrder: entity.SortOrder,
            IsPublished: entity.IsPublished,
            CreatedAtUtc: entity.CreatedAtUtc);

    [LoggerMessage(Level = LogLevel.Information, Message = "Uploaded gallery media {MediaId} for tenant {TenantSlug} using provider {Provider}")]
    private static partial void LogMediaUploaded(ILogger logger, Guid mediaId, string tenantSlug, string provider);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted gallery media {MediaId} ({StorageKey}) for tenant {TenantSlug}")]
    private static partial void LogMediaDeleted(ILogger logger, Guid mediaId, string storageKey, string tenantSlug);

    [LoggerMessage(Level = LogLevel.Information, Message = "Updated storage provider configuration to {Provider} for tenant {TenantSlug}")]
    private static partial void LogStorageConfigUpdated(ILogger logger, string provider, string tenantSlug);
}
