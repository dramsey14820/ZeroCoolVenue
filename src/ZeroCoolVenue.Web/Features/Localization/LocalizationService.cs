using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Localization;

public sealed partial class LocalizationService : ILocalizationService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly TimeProvider _timeProvider;
    private readonly ICurrentUserService? _currentUserService;
    private readonly IVenueMembershipService? _membershipService;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly ICircuitUserAccessor? _circuitUserAccessor;
    private readonly ILogger<LocalizationService>? _logger;

    public LocalizationService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        TimeProvider timeProvider,
        ICurrentUserService? currentUserService = null,
        IVenueMembershipService? membershipService = null,
        IHttpContextAccessor? httpContextAccessor = null,
        ICircuitUserAccessor? circuitUserAccessor = null,
        ILogger<LocalizationService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _timeProvider = timeProvider;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _httpContextAccessor = httpContextAccessor;
        _circuitUserAccessor = circuitUserAccessor;
        _logger = logger;
    }

    public async Task<LocalizationResult<IReadOnlyList<SupportedLanguageDto>>> GetSupportedLanguagesAsync(
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.SupportedLanguages.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(l => l.IsActive);
        }

        var items = await query
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.CultureCode)
            .Select(l => MapLanguage(l))
            .ToListAsync(cancellationToken);

        return LocalizationResult.Ok<IReadOnlyList<SupportedLanguageDto>>(items);
    }

    public async Task<LocalizationResult<IReadOnlyList<string>>> GetFallbackChainAsync(
        string cultureCode,
        CancellationToken cancellationToken = default)
    {
        var supportedResult = await GetSupportedLanguagesAsync(includeInactive: false, cancellationToken);
        var chain = LocalizationFallbackResolver.BuildChain(cultureCode, supportedResult.Value ?? []);
        return LocalizationResult.Ok(chain);
    }

    public async Task<LocalizationResult<IReadOnlyList<SupportedLanguageDto>>> GetTenantEnabledLanguagesAsync(
        Guid? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedTenantId = tenantId ?? _tenantContext.TenantId;
        if (!resolvedTenantId.HasValue)
        {
            return LocalizationResult.Fail<IReadOnlyList<SupportedLanguageDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var readGuard = await AuthorizeTenantReadOverrideAsync(tenantId, resolvedTenantId.Value, cancellationToken);
        if (readGuard is not null)
        {
            return LocalizationResult.Fail<IReadOnlyList<SupportedLanguageDto>>(
                readGuard.Value.StatusCode,
                readGuard.Value.Message);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == resolvedTenantId.Value, cancellationToken);

        if (tenant is null)
        {
            return LocalizationResult.Fail<IReadOnlyList<SupportedLanguageDto>>(
                StatusCodes.Status404NotFound,
                "Venue tenant not found.");
        }

        var activeLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.CultureCode)
            .Select(l => MapLanguage(l))
            .ToListAsync(cancellationToken);

        var enabledSet = ParseEnabledCultureCodes(tenant.LocalizationConfigJson);
        enabledSet.Add(LocalizationDefaults.DefaultCultureCode);

        var enabled = activeLanguages
            .Where(l => enabledSet.Contains(l.CultureCode))
            .ToList();

        return LocalizationResult.Ok<IReadOnlyList<SupportedLanguageDto>>(enabled);
    }

    public async Task<LocalizationResult<IReadOnlyList<SupportedLanguageDto>>> UpdateTenantEnabledLanguagesAsync(
        UpdateTenantLanguagesRequest request,
        Guid? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var resolvedTenantId = tenantId ?? _tenantContext.TenantId;
        if (!resolvedTenantId.HasValue)
        {
            return LocalizationResult.Fail<IReadOnlyList<SupportedLanguageDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var mutationGuard = await AuthorizeTenantMutationAsync(tenantId, resolvedTenantId.Value, cancellationToken);
        if (mutationGuard is not null)
        {
            return LocalizationResult.Fail<IReadOnlyList<SupportedLanguageDto>>(
                mutationGuard.Value.StatusCode,
                mutationGuard.Value.Message);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == resolvedTenantId.Value, cancellationToken);

        if (tenant is null)
        {
            return LocalizationResult.Fail<IReadOnlyList<SupportedLanguageDto>>(
                StatusCodes.Status404NotFound,
                "Venue tenant not found.");
        }

        var activeLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.CultureCode)
            .Select(l => MapLanguage(l))
            .ToListAsync(cancellationToken);

        var activeByCode = activeLanguages.ToDictionary(
            l => l.CultureCode,
            l => l,
            StringComparer.OrdinalIgnoreCase);

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (activeByCode.TryGetValue(LocalizationDefaults.DefaultCultureCode, out var defaultLang))
        {
            normalized.Add(defaultLang.CultureCode);
            seen.Add(defaultLang.CultureCode);
        }
        else
        {
            normalized.Add(LocalizationDefaults.DefaultCultureCode);
            seen.Add(LocalizationDefaults.DefaultCultureCode);
        }

        foreach (var rawCode in request.EnabledCultureCodes ?? [])
        {
            if (string.IsNullOrWhiteSpace(rawCode))
            {
                continue;
            }

            var trimmed = rawCode.Trim();
            if (!activeByCode.TryGetValue(trimmed, out var matched))
            {
                return LocalizationResult.Fail<IReadOnlyList<SupportedLanguageDto>>(
                    StatusCodes.Status400BadRequest,
                    $"Culture '{trimmed}' is not an active supported language.");
            }

            if (seen.Add(matched.CultureCode))
            {
                normalized.Add(matched.CultureCode);
            }
        }

        var existingConfig = TryDeserialize<TenantLocalizationConfigDto>(tenant.LocalizationConfigJson);
        var config = new TenantLocalizationConfigDto(normalized, existingConfig?.TranslationFlags);
        tenant.LocalizationConfigJson = JsonSerializer.Serialize(config, JsonOptions);
        await dbContext.SaveChangesAsync(cancellationToken);

        var enabled = activeLanguages
            .Where(l => seen.Contains(l.CultureCode))
            .ToList();

        return LocalizationResult.Ok<IReadOnlyList<SupportedLanguageDto>>(enabled);
    }

    public async Task<LocalizationResult<ContentTranslationResponse?>> GetContentTranslationAsync(
        string entityType,
        Guid entityId,
        string cultureCode,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return LocalizationResult.Fail<ContentTranslationResponse?>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        if (!LocalizableEntityTypes.All.Contains(entityType))
        {
            return LocalizationResult.Fail<ContentTranslationResponse?>(
                StatusCodes.Status400BadRequest,
                $"Unsupported localizable entity type '{entityType}'.");
        }

        if (string.IsNullOrWhiteSpace(cultureCode))
        {
            return LocalizationResult.Fail<ContentTranslationResponse?>(
                StatusCodes.Status400BadRequest,
                "Culture code is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var effectiveEntityId = ResolveEffectiveEntityId(entityType, entityId);
        var trimmedCulture = cultureCode.Trim();
        var candidates = await dbContext.ContentTranslations
            .AsNoTracking()
            .Where(t => t.EntityType == entityType && t.EntityId == effectiveEntityId)
            .ToListAsync(cancellationToken);

        var entity = candidates.FirstOrDefault(t =>
            string.Equals(t.CultureCode, trimmedCulture, StringComparison.OrdinalIgnoreCase));

        return LocalizationResult.Ok(entity is null ? null : MapTranslation(entity));
    }

    public async Task<LocalizationResult<IReadOnlyList<ContentTranslationStatusDto>>> GetContentTranslationStatusesAsync(
        string entityType,
        Guid entityId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return LocalizationResult.Fail<IReadOnlyList<ContentTranslationStatusDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        if (!LocalizableEntityTypes.All.Contains(entityType))
        {
            return LocalizationResult.Fail<IReadOnlyList<ContentTranslationStatusDto>>(
                StatusCodes.Status400BadRequest,
                $"Unsupported localizable entity type '{entityType}'.");
        }

        var enabledResult = await GetTenantEnabledLanguagesAsync(_tenantContext.TenantId.Value, cancellationToken);
        if (!enabledResult.Succeeded || enabledResult.Value is null)
        {
            return LocalizationResult.Fail<IReadOnlyList<ContentTranslationStatusDto>>(
                enabledResult.StatusCode,
                enabledResult.ErrorMessage ?? "Unable to load enabled languages.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var effectiveEntityId = ResolveEffectiveEntityId(entityType, entityId);
        var translations = await dbContext.ContentTranslations
            .AsNoTracking()
            .Where(t => t.EntityType == entityType && t.EntityId == effectiveEntityId)
            .ToListAsync(cancellationToken);

        var byCulture = new Dictionary<string, ContentTranslation>(StringComparer.OrdinalIgnoreCase);
        foreach (var translation in translations)
        {
            byCulture[translation.CultureCode] = translation;
        }

        var statuses = new List<ContentTranslationStatusDto>();
        foreach (var lang in enabledResult.Value)
        {
            if (lang.IsDefault)
            {
                statuses.Add(new ContentTranslationStatusDto(
                    CultureCode: lang.CultureCode,
                    EnglishName: lang.EnglishName,
                    NativeName: lang.NativeName,
                    Completeness: TranslationCompletenessStatuses.Complete,
                    HasDraft: true,
                    HasPublished: true,
                    IsStale: false,
                    UpdatedAtUtc: null,
                    PublishedAtUtc: null));
                continue;
            }

            if (!byCulture.TryGetValue(lang.CultureCode, out var row))
            {
                statuses.Add(new ContentTranslationStatusDto(
                    CultureCode: lang.CultureCode,
                    EnglishName: lang.EnglishName,
                    NativeName: lang.NativeName,
                    Completeness: TranslationCompletenessStatuses.NotStarted,
                    HasDraft: false,
                    HasPublished: false,
                    IsStale: false,
                    UpdatedAtUtc: null,
                    PublishedAtUtc: null));
                continue;
            }

            var hasDraftContent = HasAnyNonEmptyText(row.DraftPayloadJson);
            var hasPublishedContent = HasAnyNonEmptyText(row.PublishedPayloadJson);
            var completeness = hasDraftContent
                ? (hasPublishedContent ? TranslationCompletenessStatuses.Complete : TranslationCompletenessStatuses.Partial)
                : TranslationCompletenessStatuses.NotStarted;

            statuses.Add(new ContentTranslationStatusDto(
                CultureCode: lang.CultureCode,
                EnglishName: lang.EnglishName,
                NativeName: lang.NativeName,
                Completeness: completeness,
                HasDraft: hasDraftContent,
                HasPublished: hasPublishedContent,
                IsStale: row.IsStale,
                UpdatedAtUtc: row.UpdatedAtUtc,
                PublishedAtUtc: row.PublishedAtUtc));
        }

        return LocalizationResult.Ok<IReadOnlyList<ContentTranslationStatusDto>>(statuses);
    }

    public async Task<LocalizationResult<ContentTranslationResponse>> SaveDraftTranslationAsync(
        SaveContentTranslationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var draftGuard = await AuthorizeTenantMutationAsync(null, _tenantContext.TenantId.Value, cancellationToken);
        if (draftGuard is not null)
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                draftGuard.Value.StatusCode,
                draftGuard.Value.Message);
        }

        if (!LocalizableEntityTypes.All.Contains(request.EntityType))
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status400BadRequest,
                $"Unsupported localizable entity type '{request.EntityType}'.");
        }

        var effectiveEntityId = ResolveEffectiveEntityId(request.EntityType, request.EntityId);
        if (effectiveEntityId == Guid.Empty)
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status400BadRequest,
                "EntityId is required.");
        }

        if (string.IsNullOrWhiteSpace(request.CultureCode))
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status400BadRequest,
                "CultureCode is required.");
        }

        var trimmedCulture = request.CultureCode.Trim();
        if (string.Equals(trimmedCulture, LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase))
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status400BadRequest,
                "English (en-US) is the canonical source content and cannot be stored as a translation overlay.");
        }

        if (!IsValidJsonObject(request.DraftPayloadJson))
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status400BadRequest,
                "DraftPayloadJson must be a valid JSON object.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var activeLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .ToListAsync(cancellationToken);

        var language = activeLanguages.FirstOrDefault(l =>
            string.Equals(l.CultureCode, trimmedCulture, StringComparison.OrdinalIgnoreCase));

        if (language is null || language.IsDefault)
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status400BadRequest,
                $"Culture '{trimmedCulture}' is not an active non-default language.");
        }

        var canonicalCulture = language.CultureCode;
        var now = _timeProvider.GetUtcNow();
        var existingRows = await dbContext.ContentTranslations
            .Where(t => t.EntityType == request.EntityType && t.EntityId == effectiveEntityId)
            .ToListAsync(cancellationToken);

        var entity = existingRows.FirstOrDefault(t =>
            string.Equals(t.CultureCode, canonicalCulture, StringComparison.OrdinalIgnoreCase));

        if (entity is null)
        {
            entity = new ContentTranslation
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantContext.TenantId.Value,
                EntityType = request.EntityType,
                EntityId = effectiveEntityId,
                CultureCode = canonicalCulture,
                DraftPayloadJson = request.DraftPayloadJson,
                PublishedPayloadJson = request.PublishImmediately ? request.DraftPayloadJson : null,
                IsStale = false,
                UpdatedAtUtc = now,
                PublishedAtUtc = request.PublishImmediately ? now : null
            };
            dbContext.ContentTranslations.Add(entity);
        }
        else
        {
            entity.DraftPayloadJson = request.DraftPayloadJson;
            entity.IsStale = false;
            entity.UpdatedAtUtc = now;
            if (request.PublishImmediately)
            {
                entity.PublishedPayloadJson = request.DraftPayloadJson;
                entity.PublishedAtUtc = now;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return LocalizationResult.Ok(MapTranslation(entity));
    }

    public async Task<LocalizationResult<ContentTranslationResponse>> PublishTranslationAsync(
        string entityType,
        Guid entityId,
        string cultureCode,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var publishGuard = await AuthorizeTenantMutationAsync(null, _tenantContext.TenantId.Value, cancellationToken);
        if (publishGuard is not null)
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                publishGuard.Value.StatusCode,
                publishGuard.Value.Message);
        }

        if (!LocalizableEntityTypes.All.Contains(entityType))
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status400BadRequest,
                $"Unsupported localizable entity type '{entityType}'.");
        }

        if (string.IsNullOrWhiteSpace(cultureCode))
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status400BadRequest,
                "CultureCode is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var effectiveEntityId = ResolveEffectiveEntityId(entityType, entityId);
        var trimmedCulture = cultureCode.Trim();
        var rows = await dbContext.ContentTranslations
            .Where(t => t.EntityType == entityType && t.EntityId == effectiveEntityId)
            .ToListAsync(cancellationToken);

        var entity = rows.FirstOrDefault(t =>
            string.Equals(t.CultureCode, trimmedCulture, StringComparison.OrdinalIgnoreCase));

        if (entity is null)
        {
            return LocalizationResult.Fail<ContentTranslationResponse>(
                StatusCodes.Status404NotFound,
                "Translation draft not found.");
        }

        var now = _timeProvider.GetUtcNow();
        entity.PublishedPayloadJson = entity.DraftPayloadJson;
        entity.PublishedAtUtc = now;
        entity.UpdatedAtUtc = now;
        entity.IsStale = false;

        await dbContext.SaveChangesAsync(cancellationToken);
        return LocalizationResult.Ok(MapTranslation(entity));
    }

    public async Task<LocalizationResult> MarkSourceUpdatedAsync(
        string entityType,
        Guid entityId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return LocalizationResult.Fail(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        if (!LocalizableEntityTypes.All.Contains(entityType))
        {
            return LocalizationResult.Fail(
                StatusCodes.Status400BadRequest,
                $"Unsupported localizable entity type '{entityType}'.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var effectiveEntityId = ResolveEffectiveEntityId(entityType, entityId);

        var staleGuard = await AuthorizeSourceUpdateAsync(
            dbContext,
            _tenantContext.TenantId.Value,
            entityType,
            effectiveEntityId,
            cancellationToken);
        if (staleGuard is not null)
        {
            return LocalizationResult.Fail(staleGuard.Value.StatusCode, staleGuard.Value.Message);
        }

        var translations = await dbContext.ContentTranslations
            .Where(t => t.EntityType == entityType && t.EntityId == effectiveEntityId)
            .ToListAsync(cancellationToken);

        if (translations.Count == 0)
        {
            return LocalizationResult.Ok();
        }

        var now = _timeProvider.GetUtcNow();
        foreach (var translation in translations)
        {
            translation.IsStale = true;
            translation.SourceUpdatedAtUtc = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return LocalizationResult.Ok();
    }

    public async Task<PublicCmsPageResponse> ResolveCmsPageAsync(
        PublicCmsPageResponse englishPage,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(englishPage);

        var overlays = await LoadOrderedOverlaysAsync<CmsPageTranslationPayload>(
            LocalizableEntityTypes.CmsPage,
            englishPage.Id,
            cultureCode,
            includeDraft,
            cancellationToken);

        return LocalizationContentMerger.MergeCmsPage(englishPage, overlays);
    }

    public async Task<HomePageContentDto> ResolveHomePageAsync(
        HomePageContentDto englishContent,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(englishContent);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return englishContent;
        }

        var overlays = await LoadOrderedOverlaysAsync<HomePageTranslationPayload>(
            LocalizableEntityTypes.HomePage,
            _tenantContext.TenantId.Value,
            cultureCode,
            includeDraft,
            cancellationToken);

        return LocalizationContentMerger.MergeHomePage(englishContent, overlays);
    }

    public async Task<SiteNavigationConfigDto> ResolveSiteNavigationAsync(
        SiteNavigationConfigDto englishNavigation,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(englishNavigation);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return englishNavigation;
        }

        var overlays = await LoadOrderedOverlaysAsync<SiteNavigationTranslationPayload>(
            LocalizableEntityTypes.SiteNavigation,
            _tenantContext.TenantId.Value,
            cultureCode,
            includeDraft,
            cancellationToken);

        return LocalizationContentMerger.MergeSiteNavigation(englishNavigation, overlays);
    }

    public async Task<VenueSpaceResponse> ResolveVenueSpaceAsync(
        VenueSpaceResponse englishSpace,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(englishSpace);

        var overlays = await LoadOrderedOverlaysAsync<VenueSpaceTranslationPayload>(
            LocalizableEntityTypes.VenueSpace,
            englishSpace.Id,
            cultureCode,
            includeDraft,
            cancellationToken);

        return LocalizationContentMerger.MergeVenueSpace(englishSpace, overlays);
    }

    public async Task<EventPackageResponse> ResolveEventPackageAsync(
        EventPackageResponse englishPackage,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(englishPackage);

        var overlays = await LoadOrderedOverlaysAsync<EventPackageTranslationPayload>(
            LocalizableEntityTypes.EventPackage,
            englishPackage.Id,
            cultureCode,
            includeDraft,
            cancellationToken);

        return LocalizationContentMerger.MergeEventPackage(englishPackage, overlays);
    }

    public async Task<VenueVendorSummaryDto> ResolveVenueVendorAsync(
        VenueVendorSummaryDto englishVendor,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(englishVendor);

        var overlays = await LoadOrderedOverlaysAsync<VenueVendorTranslationPayload>(
            LocalizableEntityTypes.VenueVendor,
            englishVendor.Id,
            cultureCode,
            includeDraft,
            cancellationToken);

        return LocalizationContentMerger.MergeVenueVendor(englishVendor, overlays);
    }

    public async Task<VendorOfferingDto> ResolveVendorOfferingAsync(
        VendorOfferingDto englishOffering,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(englishOffering);

        var overlays = await LoadOrderedOverlaysAsync<VendorOfferingTranslationPayload>(
            LocalizableEntityTypes.VendorOffering,
            englishOffering.Id,
            cultureCode,
            includeDraft,
            cancellationToken);

        return LocalizationContentMerger.MergeVendorOffering(englishOffering, overlays);
    }

    private async Task<IReadOnlyList<TPayload>> LoadOrderedOverlaysAsync<TPayload>(
        string entityType,
        Guid entityId,
        string cultureCode,
        bool includeDraft,
        CancellationToken cancellationToken)
        where TPayload : class
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(cultureCode)
            || string.Equals(cultureCode.Trim(), LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var activeLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .OrderBy(l => l.SortOrder)
            .Select(l => MapLanguage(l))
            .ToListAsync(cancellationToken);

        var chain = LocalizationFallbackResolver.BuildChain(cultureCode, activeLanguages);
        var nonDefaultCultures = chain
            .Where(c => !string.Equals(c, LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (nonDefaultCultures.Count == 0)
        {
            return [];
        }

        var rows = await dbContext.ContentTranslations
            .AsNoTracking()
            .Where(t => t.EntityType == entityType && t.EntityId == entityId)
            .ToListAsync(cancellationToken);

        var byCulture = new Dictionary<string, ContentTranslation>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            byCulture[row.CultureCode] = row;
        }

        // Order least-specific -> most-specific so more specific cultures override parents
        var overlays = new List<TPayload>();
        for (var i = nonDefaultCultures.Count - 1; i >= 0; i--)
        {
            var code = nonDefaultCultures[i];
            if (!byCulture.TryGetValue(code, out var row))
            {
                continue;
            }

            var json = includeDraft ? row.DraftPayloadJson : row.PublishedPayloadJson;
            if (string.IsNullOrWhiteSpace(json))
            {
                continue;
            }

            var payload = TryDeserialize<TPayload>(json);
            if (payload is not null)
            {
                overlays.Add(payload);
            }
        }

        return overlays;
    }

    private Guid ResolveEffectiveEntityId(string entityType, Guid entityId)
    {
        if (entityId != Guid.Empty)
        {
            return entityId;
        }

        if (_tenantContext.TenantId.HasValue
            && (string.Equals(entityType, LocalizableEntityTypes.HomePage, StringComparison.Ordinal)
                || string.Equals(entityType, LocalizableEntityTypes.SiteNavigation, StringComparison.Ordinal)))
        {
            return _tenantContext.TenantId.Value;
        }

        return entityId;
    }

    private static SupportedLanguageDto MapLanguage(SupportedLanguage entity) =>
        new(
            Id: entity.Id,
            CultureCode: entity.CultureCode,
            ParentCultureCode: entity.ParentCultureCode,
            EnglishName: entity.EnglishName,
            NativeName: entity.NativeName,
            UrlPrefix: entity.UrlPrefix,
            IsDefault: entity.IsDefault,
            IsActive: entity.IsActive,
            SortOrder: entity.SortOrder);

    private static ContentTranslationResponse MapTranslation(ContentTranslation entity) =>
        new(
            Id: entity.Id,
            EntityType: entity.EntityType,
            EntityId: entity.EntityId,
            CultureCode: entity.CultureCode,
            DraftPayloadJson: entity.DraftPayloadJson,
            PublishedPayloadJson: entity.PublishedPayloadJson,
            IsStale: entity.IsStale,
            SourceUpdatedAtUtc: entity.SourceUpdatedAtUtc,
            UpdatedAtUtc: entity.UpdatedAtUtc,
            PublishedAtUtc: entity.PublishedAtUtc);

    private static HashSet<string> ParseEnabledCultureCodes(string? json)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return set;
        }

        var config = TryDeserialize<TenantLocalizationConfigDto>(json);
        if (config?.EnabledCultureCodes is null)
        {
            return set;
        }

        foreach (var code in config.EnabledCultureCodes)
        {
            if (!string.IsNullOrWhiteSpace(code))
            {
                set.Add(code.Trim());
            }
        }

        return set;
    }

    private static bool IsValidJsonObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasAnyNonEmptyText(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return ContainsNonEmptyString(doc.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ContainsNonEmptyString(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.String => !string.IsNullOrWhiteSpace(element.GetString()),
            JsonValueKind.Object => element.EnumerateObject().Any(prop =>
                !string.Equals(prop.Name, "BlockId", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(prop.Name, "Index", StringComparison.OrdinalIgnoreCase)
                && ContainsNonEmptyString(prop.Value)),
            JsonValueKind.Array => element.EnumerateArray().Any(ContainsNonEmptyString),
            _ => false
        };

    private async Task<(int StatusCode, string Message)?> AuthorizeTenantReadOverrideAsync(
        Guid? explicitTenantId,
        Guid resolvedTenantId,
        CancellationToken cancellationToken)
    {
        if (!explicitTenantId.HasValue)
        {
            return null;
        }

        if (_currentUserService?.IsAdministrator == true)
        {
            return null;
        }

        var isCrossTenantOverride = _tenantContext.IsResolved
            && _tenantContext.TenantId.HasValue
            && explicitTenantId.Value != _tenantContext.TenantId.Value;

        var isAuthenticatedOverrideWithoutActiveTenant = !_tenantContext.IsResolved
            && _currentUserService?.IsAuthenticated == true;

        if (!isCrossTenantOverride && !isAuthenticatedOverrideWithoutActiveTenant)
        {
            return null;
        }

        if (_currentUserService?.IsAuthenticated == true && _currentUserService.UserId.HasValue)
        {
            if (_membershipService is not null)
            {
                var hasAccess = await _membershipService.HasAccessAsync(
                    _currentUserService.UserId.Value,
                    resolvedTenantId,
                    VenueMembershipRoles.ReadOnly,
                    cancellationToken);
                if (hasAccess)
                {
                    return null;
                }
            }
            else if (_currentUserService.IsInRole(AppRoles.VenueAdmin)
                     && _currentUserService.TenantId.HasValue
                     && _currentUserService.TenantId.Value == resolvedTenantId)
            {
                return null;
            }
        }

        if (_logger is not null)
        {
            LogUnauthorizedLocalizationOverride(_logger, "Read", _currentUserService?.UserId, resolvedTenantId);
        }

        return (StatusCodes.Status403Forbidden, "Cross-tenant localization access is not permitted.");
    }

    private async Task<(int StatusCode, string Message)?> AuthorizeTenantMutationAsync(
        Guid? explicitTenantId,
        Guid resolvedTenantId,
        CancellationToken cancellationToken)
    {
        var isCrossTenantOverride = explicitTenantId.HasValue
            && _tenantContext.IsResolved
            && _tenantContext.TenantId.HasValue
            && explicitTenantId.Value != _tenantContext.TenantId.Value;

        if (isCrossTenantOverride && _currentUserService?.IsAdministrator != true)
        {
            if (_logger is not null)
            {
                LogUnauthorizedLocalizationOverride(_logger, "Mutate", _currentUserService?.UserId, resolvedTenantId);
            }

            return (StatusCodes.Status403Forbidden, "Cross-tenant localization override is not permitted.");
        }

        if (_currentUserService is null)
        {
            return null;
        }

        if (!_currentUserService.IsAuthenticated)
        {
            var hasExternalCaller = (_httpContextAccessor is null && _circuitUserAccessor is null)
                || _httpContextAccessor?.HttpContext is not null
                || _circuitUserAccessor?.User is not null;

            if (hasExternalCaller)
            {
                if (_logger is not null)
                {
                    LogUnauthorizedLocalizationOverride(_logger, "AnonymousMutate", null, resolvedTenantId);
                }

                return (StatusCodes.Status401Unauthorized, "Authentication is required to modify venue localization.");
            }

            return null;
        }

        if (_currentUserService.IsAdministrator)
        {
            return null;
        }

        if (_membershipService is not null && _currentUserService.UserId.HasValue)
        {
            var isManager = await _membershipService.HasAccessAsync(
                _currentUserService.UserId.Value,
                resolvedTenantId,
                VenueMembershipRoles.Manager,
                cancellationToken);
            if (isManager)
            {
                return null;
            }
        }
        else if (_currentUserService.IsInRole(AppRoles.VenueAdmin)
                 && _currentUserService.TenantId.HasValue
                 && _currentUserService.TenantId.Value == resolvedTenantId)
        {
            return null;
        }

        if (_logger is not null)
        {
            LogUnauthorizedLocalizationOverride(_logger, "ForbiddenMutate", _currentUserService.UserId, resolvedTenantId);
        }

        return (StatusCodes.Status403Forbidden, "You do not have permission to modify localization settings or translations for this venue.");
    }

    private async Task<(int StatusCode, string Message)?> AuthorizeSourceUpdateAsync(
        AppDbContext dbContext,
        Guid tenantId,
        string entityType,
        Guid effectiveEntityId,
        CancellationToken cancellationToken)
    {
        var standardGuard = await AuthorizeTenantMutationAsync(null, tenantId, cancellationToken);
        if (standardGuard is null)
        {
            return null;
        }

        // Vendors updating their own profile or offering legitimately trigger translation staleness.
        if (standardGuard.Value.StatusCode == StatusCodes.Status403Forbidden
            && _currentUserService is { IsAuthenticated: true, UserId: not null }
            && _currentUserService.IsInRole(AppRoles.Vendor))
        {
            var vendorUserId = _currentUserService.UserId.Value;
            if (string.Equals(entityType, LocalizableEntityTypes.VenueVendor, StringComparison.Ordinal))
            {
                var ownsVendor = await dbContext.VenueVendors
                    .AsNoTracking()
                    .AnyAsync(
                        v => v.Id == effectiveEntityId
                             && v.VendorAccount != null
                             && v.VendorAccount.UserId == vendorUserId,
                        cancellationToken);
                if (ownsVendor)
                {
                    return null;
                }
            }
            else if (string.Equals(entityType, LocalizableEntityTypes.VendorOffering, StringComparison.Ordinal))
            {
                var ownsOffering = await dbContext.VendorOfferings
                    .AsNoTracking()
                    .AnyAsync(
                        o => o.Id == effectiveEntityId
                             && o.VenueVendor != null
                             && o.VenueVendor.VendorAccount != null
                             && o.VenueVendor.VendorAccount.UserId == vendorUserId,
                        cancellationToken);
                if (ownsOffering)
                {
                    return null;
                }
            }
        }

        return standardGuard;
    }

    private static TPayload? TryDeserialize<TPayload>(string json)
        where TPayload : class
    {
        try
        {
            return JsonSerializer.Deserialize<TPayload>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Denied unauthorized localization {Action} attempt by user {UserId} targeting tenant {TenantId}")]
    private static partial void LogUnauthorizedLocalizationOverride(ILogger logger, string action, Guid? userId, Guid tenantId);
}
