using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Cms;

public sealed partial class CmsService : ICmsService
{
    private const int MaxSlugLength = 100;
    private const int MaxTitleLength = 200;
    private const int MaxMetaDescriptionLength = 500;
    private const int MaxLabelLength = 80;
    private const int MaxShortFieldLength = 250;
    private const int MaxUrlLength = 1000;
    private const int MaxBlockHeadingLength = 250;
    private const int MaxBlockSubheadingLength = 1000;
    private const int MaxBlockBodyLength = 8000;
    private const int MaxItemBodyLength = 4000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly TimeProvider _timeProvider;
    private readonly ILocalizationService? _localizationService;
    private readonly ILanguageContext? _languageContext;
    private readonly ISitePreviewContext? _sitePreviewContext;

    public CmsService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        TimeProvider timeProvider,
        ILocalizationService? localizationService = null,
        ILanguageContext? languageContext = null,
        ISitePreviewContext? sitePreviewContext = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _timeProvider = timeProvider;
        _localizationService = localizationService;
        _languageContext = languageContext;
        _sitePreviewContext = sitePreviewContext;
    }

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();

    public async Task<CmsResult<PublicCmsPageResponse>> GetPublicPageBySlugAsync(
        string slug,
        bool includeDraftPreview = false,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return CmsResult.Fail<PublicCmsPageResponse>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        var normalizedSlug = NormalizeSlug(slug);
        if (string.IsNullOrEmpty(normalizedSlug))
        {
            return CmsResult.Fail<PublicCmsPageResponse>(StatusCodes.Status404NotFound, "Page not found.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.CmsPages
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Slug == normalizedSlug, cancellationToken);

        if (entity is null)
        {
            return CmsResult.Fail<PublicCmsPageResponse>(StatusCodes.Status404NotFound, "Page not found.");
        }

        if (includeDraftPreview)
        {
            var draftBlocks = DeserializeBlocks(entity.DraftBlocksJson);
            var draftPage = new PublicCmsPageResponse(
                Id: entity.Id,
                Slug: entity.Slug,
                Title: entity.Title,
                MetaDescription: entity.MetaDescription,
                IsBuiltIn: entity.IsBuiltIn,
                IsPreview: true,
                Blocks: draftBlocks,
                PublishedAtUtc: entity.PublishedAtUtc);

            if (_localizationService is not null && _languageContext is not null && !_languageContext.IsDefaultLanguage)
            {
                draftPage = await _localizationService.ResolveCmsPageAsync(
                    draftPage,
                    _languageContext.CurrentCultureCode,
                    includeDraft: true,
                    cancellationToken);
            }

            return CmsResult.Ok(draftPage);
        }

        if (!entity.IsEnabled
            || !string.Equals(entity.Status, CmsPageStatuses.Published, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(entity.PublishedBlocksJson))
        {
            return CmsResult.Fail<PublicCmsPageResponse>(StatusCodes.Status404NotFound, "Page not found.");
        }

        var publishedBlocks = DeserializeBlocks(entity.PublishedBlocksJson);
        var publishedPage = new PublicCmsPageResponse(
            Id: entity.Id,
            Slug: entity.Slug,
            Title: entity.Title,
            MetaDescription: entity.MetaDescription,
            IsBuiltIn: entity.IsBuiltIn,
            IsPreview: false,
            Blocks: publishedBlocks,
            PublishedAtUtc: entity.PublishedAtUtc);

        if (_localizationService is not null && _languageContext is not null && !_languageContext.IsDefaultLanguage)
        {
            publishedPage = await _localizationService.ResolveCmsPageAsync(
                publishedPage,
                _languageContext.CurrentCultureCode,
                includeDraft: false,
                cancellationToken);
        }

        return CmsResult.Ok(publishedPage);
    }

    public async Task<CmsResult<SiteNavigationConfigDto>> GetPublicNavigationAsync(
        bool includeDraftPreview = false,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return CmsResult.Fail<SiteNavigationConfigDto>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        var effectivePreview = includeDraftPreview || _sitePreviewContext?.IsPreviewActive == true;
        SiteNavigationConfigDto navigation;
        if (effectivePreview && _sitePreviewContext?.DraftSnapshot?.Navigation is { } draftSiteNav)
        {
            navigation = draftSiteNav;
        }
        else
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var tenantId = _tenantContext.TenantId.Value;
            var tenant = await dbContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

            if (tenant is null)
            {
                return CmsResult.Fail<SiteNavigationConfigDto>(StatusCodes.Status404NotFound, "Venue tenant not found.");
            }

            var envelope = DeserializeNavigationEnvelope(tenant.SiteNavigationJson);
            navigation = effectivePreview ? envelope.Draft : envelope.Published;
        }

        if (_localizationService is not null && _languageContext is not null && !_languageContext.IsDefaultLanguage)
        {
            navigation = await _localizationService.ResolveSiteNavigationAsync(
                navigation,
                _languageContext.CurrentCultureCode,
                includeDraft: effectivePreview,
                cancellationToken);
        }

        return CmsResult.Ok(navigation);
    }

    public Task<CmsResult<IReadOnlyList<CmsPageSummaryResponse>>> GetAdminPagesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail<IReadOnlyList<CmsPageSummaryResponse>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return GetPagesForTenantCoreAsync(_tenantContext.TenantId.Value, verifyTenantExists: false, cancellationToken);
    }

    public Task<CmsResult<CmsPageDetailResponse>> GetAdminPageByIdAsync(
        Guid pageId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail<CmsPageDetailResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return GetPageByIdForTenantCoreAsync(_tenantContext.TenantId.Value, pageId, verifyTenantExists: false, cancellationToken);
    }

    public Task<CmsResult<CmsPageDetailResponse>> CreatePageAsync(
        CreateCmsPageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail<CmsPageDetailResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return CreatePageForTenantCoreAsync(_tenantContext.TenantId.Value, request, verifyTenantExists: false, cancellationToken);
    }

    public Task<CmsResult<CmsPageDetailResponse>> SavePageDraftAsync(
        Guid pageId,
        SaveCmsPageDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail<CmsPageDetailResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return SavePageDraftForTenantCoreAsync(_tenantContext.TenantId.Value, pageId, request, verifyTenantExists: false, cancellationToken);
    }

    public Task<CmsResult<CmsPageDetailResponse>> PublishPageAsync(
        Guid pageId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail<CmsPageDetailResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return PublishPageForTenantCoreAsync(_tenantContext.TenantId.Value, pageId, verifyTenantExists: false, cancellationToken);
    }

    public Task<CmsResult<CmsPageDetailResponse>> UnpublishPageAsync(
        Guid pageId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail<CmsPageDetailResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return UnpublishPageForTenantCoreAsync(_tenantContext.TenantId.Value, pageId, verifyTenantExists: false, cancellationToken);
    }

    public Task<CmsResult> DeletePageAsync(
        Guid pageId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return DeletePageForTenantCoreAsync(_tenantContext.TenantId.Value, pageId, verifyTenantExists: false, cancellationToken);
    }

    public Task<CmsResult<SiteNavigationResponse>> GetAdminNavigationAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail<SiteNavigationResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return GetTenantNavigationAsync(_tenantContext.TenantId.Value, cancellationToken);
    }

    public Task<CmsResult<SiteNavigationResponse>> SaveNavigationDraftAsync(
        UpdateSiteNavigationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail<SiteNavigationResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return SaveTenantNavigationDraftAsync(_tenantContext.TenantId.Value, request, cancellationToken);
    }

    public Task<CmsResult<SiteNavigationResponse>> PublishNavigationAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(CmsResult.Fail<SiteNavigationResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return PublishTenantNavigationAsync(_tenantContext.TenantId.Value, cancellationToken);
    }

    public Task<CmsResult<IReadOnlyList<CmsPageSummaryResponse>>> GetTenantPagesAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default) =>
        GetPagesForTenantCoreAsync(tenantId, verifyTenantExists: true, cancellationToken);

    public Task<CmsResult<CmsPageDetailResponse>> GetTenantPageByIdAsync(
        Guid tenantId,
        Guid pageId,
        CancellationToken cancellationToken = default) =>
        GetPageByIdForTenantCoreAsync(tenantId, pageId, verifyTenantExists: true, cancellationToken);

    public Task<CmsResult<CmsPageDetailResponse>> CreateTenantPageAsync(
        Guid tenantId,
        CreateCmsPageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CreatePageForTenantCoreAsync(tenantId, request, verifyTenantExists: true, cancellationToken);
    }

    public Task<CmsResult<CmsPageDetailResponse>> SaveTenantPageDraftAsync(
        Guid tenantId,
        Guid pageId,
        SaveCmsPageDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SavePageDraftForTenantCoreAsync(tenantId, pageId, request, verifyTenantExists: true, cancellationToken);
    }

    public Task<CmsResult<CmsPageDetailResponse>> PublishTenantPageAsync(
        Guid tenantId,
        Guid pageId,
        CancellationToken cancellationToken = default) =>
        PublishPageForTenantCoreAsync(tenantId, pageId, verifyTenantExists: true, cancellationToken);

    public Task<CmsResult<CmsPageDetailResponse>> UnpublishTenantPageAsync(
        Guid tenantId,
        Guid pageId,
        CancellationToken cancellationToken = default) =>
        UnpublishPageForTenantCoreAsync(tenantId, pageId, verifyTenantExists: true, cancellationToken);

    public Task<CmsResult> DeleteTenantPageAsync(
        Guid tenantId,
        Guid pageId,
        CancellationToken cancellationToken = default) =>
        DeletePageForTenantCoreAsync(tenantId, pageId, verifyTenantExists: true, cancellationToken);

    public async Task<CmsResult<SiteNavigationResponse>> GetTenantNavigationAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return CmsResult.Fail<SiteNavigationResponse>(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var envelope = DeserializeNavigationEnvelope(tenant.SiteNavigationJson);
        return CmsResult.Ok(MapNavigationResponse(envelope));
    }

    public async Task<CmsResult<SiteNavigationResponse>> SaveTenantNavigationDraftAsync(
        Guid tenantId,
        UpdateSiteNavigationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validationError = ValidateNavigationRequest(request, out var cleanedConfig);
        if (validationError is not null)
        {
            return CmsResult.Fail<SiteNavigationResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return CmsResult.Fail<SiteNavigationResponse>(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var current = DeserializeNavigationEnvelope(tenant.SiteNavigationJson);
        var updated = current with
        {
            Draft = cleanedConfig,
            UpdatedAtUtc = _timeProvider.GetUtcNow()
        };

        tenant.SiteNavigationJson = JsonSerializer.Serialize(updated);
        await dbContext.SaveChangesAsync(cancellationToken);
        await MarkTranslationsStaleAsync(dbContext, tenantId, LocalizableEntityTypes.SiteNavigation, tenantId, cancellationToken);

        return CmsResult.Ok(MapNavigationResponse(updated));
    }

    public async Task<CmsResult<SiteNavigationResponse>> PublishTenantNavigationAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return CmsResult.Fail<SiteNavigationResponse>(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var current = DeserializeNavigationEnvelope(tenant.SiteNavigationJson);
        var now = _timeProvider.GetUtcNow();
        var published = current with
        {
            Published = current.Draft,
            UpdatedAtUtc = now,
            PublishedAtUtc = now
        };

        tenant.SiteNavigationJson = JsonSerializer.Serialize(published);
        await dbContext.SaveChangesAsync(cancellationToken);
        await MarkTranslationsStaleAsync(dbContext, tenantId, LocalizableEntityTypes.SiteNavigation, tenantId, cancellationToken);

        return CmsResult.Ok(MapNavigationResponse(published));
    }

    private async Task<CmsResult<IReadOnlyList<CmsPageSummaryResponse>>> GetPagesForTenantCoreAsync(
        Guid tenantId,
        bool verifyTenantExists,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (verifyTenantExists && !await TenantExistsAsync(dbContext, tenantId, cancellationToken))
        {
            return CmsResult.Fail<IReadOnlyList<CmsPageSummaryResponse>>(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var pages = await dbContext.CmsPages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Title)
            .ToListAsync(cancellationToken);

        IReadOnlyList<CmsPageSummaryResponse> summaries = pages.Select(MapSummary).ToList();
        return CmsResult.Ok(summaries);
    }

    private async Task<CmsResult<CmsPageDetailResponse>> GetPageByIdForTenantCoreAsync(
        Guid tenantId,
        Guid pageId,
        bool verifyTenantExists,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (verifyTenantExists && !await TenantExistsAsync(dbContext, tenantId, cancellationToken))
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var entity = await dbContext.CmsPages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == pageId && p.TenantId == tenantId, cancellationToken);

        if (entity is null)
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status404NotFound, "CMS page not found.");
        }

        return CmsResult.Ok(MapDetail(entity));
    }

    private async Task<CmsResult<CmsPageDetailResponse>> CreatePageForTenantCoreAsync(
        Guid tenantId,
        CreateCmsPageRequest request,
        bool verifyTenantExists,
        CancellationToken cancellationToken)
    {
        var validationError = ValidatePageMetadataAndBlocks(
            request.Slug,
            request.Title,
            request.MetaDescription,
            request.Blocks ?? [],
            out var normalizedSlug,
            out var cleanedBlocks);

        if (validationError is not null)
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (verifyTenantExists && !await TenantExistsAsync(dbContext, tenantId, cancellationToken))
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var slugExists = await dbContext.CmsPages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(p => p.TenantId == tenantId && p.Slug == normalizedSlug, cancellationToken);

        if (slugExists)
        {
            return CmsResult.Fail<CmsPageDetailResponse>(
                StatusCodes.Status409Conflict,
                $"A page with slug '{normalizedSlug}' already exists for this venue.");
        }

        var now = _timeProvider.GetUtcNow();
        var entity = new CmsPage
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Slug = normalizedSlug,
            Title = request.Title.Trim(),
            MetaDescription = NormalizeOptionalText(request.MetaDescription, MaxMetaDescriptionLength),
            IsBuiltIn = false,
            IsEnabled = request.IsEnabled,
            IncludeInSitemap = request.IncludeInSitemap,
            Status = CmsPageStatuses.Draft,
            DraftBlocksJson = JsonSerializer.Serialize(cleanedBlocks),
            PublishedBlocksJson = null,
            SortOrder = request.SortOrder,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            PublishedAtUtc = null
        };

        dbContext.CmsPages.Add(entity);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            var conflictExists = await dbContext.CmsPages
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(p => p.TenantId == tenantId && p.Slug == normalizedSlug, cancellationToken);
            if (conflictExists)
            {
                return CmsResult.Fail<CmsPageDetailResponse>(
                    StatusCodes.Status409Conflict,
                    $"A page with slug '{normalizedSlug}' already exists for this venue.");
            }

            throw;
        }

        return CmsResult.Ok(MapDetail(entity), StatusCodes.Status201Created);
    }

    private async Task<CmsResult<CmsPageDetailResponse>> SavePageDraftForTenantCoreAsync(
        Guid tenantId,
        Guid pageId,
        SaveCmsPageDraftRequest request,
        bool verifyTenantExists,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (verifyTenantExists && !await TenantExistsAsync(dbContext, tenantId, cancellationToken))
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var entity = await dbContext.CmsPages
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == pageId && p.TenantId == tenantId, cancellationToken);

        if (entity is null)
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status404NotFound, "CMS page not found.");
        }

        var blocksToValidate = request.Blocks ?? DeserializeBlocks(entity.DraftBlocksJson);
        var validationError = ValidatePageMetadataAndBlocks(
            request.Slug,
            request.Title,
            request.MetaDescription,
            blocksToValidate,
            out var normalizedSlug,
            out var cleanedBlocks);

        if (validationError is not null)
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        if (entity.IsBuiltIn && !string.Equals(entity.Slug, normalizedSlug, StringComparison.Ordinal))
        {
            return CmsResult.Fail<CmsPageDetailResponse>(
                StatusCodes.Status400BadRequest,
                $"Built-in page '{entity.Slug}' cannot be renamed to a different slug.");
        }

        if (!string.Equals(entity.Slug, normalizedSlug, StringComparison.Ordinal))
        {
            var slugTaken = await dbContext.CmsPages
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(p => p.TenantId == tenantId && p.Slug == normalizedSlug && p.Id != pageId, cancellationToken);

            if (slugTaken)
            {
                return CmsResult.Fail<CmsPageDetailResponse>(
                    StatusCodes.Status409Conflict,
                    $"A page with slug '{normalizedSlug}' already exists for this venue.");
            }
        }

        entity.Slug = normalizedSlug;
        entity.Title = request.Title.Trim();
        entity.MetaDescription = NormalizeOptionalText(request.MetaDescription, MaxMetaDescriptionLength);
        entity.IsEnabled = request.IsEnabled;
        entity.IncludeInSitemap = request.IncludeInSitemap;
        entity.SortOrder = request.SortOrder;
        if (request.Blocks is not null)
        {
            entity.DraftBlocksJson = JsonSerializer.Serialize(cleanedBlocks);
        }

        entity.UpdatedAtUtc = _timeProvider.GetUtcNow();

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            var conflictExists = await dbContext.CmsPages
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(p => p.TenantId == tenantId && p.Slug == normalizedSlug && p.Id != pageId, cancellationToken);
            if (conflictExists)
            {
                return CmsResult.Fail<CmsPageDetailResponse>(
                    StatusCodes.Status409Conflict,
                    $"A page with slug '{normalizedSlug}' already exists for this venue.");
            }

            throw;
        }

        await MarkTranslationsStaleAsync(dbContext, tenantId, LocalizableEntityTypes.CmsPage, pageId, cancellationToken);

        return CmsResult.Ok(MapDetail(entity));
    }

    private async Task<CmsResult<CmsPageDetailResponse>> PublishPageForTenantCoreAsync(
        Guid tenantId,
        Guid pageId,
        bool verifyTenantExists,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (verifyTenantExists && !await TenantExistsAsync(dbContext, tenantId, cancellationToken))
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var entity = await dbContext.CmsPages
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == pageId && p.TenantId == tenantId, cancellationToken);

        if (entity is null)
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status404NotFound, "CMS page not found.");
        }

        var now = _timeProvider.GetUtcNow();
        entity.PublishedBlocksJson = entity.DraftBlocksJson;
        entity.Status = CmsPageStatuses.Published;
        entity.PublishedAtUtc = now;
        entity.UpdatedAtUtc = now;

        await dbContext.SaveChangesAsync(cancellationToken);
        await MarkTranslationsStaleAsync(dbContext, tenantId, LocalizableEntityTypes.CmsPage, pageId, cancellationToken);
        return CmsResult.Ok(MapDetail(entity));
    }

    private async Task MarkTranslationsStaleAsync(
        AppDbContext dbContext,
        Guid tenantId,
        string entityType,
        Guid entityId,
        CancellationToken cancellationToken)
    {
        if (_localizationService is not null && _tenantContext.IsResolved && _tenantContext.TenantId == tenantId)
        {
            await _localizationService.MarkSourceUpdatedAsync(entityType, entityId, cancellationToken);
            return;
        }

        var translations = await dbContext.ContentTranslations
            .IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId && t.EntityType == entityType && t.EntityId == entityId)
            .ToListAsync(cancellationToken);

        if (translations.Count == 0)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        foreach (var translation in translations)
        {
            translation.IsStale = true;
            translation.SourceUpdatedAtUtc = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<CmsResult<CmsPageDetailResponse>> UnpublishPageForTenantCoreAsync(
        Guid tenantId,
        Guid pageId,
        bool verifyTenantExists,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (verifyTenantExists && !await TenantExistsAsync(dbContext, tenantId, cancellationToken))
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var entity = await dbContext.CmsPages
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == pageId && p.TenantId == tenantId, cancellationToken);

        if (entity is null)
        {
            return CmsResult.Fail<CmsPageDetailResponse>(StatusCodes.Status404NotFound, "CMS page not found.");
        }

        entity.Status = CmsPageStatuses.Draft;
        entity.PublishedBlocksJson = null;
        entity.PublishedAtUtc = null;
        entity.UpdatedAtUtc = _timeProvider.GetUtcNow();

        await dbContext.SaveChangesAsync(cancellationToken);
        return CmsResult.Ok(MapDetail(entity));
    }

    private async Task<CmsResult> DeletePageForTenantCoreAsync(
        Guid tenantId,
        Guid pageId,
        bool verifyTenantExists,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (verifyTenantExists && !await TenantExistsAsync(dbContext, tenantId, cancellationToken))
        {
            return CmsResult.Fail(StatusCodes.Status404NotFound, "Venue tenant not found.");
        }

        var entity = await dbContext.CmsPages
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == pageId && p.TenantId == tenantId, cancellationToken);

        if (entity is null)
        {
            return CmsResult.Fail(StatusCodes.Status404NotFound, "CMS page not found.");
        }

        if (entity.IsBuiltIn)
        {
            return CmsResult.Fail(
                StatusCodes.Status400BadRequest,
                $"Built-in page '{entity.Slug}' cannot be deleted. Disable it instead.");
        }

        dbContext.CmsPages.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return CmsResult.Ok(StatusCodes.Status204NoContent);
    }

    private static Task<bool> TenantExistsAsync(AppDbContext dbContext, Guid tenantId, CancellationToken cancellationToken) =>
        dbContext.Tenants.AsNoTracking().AnyAsync(t => t.Id == tenantId, cancellationToken);

    private static string? ValidatePageMetadataAndBlocks(
        string? rawSlug,
        string? rawTitle,
        string? rawMetaDescription,
        IReadOnlyList<CmsBlockDto> blocks,
        out string normalizedSlug,
        out List<CmsBlockDto> cleanedBlocks)
    {
        normalizedSlug = NormalizeSlug(rawSlug);
        cleanedBlocks = [];

        if (string.IsNullOrEmpty(normalizedSlug)
            || normalizedSlug.Length > MaxSlugLength
            || !SlugRegex().IsMatch(normalizedSlug))
        {
            return "Slug must be lowercase alphanumeric with single hyphens (1 to 100 characters).";
        }

        if (CmsDefaults.ReservedSlugs.Contains(normalizedSlug))
        {
            return $"Slug '{normalizedSlug}' is reserved by the platform and cannot be used for a CMS page.";
        }

        if (string.IsNullOrWhiteSpace(rawTitle) || rawTitle.Trim().Length > MaxTitleLength)
        {
            return $"Title is required and must be {MaxTitleLength} characters or fewer.";
        }

        if (rawMetaDescription is not null && rawMetaDescription.Trim().Length > MaxMetaDescriptionLength)
        {
            return $"MetaDescription must be {MaxMetaDescriptionLength} characters or fewer.";
        }

        if (blocks.Count > CmsDefaults.MaxBlocksPerPage)
        {
            return $"A page cannot contain more than {CmsDefaults.MaxBlocksPerPage} blocks.";
        }

        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (block is null)
            {
                return $"Block at index {i} cannot be null.";
            }

            if (string.IsNullOrWhiteSpace(block.Type) || !CmsBlockTypes.All.Contains(block.Type))
            {
                return $"Block type '{block.Type}' is not supported.";
            }

            if (block.Heading is not null && block.Heading.Trim().Length > MaxBlockHeadingLength)
            {
                return $"Block heading must be {MaxBlockHeadingLength} characters or fewer.";
            }

            if (block.Subheading is not null && block.Subheading.Trim().Length > MaxBlockSubheadingLength)
            {
                return $"Block subheading must be {MaxBlockSubheadingLength} characters or fewer.";
            }

            if (block.Body is not null && block.Body.Trim().Length > MaxBlockBodyLength)
            {
                return $"Block body must be {MaxBlockBodyLength} characters or fewer.";
            }

            if (ExceedsMaxLength(block.Id, MaxShortFieldLength)
                || ExceedsMaxLength(block.Eyebrow, MaxShortFieldLength)
                || ExceedsMaxLength(block.MediaAlt, MaxShortFieldLength)
                || ExceedsMaxLength(block.CtaLabel, MaxLabelLength)
                || ExceedsMaxLength(block.SecondaryCtaLabel, MaxLabelLength)
                || ExceedsMaxLength(block.Variant, MaxLabelLength))
            {
                return "One or more block metadata fields exceed the maximum allowed length.";
            }

            if (!IsOptionalSafeUrl(block.MediaUrl))
            {
                return "Block MediaUrl must be a relative path starting with '/' or an https:// URL.";
            }

            if (!IsOptionalSafeUrl(block.PosterUrl))
            {
                return "Block PosterUrl must be a relative path starting with '/' or an https:// URL.";
            }

            if (!IsOptionalSafeUrl(block.CtaHref))
            {
                return "Block CtaHref must be a relative path starting with '/' or an https:// URL.";
            }

            if (!IsOptionalSafeUrl(block.SecondaryCtaHref))
            {
                return "Block SecondaryCtaHref must be a relative path starting with '/' or an https:// URL.";
            }

            if (!IsOptionalAllowedVideoEmbedUrl(block.VideoEmbedUrl))
            {
                return "VideoEmbedUrl must be an https:// YouTube or Vimeo URL.";
            }

            List<CmsBlockItemDto>? cleanedItems = null;
            if (block.Items is not null)
            {
                if (block.Items.Count > CmsDefaults.MaxItemsPerBlock)
                {
                    return $"Block cannot contain more than {CmsDefaults.MaxItemsPerBlock} items.";
                }

                cleanedItems = [];
                foreach (var item in block.Items)
                {
                    if (item is null)
                    {
                        return "Block item cannot be null.";
                    }

                    if (ExceedsMaxLength(item.Heading, MaxBlockHeadingLength)
                        || ExceedsMaxLength(item.Body, MaxItemBodyLength)
                        || ExceedsMaxLength(item.MediaAlt, MaxShortFieldLength)
                        || ExceedsMaxLength(item.LinkLabel, MaxLabelLength)
                        || ExceedsMaxLength(item.Badge, MaxLabelLength))
                    {
                        return "One or more block item text fields exceed the maximum allowed length.";
                    }

                    if (!IsOptionalSafeUrl(item.MediaUrl) || !IsOptionalSafeUrl(item.LinkHref))
                    {
                        return "Block item URLs must be relative paths starting with '/' or https:// URLs.";
                    }

                    cleanedItems.Add(item with
                    {
                        Heading = item.Heading?.Trim() ?? string.Empty,
                        Body = item.Body?.Trim() ?? string.Empty,
                        MediaUrl = TrimOptional(item.MediaUrl),
                        MediaAlt = TrimOptional(item.MediaAlt),
                        LinkLabel = TrimOptional(item.LinkLabel),
                        LinkHref = TrimOptional(item.LinkHref),
                        Badge = TrimOptional(item.Badge)
                    });
                }
            }

            var blockId = string.IsNullOrWhiteSpace(block.Id) ? $"block-{i + 1}" : block.Id.Trim();
            cleanedBlocks.Add(block with
            {
                Id = blockId,
                Eyebrow = TrimOptional(block.Eyebrow),
                Heading = TrimOptional(block.Heading),
                Subheading = TrimOptional(block.Subheading),
                Body = TrimOptional(block.Body),
                MediaUrl = TrimOptional(block.MediaUrl),
                MediaAlt = TrimOptional(block.MediaAlt),
                VideoEmbedUrl = TrimOptional(block.VideoEmbedUrl),
                PosterUrl = TrimOptional(block.PosterUrl),
                CtaLabel = TrimOptional(block.CtaLabel),
                CtaHref = TrimOptional(block.CtaHref),
                SecondaryCtaLabel = TrimOptional(block.SecondaryCtaLabel),
                SecondaryCtaHref = TrimOptional(block.SecondaryCtaHref),
                Variant = TrimOptional(block.Variant),
                Items = cleanedItems
            });
        }

        return null;
    }

    private static string? ValidateNavigationRequest(
        UpdateSiteNavigationRequest request,
        out SiteNavigationConfigDto cleanedConfig)
    {
        cleanedConfig = CmsDefaults.CreateDefaultNavigation();

        if (request.HeaderLinks is null)
        {
            return "HeaderLinks is required.";
        }

        if (request.HeaderLinks.Count > CmsDefaults.MaxHeaderLinks)
        {
            return $"HeaderLinks cannot contain more than {CmsDefaults.MaxHeaderLinks} items.";
        }

        if (request.PrimaryCta is null)
        {
            return "PrimaryCta is required.";
        }

        if (request.UtilityLinks is null)
        {
            return "UtilityLinks is required.";
        }

        if (request.UtilityLinks.Count > CmsDefaults.MaxUtilityLinks)
        {
            return $"UtilityLinks cannot contain more than {CmsDefaults.MaxUtilityLinks} items.";
        }

        if (request.FooterColumns is null)
        {
            return "FooterColumns is required.";
        }

        if (request.FooterColumns.Count > CmsDefaults.MaxFooterColumns)
        {
            return $"FooterColumns cannot contain more than {CmsDefaults.MaxFooterColumns} columns.";
        }

        var headerError = CleanNavLinks(request.HeaderLinks, "HeaderLinks", out var cleanedHeaders);
        if (headerError is not null)
        {
            return headerError;
        }

        var ctaError = CleanNavLink(request.PrimaryCta, "PrimaryCta", out var cleanedCta);
        if (ctaError is not null)
        {
            return ctaError;
        }

        var utilityError = CleanNavLinks(request.UtilityLinks, "UtilityLinks", out var cleanedUtilities);
        if (utilityError is not null)
        {
            return utilityError;
        }

        var cleanedColumns = new List<SiteFooterColumnDto>(request.FooterColumns.Count);
        foreach (var column in request.FooterColumns)
        {
            if (column is null || string.IsNullOrWhiteSpace(column.Heading) || column.Heading.Trim().Length > MaxLabelLength)
            {
                return $"Each footer column heading is required and must be {MaxLabelLength} characters or fewer.";
            }

            if (column.Links is null || column.Links.Count > CmsDefaults.MaxLinksPerFooterColumn)
            {
                return $"Each footer column cannot contain more than {CmsDefaults.MaxLinksPerFooterColumn} links.";
            }

            var columnLinksError = CleanNavLinks(column.Links, $"Footer column '{column.Heading.Trim()}'", out var cleanedColLinks);
            if (columnLinksError is not null)
            {
                return columnLinksError;
            }

            cleanedColumns.Add(new SiteFooterColumnDto(
                Heading: column.Heading.Trim(),
                Links: cleanedColLinks,
                SortOrder: column.SortOrder));
        }

        cleanedConfig = new SiteNavigationConfigDto(
            HeaderLinks: cleanedHeaders.OrderBy(l => l.SortOrder).ToList(),
            PrimaryCta: cleanedCta,
            UtilityLinks: cleanedUtilities.OrderBy(l => l.SortOrder).ToList(),
            FooterColumns: cleanedColumns.OrderBy(c => c.SortOrder).ToList());

        return null;
    }

    private static string? CleanNavLinks(
        IReadOnlyList<SiteNavLinkDto> links,
        string fieldName,
        out List<SiteNavLinkDto> cleaned)
    {
        cleaned = new List<SiteNavLinkDto>(links.Count);
        foreach (var link in links)
        {
            var error = CleanNavLink(link, fieldName, out var cleanedLink);
            if (error is not null)
            {
                return error;
            }

            cleaned.Add(cleanedLink);
        }

        return null;
    }

    private static string? CleanNavLink(
        SiteNavLinkDto? link,
        string fieldName,
        out SiteNavLinkDto cleaned)
    {
        cleaned = new SiteNavLinkDto(string.Empty, "/");
        if (link is null)
        {
            return $"{fieldName} entry cannot be null.";
        }

        var label = link.Label?.Trim() ?? string.Empty;
        if (label.Length == 0 || label.Length > MaxLabelLength)
        {
            return $"{fieldName} label is required and must be {MaxLabelLength} characters or fewer.";
        }

        var href = link.Href?.Trim() ?? string.Empty;
        if (href.Length == 0 || !IsSafeUrl(href))
        {
            return $"{fieldName} href '{href}' must be a relative path starting with '/' or an https:// URL.";
        }

        cleaned = link with { Label = label, Href = href };
        return null;
    }

    private static bool IsOptionalSafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return true;
        }

        return IsSafeUrl(url.Trim());
    }

    private static bool IsSafeUrl(string url)
    {
        if (url.Length == 0 || url.Length > MaxUrlLength)
        {
            return false;
        }

        if (ContainsControlOrBackslash(url))
        {
            return false;
        }

        if (url.StartsWith('/'))
        {
            return !url.StartsWith("//", StringComparison.Ordinal);
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
               && !string.IsNullOrWhiteSpace(uri.Host)
               && string.IsNullOrEmpty(uri.UserInfo);
    }

    private static bool IsOptionalAllowedVideoEmbedUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return true;
        }

        var trimmed = url.Trim();
        if (trimmed.Length > MaxUrlLength || ContainsControlOrBackslash(trimmed))
        {
            return false;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
               && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
               && string.IsNullOrEmpty(uri.UserInfo)
               && CmsDefaults.AllowedVideoEmbedHosts.Contains(uri.Host);
    }

    private static bool ContainsControlOrBackslash(string value)
    {
        foreach (var ch in value)
        {
            if (char.IsControl(ch) || ch == '\\')
            {
                return true;
            }
        }

        return false;
    }

    private static bool ExceedsMaxLength(string? value, int maxLength) =>
        value is not null && value.Trim().Length > maxLength;

    private static string NormalizeSlug(string? slug) =>
        (slug ?? string.Empty).Trim().Trim('/').ToLowerInvariant();

    private static string? TrimOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeOptionalText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static bool HasUnpublishedChanges(CmsPage entity) =>
        !string.Equals(entity.Status, CmsPageStatuses.Published, StringComparison.Ordinal)
        || entity.PublishedBlocksJson is null
        || !string.Equals(entity.DraftBlocksJson, entity.PublishedBlocksJson, StringComparison.Ordinal);

    private static CmsPageSummaryResponse MapSummary(CmsPage entity) =>
        new(
            Id: entity.Id,
            Slug: entity.Slug,
            Title: entity.Title,
            MetaDescription: entity.MetaDescription,
            IsBuiltIn: entity.IsBuiltIn,
            IsEnabled: entity.IsEnabled,
            IncludeInSitemap: entity.IncludeInSitemap,
            Status: entity.Status,
            HasUnpublishedChanges: HasUnpublishedChanges(entity),
            SortOrder: entity.SortOrder,
            UpdatedAtUtc: entity.UpdatedAtUtc,
            PublishedAtUtc: entity.PublishedAtUtc);

    private static CmsPageDetailResponse MapDetail(CmsPage entity) =>
        new(
            Id: entity.Id,
            Slug: entity.Slug,
            Title: entity.Title,
            MetaDescription: entity.MetaDescription,
            IsBuiltIn: entity.IsBuiltIn,
            IsEnabled: entity.IsEnabled,
            IncludeInSitemap: entity.IncludeInSitemap,
            Status: entity.Status,
            HasUnpublishedChanges: HasUnpublishedChanges(entity),
            SortOrder: entity.SortOrder,
            DraftBlocks: DeserializeBlocks(entity.DraftBlocksJson),
            PublishedBlocks: entity.PublishedBlocksJson is null ? null : DeserializeBlocks(entity.PublishedBlocksJson),
            CreatedAtUtc: entity.CreatedAtUtc,
            UpdatedAtUtc: entity.UpdatedAtUtc,
            PublishedAtUtc: entity.PublishedAtUtc);

    private static List<CmsBlockDto> DeserializeBlocks(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<CmsBlockDto>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static SiteNavigationStorageEnvelope DeserializeNavigationEnvelope(string? json)
    {
        var fallback = CmsDefaults.CreateDefaultNavigation();
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}")
        {
            return new SiteNavigationStorageEnvelope(fallback, fallback, null, null);
        }

        try
        {
            var envelope = JsonSerializer.Deserialize<SiteNavigationStorageEnvelope>(json, JsonOptions);
            if (envelope is not null && envelope.Draft is not null && envelope.Published is not null)
            {
                return envelope;
            }
        }
        catch (JsonException)
        {
            // Fall through to default navigation config.
        }

        return new SiteNavigationStorageEnvelope(fallback, fallback, null, null);
    }

    private static SiteNavigationResponse MapNavigationResponse(SiteNavigationStorageEnvelope envelope)
    {
        var draftJson = JsonSerializer.Serialize(envelope.Draft);
        var publishedJson = JsonSerializer.Serialize(envelope.Published);
        var hasUnpublished = !string.Equals(draftJson, publishedJson, StringComparison.Ordinal);

        return new SiteNavigationResponse(
            Draft: envelope.Draft,
            Published: envelope.Published,
            HasUnpublishedChanges: hasUnpublished,
            UpdatedAtUtc: envelope.UpdatedAtUtc,
            PublishedAtUtc: envelope.PublishedAtUtc);
    }
}
