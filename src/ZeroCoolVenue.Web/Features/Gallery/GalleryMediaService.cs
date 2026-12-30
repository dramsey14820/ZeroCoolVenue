using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Gallery;

public sealed partial class GalleryMediaService : IGalleryMediaService
{
    private const string StorageJsonSection = "Storage";
    private const int MaxUrlLength = 1000;

    private static readonly Dictionary<string, (string MediaType, string[] Extensions)> AllowedMimeTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = (MediaTypes.Image, [".jpg", ".jpeg"]),
            ["image/png"] = (MediaTypes.Image, [".png"]),
            ["image/webp"] = (MediaTypes.Image, [".webp"]),
            ["image/avif"] = (MediaTypes.Image, [".avif"]),
            ["video/mp4"] = (MediaTypes.Video, [".mp4"]),
            ["video/webm"] = (MediaTypes.Video, [".webm"])
        };

    private static readonly Dictionary<string, string[]> AllowedPosterMimeTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = [".jpg", ".jpeg"],
            ["image/png"] = [".png"],
            ["image/webp"] = [".webp"],
            ["image/avif"] = [".avif"]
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
    private readonly ISitePreviewContext? _sitePreviewContext;

    public GalleryMediaService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        IMediaStorageProviderFactory providerFactory,
        IOptions<MediaStorageOptions> storageOptions,
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider timeProvider,
        ILogger<GalleryMediaService> logger,
        ISitePreviewContext? sitePreviewContext = null)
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
        _sitePreviewContext = sitePreviewContext;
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

        if (_sitePreviewContext is { IsPreviewActive: true, DraftSnapshot.MediaStates: { Count: > 0 } draftStates })
        {
            var allEntities = await dbContext.GalleryMedia
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var stateById = draftStates.ToDictionary(s => s.MediaId);
            var normalizedCategoryFilter = string.IsNullOrWhiteSpace(category) ? null : category.Trim();

            var previewItems = allEntities
                .Select(entity =>
                {
                    var mapped = MapItem(entity);
                    if (stateById.TryGetValue(entity.Id, out var overlay))
                    {
                        mapped = mapped with
                        {
                            Title = overlay.Title,
                            Category = overlay.Category,
                            AltText = overlay.AltText,
                            SortOrder = overlay.SortOrder,
                            IsPublished = overlay.IsPublished,
                            UsageScope = overlay.UsageScope
                        };
                    }

                    return mapped;
                })
                .Where(m => m.IsPublished
                    && (string.Equals(m.UsageScope, MediaUsageScopes.Gallery, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(m.UsageScope, MediaUsageScopes.Both, StringComparison.OrdinalIgnoreCase))
                    && (normalizedCategoryFilter is null
                        || string.Equals(m.Category, normalizedCategoryFilter, StringComparison.Ordinal)))
                .OrderBy(m => m.SortOrder)
                .ThenBy(m => m.CreatedAtUtc)
                .ToList();

            return GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>(previewItems);
        }

        var query = dbContext.GalleryMedia
            .AsNoTracking()
            .Where(m => m.IsPublished
                && (m.UsageScope == MediaUsageScopes.Gallery || m.UsageScope == MediaUsageScopes.Both));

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

    public Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> QueryAdminMediaAsync(
        MediaLibraryFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(GalleryResult.Fail<IReadOnlyList<GalleryMediaItemResponse>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not resolved."));
        }

        return QueryMediaForTenantCoreAsync(_tenantContext.TenantId.Value, filter, verifyTenantExists: false, cancellationToken);
    }

    public Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> QueryTenantMediaAsync(
        Guid tenantId,
        MediaLibraryFilter? filter = null,
        CancellationToken cancellationToken = default) =>
        QueryMediaForTenantCoreAsync(tenantId, filter, verifyTenantExists: true, cancellationToken);

    private async Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> QueryMediaForTenantCoreAsync(
        Guid tenantId,
        MediaLibraryFilter? filter,
        bool verifyTenantExists,
        CancellationToken cancellationToken)
    {
        string? normalizedScope = null;
        if (!string.IsNullOrWhiteSpace(filter?.UsageScope))
        {
            if (!TryNormalizeUsageScope(filter.UsageScope, out normalizedScope))
            {
                return GalleryResult.Fail<IReadOnlyList<GalleryMediaItemResponse>>(
                    StatusCodes.Status400BadRequest,
                    "UsageScope must be Gallery, CmsAsset, or Both.");
            }
        }

        string? normalizedMediaType = null;
        if (!string.IsNullOrWhiteSpace(filter?.MediaType))
        {
            if (!TryNormalizeMediaType(filter.MediaType, out normalizedMediaType))
            {
                return GalleryResult.Fail<IReadOnlyList<GalleryMediaItemResponse>>(
                    StatusCodes.Status400BadRequest,
                    "MediaType must be Image or Video.");
            }
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (verifyTenantExists)
        {
            var tenantExists = await dbContext.Tenants
                .AsNoTracking()
                .AnyAsync(t => t.Id == tenantId, cancellationToken);
            if (!tenantExists)
            {
                return GalleryResult.Fail<IReadOnlyList<GalleryMediaItemResponse>>(
                    StatusCodes.Status404NotFound,
                    "Venue tenant was not found.");
            }
        }

        IQueryable<GalleryMedia> query = dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.TenantId == tenantId);

        if (normalizedScope == MediaUsageScopes.Gallery)
        {
            query = query.Where(m => m.UsageScope == MediaUsageScopes.Gallery || m.UsageScope == MediaUsageScopes.Both);
        }
        else if (normalizedScope == MediaUsageScopes.CmsAsset)
        {
            query = query.Where(m => m.UsageScope == MediaUsageScopes.CmsAsset || m.UsageScope == MediaUsageScopes.Both);
        }
        else if (normalizedScope == MediaUsageScopes.Both)
        {
            query = query.Where(m => m.UsageScope == MediaUsageScopes.Both);
        }
        else if (normalizedScope == MediaUsageScopes.EventSheet)
        {
            query = query.Where(m => m.UsageScope == MediaUsageScopes.EventSheet);
        }

        if (normalizedMediaType is not null)
        {
            query = query.Where(m => m.MediaType == normalizedMediaType);
        }

        var entities = await query.ToListAsync(cancellationToken);
        IEnumerable<GalleryMedia> filtered = entities;

        var categoryFilter = NormalizeOptional(filter?.Category);
        if (categoryFilter is not null)
        {
            filtered = filtered.Where(m => string.Equals(m.Category, categoryFilter, StringComparison.OrdinalIgnoreCase));
        }

        var searchFilter = NormalizeOptional(filter?.Search);
        if (searchFilter is not null)
        {
            filtered = filtered.Where(m =>
                m.Title.Contains(searchFilter, StringComparison.OrdinalIgnoreCase)
                || m.AltText.Contains(searchFilter, StringComparison.OrdinalIgnoreCase)
                || m.Category.Contains(searchFilter, StringComparison.OrdinalIgnoreCase));
        }

        IReadOnlyList<GalleryMediaItemResponse> items = filtered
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

    public Task<GalleryResult<GalleryMediaItemResponse>> UploadMediaAsync(
        UploadGalleryMediaRequest request,
        Stream content,
        CancellationToken cancellationToken = default) =>
        UploadMediaWithPosterAsync(request, content, posterRequest: null, posterContent: null, cancellationToken);

    public async Task<GalleryResult<GalleryMediaItemResponse>> UploadMediaWithPosterAsync(
        UploadGalleryMediaRequest request,
        Stream content,
        UploadMediaPosterRequest? posterRequest,
        Stream? posterContent,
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

        return await UploadForTenantAsync(tenant, request, content, posterRequest, posterContent, cancellationToken);
    }

    public Task<GalleryResult<GalleryMediaItemResponse>> UploadTenantMediaAsync(
        Guid tenantId,
        UploadGalleryMediaRequest request,
        Stream content,
        CancellationToken cancellationToken = default) =>
        UploadTenantMediaWithPosterAsync(tenantId, request, content, posterRequest: null, posterContent: null, cancellationToken);

    public async Task<GalleryResult<GalleryMediaItemResponse>> UploadTenantMediaWithPosterAsync(
        Guid tenantId,
        UploadGalleryMediaRequest request,
        Stream content,
        UploadMediaPosterRequest? posterRequest,
        Stream? posterContent,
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

        return await UploadForTenantAsync(tenant, request, content, posterRequest, posterContent, cancellationToken);
    }

    public async Task<GalleryResult<GalleryMediaItemResponse>> CreateVideoEmbedAsync(
        CreateVideoEmbedRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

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

        return await CreateVideoEmbedForTenantAsync(tenant, request, cancellationToken);
    }

    public async Task<GalleryResult<GalleryMediaItemResponse>> CreateTenantVideoEmbedAsync(
        Guid tenantId,
        CreateVideoEmbedRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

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

        return await CreateVideoEmbedForTenantAsync(tenant, request, cancellationToken);
    }

    private async Task<GalleryResult<GalleryMediaItemResponse>> CreateVideoEmbedForTenantAsync(
        Tenant tenant,
        CreateVideoEmbedRequest request,
        CancellationToken cancellationToken)
    {
        var metadataError = ValidateMetadata(request.Title, request.Category, request.AltText);
        if (metadataError is not null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(StatusCodes.Status400BadRequest, metadataError);
        }

        if (!TryNormalizeUsageScope(request.UsageScope, out var normalizedScope))
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(
                StatusCodes.Status400BadRequest,
                "UsageScope must be Gallery, CmsAsset, or Both.");
        }

        if (!VideoEmbedUrlParser.TryParse(request.VideoUrl, out var parsed, out var embedError) || parsed is null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(
                StatusCodes.Status400BadRequest,
                embedError ?? "VideoUrl must be a valid https:// YouTube or Vimeo URL.");
        }

        var customThumbnail = NormalizeOptional(request.ThumbnailUrl);
        if (customThumbnail is not null && !IsSafePublicUrl(customThumbnail))
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(
                StatusCodes.Status400BadRequest,
                "ThumbnailUrl must be a relative '/' path or an 'https://' URL.");
        }

        var id = Guid.NewGuid();
        var entity = new GalleryMedia
        {
            Id = id,
            TenantId = tenant.Id,
            Title = request.Title.Trim(),
            Category = request.Category.Trim(),
            MediaType = MediaTypes.Video,
            StorageProvider = MediaStorageProviders.ExternalEmbed,
            StorageKey = $"tenants/{tenant.Slug}/embeds/{id:N}",
            PublicUrl = parsed.PublicUrl,
            ThumbnailUrl = customThumbnail ?? parsed.DefaultThumbnailUrl,
            AltText = request.AltText.Trim(),
            SortOrder = request.SortOrder,
            IsPublished = request.IsPublished,
            UsageScope = normalizedScope!,
            VideoProvider = parsed.VideoProvider,
            EmbedUrl = parsed.EmbedUrl,
            PosterStorageKey = null,
            CreatedAtUtc = _timeProvider.GetUtcNow()
        };

        await using var writeContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        writeContext.GalleryMedia.Add(entity);
        await writeContext.SaveChangesAsync(cancellationToken);

        LogVideoEmbedCreated(_logger, entity.Id, tenant.Slug, parsed.VideoProvider);

        return GalleryResult.Ok(MapItem(entity), StatusCodes.Status201Created);
    }

    public async Task<GalleryResult<GalleryMediaItemResponse>> UploadVideoPosterAsync(
        Guid mediaId,
        UploadMediaPosterRequest request,
        Stream posterContent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(posterContent);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        if (tenant is null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var entity = await dbContext.GalleryMedia
            .SingleOrDefaultAsync(m => m.Id == mediaId, cancellationToken);

        if (entity is null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(
                StatusCodes.Status404NotFound,
                "Gallery media item was not found.");
        }

        var posterError = ValidatePosterRequest(request, posterContent);
        if (posterError is not null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(StatusCodes.Status400BadRequest, posterError);
        }

        var signatureCheck = await MediaFileSignatureValidator.ValidateAndPrepareAsync(
            posterContent,
            request.ContentType.Trim(),
            cancellationToken);

        try
        {
            if (!signatureCheck.IsValid)
            {
                return GalleryResult.Fail<GalleryMediaItemResponse>(
                    StatusCodes.Status400BadRequest,
                    signatureCheck.ErrorMessage ?? "Poster image signature does not match content type.");
            }

            var tenantStorageConfig = ParseStorageConfig(tenant.ProviderConfigJson);
            var provider = _providerFactory.CreateProvider(tenantStorageConfig);

            var uploadResult = await provider.UploadAsync(
                new MediaStorageUploadRequest(
                    TenantSlug: tenant.Slug,
                    Folder: "posters",
                    FileName: request.FileName,
                    ContentType: request.ContentType.Trim(),
                    Content: signatureCheck.ReadableStream),
                cancellationToken);

            var previousPosterKey = entity.PosterStorageKey;
            entity.ThumbnailUrl = uploadResult.PublicUrl;
            entity.PosterStorageKey = uploadResult.StorageKey;

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                await TryDeleteStorageKeyAsync(provider, uploadResult.StorageKey, tenant.Slug, cancellationToken);
                throw;
            }

            if (!string.IsNullOrWhiteSpace(previousPosterKey)
                && !string.Equals(previousPosterKey, uploadResult.StorageKey, StringComparison.Ordinal))
            {
                await TryDeleteStorageKeyAsync(provider, previousPosterKey, tenant.Slug, cancellationToken);
            }

            return GalleryResult.Ok(MapItem(entity));
        }
        finally
        {
            if (signatureCheck.DisposeWrapper)
            {
                await signatureCheck.ReadableStream.DisposeAsync();
            }
        }
    }

    private async Task<GalleryResult<GalleryMediaItemResponse>> UploadForTenantAsync(
        Tenant tenant,
        UploadGalleryMediaRequest request,
        Stream content,
        UploadMediaPosterRequest? posterRequest,
        Stream? posterContent,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateUploadRequest(request, content, out var mediaType, out var normalizedScope);
        if (validationError is not null)
        {
            return GalleryResult.Fail<GalleryMediaItemResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        var hasPoster = posterRequest is not null || posterContent is not null;
        if (hasPoster)
        {
            if (posterRequest is null || posterContent is null)
            {
                return GalleryResult.Fail<GalleryMediaItemResponse>(
                    StatusCodes.Status400BadRequest,
                    "Poster metadata and content must both be provided.");
            }

            var posterError = ValidatePosterRequest(posterRequest, posterContent);
            if (posterError is not null)
            {
                return GalleryResult.Fail<GalleryMediaItemResponse>(StatusCodes.Status400BadRequest, posterError);
            }
        }

        var primarySignature = await MediaFileSignatureValidator.ValidateAndPrepareAsync(
            content,
            request.ContentType.Trim(),
            cancellationToken);

        ValidatedMediaStreamResult? posterSignature = null;
        try
        {
            if (!primarySignature.IsValid)
            {
                return GalleryResult.Fail<GalleryMediaItemResponse>(
                    StatusCodes.Status400BadRequest,
                    primarySignature.ErrorMessage ?? "File contents do not match the declared media content type.");
            }

            if (hasPoster)
            {
                posterSignature = await MediaFileSignatureValidator.ValidateAndPrepareAsync(
                    posterContent!,
                    posterRequest!.ContentType.Trim(),
                    cancellationToken);

                if (!posterSignature.IsValid)
                {
                    return GalleryResult.Fail<GalleryMediaItemResponse>(
                        StatusCodes.Status400BadRequest,
                        posterSignature.ErrorMessage ?? "Poster image contents do not match the declared content type.");
                }
            }

            var tenantStorageConfig = ParseStorageConfig(tenant.ProviderConfigJson);
            var provider = _providerFactory.CreateProvider(tenantStorageConfig);
            var folder = ResolveStorageFolder(request.Category, normalizedScope, mediaType);

            var uploadResult = await provider.UploadAsync(
                new MediaStorageUploadRequest(
                    TenantSlug: tenant.Slug,
                    Folder: folder,
                    FileName: request.FileName,
                    ContentType: request.ContentType.Trim(),
                    Content: primarySignature.ReadableStream),
                cancellationToken);

            MediaStorageUploadResult? posterUploadResult = null;
            if (hasPoster && posterSignature is not null)
            {
                try
                {
                    posterUploadResult = await provider.UploadAsync(
                        new MediaStorageUploadRequest(
                            TenantSlug: tenant.Slug,
                            Folder: "posters",
                            FileName: posterRequest!.FileName,
                            ContentType: posterRequest.ContentType.Trim(),
                            Content: posterSignature.ReadableStream),
                        cancellationToken);
                }
                catch
                {
                    await TryDeleteStorageKeyAsync(provider, uploadResult.StorageKey, tenant.Slug, cancellationToken);
                    throw;
                }
            }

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
                ThumbnailUrl = posterUploadResult?.PublicUrl ?? NormalizeOptional(request.ThumbnailUrl),
                AltText = request.AltText.Trim(),
                SortOrder = request.SortOrder,
                IsPublished = request.IsPublished,
                UsageScope = normalizedScope,
                VideoProvider = string.Equals(mediaType, MediaTypes.Video, StringComparison.Ordinal)
                    ? VideoProviders.Uploaded
                    : null,
                EmbedUrl = null,
                PosterStorageKey = posterUploadResult?.StorageKey,
                CreatedAtUtc = _timeProvider.GetUtcNow()
            };

            try
            {
                await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                dbContext.GalleryMedia.Add(entity);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                await TryDeleteStorageKeyAsync(provider, uploadResult.StorageKey, tenant.Slug, cancellationToken);
                if (posterUploadResult is not null)
                {
                    await TryDeleteStorageKeyAsync(provider, posterUploadResult.StorageKey, tenant.Slug, cancellationToken);
                }

                throw;
            }

            LogMediaUploaded(_logger, entity.Id, tenant.Slug, entity.StorageProvider);

            return GalleryResult.Ok(MapItem(entity), StatusCodes.Status201Created);
        }
        finally
        {
            if (primarySignature.DisposeWrapper)
            {
                await primarySignature.ReadableStream.DisposeAsync();
            }

            if (posterSignature is not null && posterSignature.DisposeWrapper)
            {
                await posterSignature.ReadableStream.DisposeAsync();
            }
        }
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

        string? normalizedScope = null;
        if (request.UsageScope is not null)
        {
            if (!TryNormalizeUsageScope(request.UsageScope, out normalizedScope))
            {
                return GalleryResult.Fail<GalleryMediaItemResponse>(
                    StatusCodes.Status400BadRequest,
                    "UsageScope must be Gallery, CmsAsset, or Both.");
            }
        }

        string? normalizedThumbnail = null;
        if (request.ThumbnailUrl is not null)
        {
            normalizedThumbnail = NormalizeOptional(request.ThumbnailUrl);
            if (normalizedThumbnail is not null && !IsSafePublicUrl(normalizedThumbnail))
            {
                return GalleryResult.Fail<GalleryMediaItemResponse>(
                    StatusCodes.Status400BadRequest,
                    "ThumbnailUrl must be a relative '/' path or an 'https://' URL.");
            }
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

        string? obsoletePosterKey = null;
        entity.Title = request.Title.Trim();
        entity.Category = request.Category.Trim();
        entity.AltText = request.AltText.Trim();
        entity.SortOrder = request.SortOrder;
        entity.IsPublished = request.IsPublished;

        if (normalizedScope is not null)
        {
            entity.UsageScope = normalizedScope;
        }

        if (request.ThumbnailUrl is not null)
        {
            if (!string.Equals(normalizedThumbnail, entity.ThumbnailUrl, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(entity.PosterStorageKey))
            {
                obsoletePosterKey = entity.PosterStorageKey;
                entity.PosterStorageKey = null;
            }

            entity.ThumbnailUrl = normalizedThumbnail;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (obsoletePosterKey is not null)
        {
            var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
            if (tenant is not null)
            {
                var provider = _providerFactory.CreateProvider(ParseStorageConfig(tenant.ProviderConfigJson));
                await TryDeleteStorageKeyAsync(provider, obsoletePosterKey, tenant.Slug, cancellationToken);
            }
        }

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
        var isExternalEmbed = string.Equals(
            entity.StorageProvider,
            MediaStorageProviders.ExternalEmbed,
            StringComparison.Ordinal);

        if (!isExternalEmbed && !entity.StorageKey.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return GalleryResult.Fail(StatusCodes.Status403Forbidden, "Storage key does not match the active tenant prefix.");
        }

        if (!string.IsNullOrWhiteSpace(entity.PosterStorageKey)
            && !entity.PosterStorageKey.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return GalleryResult.Fail(StatusCodes.Status403Forbidden, "Poster storage key does not match the active tenant prefix.");
        }

        var tenantStorageConfig = ParseStorageConfig(tenant.ProviderConfigJson);

        if (!isExternalEmbed)
        {
            var primaryProvider = string.Equals(entity.StorageProvider, MediaStorageProviders.LocalDisk, StringComparison.Ordinal)
                ? _providerFactory.CreateProvider(new TenantStorageConfig(MediaStorageProviders.LocalDisk))
                : _providerFactory.CreateProvider(tenantStorageConfig);

            await primaryProvider.DeleteAsync(entity.StorageKey, cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(entity.PosterStorageKey))
        {
            var posterProvider = _providerFactory.CreateProvider(tenantStorageConfig);
            await posterProvider.DeleteAsync(entity.PosterStorageKey, cancellationToken);
        }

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

    private string? ValidateUploadRequest(
        UploadGalleryMediaRequest request,
        Stream content,
        out string mediaType,
        out string normalizedScope)
    {
        mediaType = MediaTypes.Image;
        normalizedScope = MediaUsageScopes.Gallery;

        var metadataError = ValidateMetadata(request.Title, request.Category, request.AltText);
        if (metadataError is not null)
        {
            return metadataError;
        }

        var rawScope = string.IsNullOrWhiteSpace(request.UsageScope)
            ? MediaUsageScopes.Gallery
            : request.UsageScope;

        if (!TryNormalizeUsageScope(rawScope, out var parsedScope) || parsedScope is null)
        {
            return "UsageScope must be Gallery, CmsAsset, or Both.";
        }

        normalizedScope = parsedScope;

        var customThumbnail = NormalizeOptional(request.ThumbnailUrl);
        if (customThumbnail is not null && !IsSafePublicUrl(customThumbnail))
        {
            return "ThumbnailUrl must be a relative '/' path or an 'https://' URL.";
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
        var maxBytes = string.Equals(mediaType, MediaTypes.Video, StringComparison.Ordinal)
            ? _storageOptions.MaxVideoBytes
            : _storageOptions.MaxImageBytes;

        if (effectiveSize > maxBytes)
        {
            return $"File exceeds the maximum allowed size of {maxBytes} bytes.";
        }

        return null;
    }

    private string? ValidatePosterRequest(UploadMediaPosterRequest request, Stream content)
    {
        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            return "Poster file name is required.";
        }

        if (string.IsNullOrWhiteSpace(request.ContentType) ||
            !AllowedPosterMimeTypes.TryGetValue(request.ContentType.Trim(), out var allowedExtensions))
        {
            return "Poster thumbnail must be a JPEG, PNG, WebP, or AVIF image.";
        }

        var extension = Path.GetExtension(request.FileName).ToLowerInvariant();
        if (string.IsNullOrEmpty(extension) || !allowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return "Poster file extension does not match the declared image content type.";
        }

        var effectiveSize = content.CanSeek ? Math.Max(request.FileSizeBytes, content.Length) : request.FileSizeBytes;
        if (effectiveSize <= 0)
        {
            return "Poster image file cannot be empty.";
        }

        if (effectiveSize > _storageOptions.MaxImageBytes)
        {
            return $"Poster image exceeds the maximum allowed size of {_storageOptions.MaxImageBytes} bytes.";
        }

        return null;
    }

    private static string ResolveStorageFolder(string category, string usageScope, string mediaType)
    {
        if (string.Equals(category.Trim(), "Homepage", StringComparison.OrdinalIgnoreCase))
        {
            return "homepage";
        }

        if (string.Equals(usageScope, MediaUsageScopes.CmsAsset, StringComparison.Ordinal))
        {
            return "cms";
        }

        if (string.Equals(usageScope, MediaUsageScopes.EventSheet, StringComparison.Ordinal))
        {
            return "event-sheets";
        }

        if (string.Equals(mediaType, MediaTypes.Video, StringComparison.Ordinal))
        {
            return "videos";
        }

        return "gallery";
    }

    private static bool TryNormalizeUsageScope(string? value, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, MediaUsageScopes.Gallery, StringComparison.OrdinalIgnoreCase))
        {
            normalized = MediaUsageScopes.Gallery;
            return true;
        }

        if (string.Equals(trimmed, MediaUsageScopes.CmsAsset, StringComparison.OrdinalIgnoreCase))
        {
            normalized = MediaUsageScopes.CmsAsset;
            return true;
        }

        if (string.Equals(trimmed, MediaUsageScopes.Both, StringComparison.OrdinalIgnoreCase))
        {
            normalized = MediaUsageScopes.Both;
            return true;
        }

        if (string.Equals(trimmed, MediaUsageScopes.EventSheet, StringComparison.OrdinalIgnoreCase))
        {
            normalized = MediaUsageScopes.EventSheet;
            return true;
        }

        return false;
    }

    private static bool TryNormalizeMediaType(string? value, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (string.Equals(trimmed, MediaTypes.Image, StringComparison.OrdinalIgnoreCase))
        {
            normalized = MediaTypes.Image;
            return true;
        }

        if (string.Equals(trimmed, MediaTypes.Video, StringComparison.OrdinalIgnoreCase))
        {
            normalized = MediaTypes.Video;
            return true;
        }

        return false;
    }

    private async Task TryDeleteStorageKeyAsync(
        IMediaStorageProvider provider,
        string storageKey,
        string tenantSlug,
        CancellationToken cancellationToken)
    {
        var expectedPrefix = $"tenants/{tenantSlug}/";
        if (!storageKey.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await provider.DeleteAsync(storageKey, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            LogStorageCleanupFailed(_logger, storageKey, tenantSlug, ex);
        }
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
        if (url.Length == 0 || url.Length > MaxUrlLength)
        {
            return false;
        }

        foreach (var ch in url)
        {
            if (char.IsControl(ch) || ch == '\\')
            {
                return false;
            }
        }

        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
               string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               !string.IsNullOrWhiteSpace(uri.Host) &&
               string.IsNullOrEmpty(uri.UserInfo);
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
            CreatedAtUtc: entity.CreatedAtUtc,
            UsageScope: entity.UsageScope,
            VideoProvider: entity.VideoProvider,
            EmbedUrl: entity.EmbedUrl);

    [LoggerMessage(Level = LogLevel.Information, Message = "Uploaded gallery media {MediaId} for tenant {TenantSlug} using provider {Provider}")]
    private static partial void LogMediaUploaded(ILogger logger, Guid mediaId, string tenantSlug, string provider);

    [LoggerMessage(Level = LogLevel.Information, Message = "Created video embed {MediaId} for tenant {TenantSlug} using provider {VideoProvider}")]
    private static partial void LogVideoEmbedCreated(ILogger logger, Guid mediaId, string tenantSlug, string videoProvider);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted gallery media {MediaId} ({StorageKey}) for tenant {TenantSlug}")]
    private static partial void LogMediaDeleted(ILogger logger, Guid mediaId, string storageKey, string tenantSlug);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort cleanup of storage key {StorageKey} for tenant {TenantSlug} failed")]
    private static partial void LogStorageCleanupFailed(ILogger logger, string storageKey, string tenantSlug, Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "Updated storage provider configuration to {Provider} for tenant {TenantSlug}")]
    private static partial void LogStorageConfigUpdated(ILogger logger, string provider, string tenantSlug);
}
