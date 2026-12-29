using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupLanguagesService : ISetupLanguagesService
{
    private const int MaxNoteLength = 300;
    private const int MaxFieldValueLength = 4000;
    private const string SingleLanguageAttestationNote = "Single-language site confirmed";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> SupportedSetupAreaTypes = new(StringComparer.Ordinal)
    {
        LocalizableEntityTypes.HomePage,
        LocalizableEntityTypes.SiteNavigation,
        LocalizableEntityTypes.EventPackage,
        LocalizableEntityTypes.VenueSpace,
        LocalizableEntityTypes.CmsPage
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly ILocalizationService _localizationService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupLanguagesService> _logger;

    public SetupLanguagesService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        ILocalizationService localizationService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<SetupLanguagesService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _localizationService = localizationService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SetupLanguagesOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupLanguagesOverviewDto>> UpdateEnabledLanguagesAsync(
        UpdateSetupLanguagesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update language settings for this venue.");
        }

        var updateResult = await _localizationService.UpdateTenantEnabledLanguagesAsync(
            new UpdateTenantLanguagesRequest(request.EnabledCultureCodes ?? []),
            tenantId,
            cancellationToken);

        if (!updateResult.Succeeded || updateResult.Value is null)
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                updateResult.StatusCode,
                updateResult.ErrorMessage ?? "Unable to update enabled languages.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var enabledCodes = updateResult.Value.Select(l => l.CultureCode).ToList();
        if (enabledCodes.Count > 1)
        {
            var stepState = await dbContext.VenueSetupStepStates
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Languages,
                    cancellationToken);

            if (stepState is not null)
            {
                stepState.Status = SetupStepStatuses.Complete;
                stepState.CompletionSource = SetupCompletionSources.Automatic;
                stepState.CompletedAtUtc ??= nowUtc;
                stepState.CompletedByUserId = _currentUserService.UserId;
                stepState.CompletedByRole = actorRole;
                stepState.AttestationNote = null;
                stepState.UpdatedAtUtc = nowUtc;
            }
        }

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "LanguagesUpdated",
            TargetType = "SetupLanguages",
            TargetKey = SetupStepKeys.Languages,
            Summary = string.Create(
                CultureInfo.InvariantCulture,
                $"Updated enabled site languages ({string.Join(", ", enabledCodes)})."),
            MetadataJson = JsonSerializer.Serialize(new { enabledCultureCodes = enabledCodes }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        LogLanguagesUpdated(_logger, tenantId, enabledCodes.Count);

        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupLanguagesOverviewDto>> ConfirmSingleLanguageAsync(
        ConfirmSingleLanguageRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to confirm single-language settings for this venue.");
        }

        var resetResult = await _localizationService.UpdateTenantEnabledLanguagesAsync(
            new UpdateTenantLanguagesRequest([LocalizationDefaults.DefaultCultureCode]),
            tenantId,
            cancellationToken);

        if (!resetResult.Succeeded)
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                resetResult.StatusCode,
                resetResult.ErrorMessage ?? "Unable to set English-only mode.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var note = NormalizeOptional(request?.Note, MaxNoteLength) ?? SingleLanguageAttestationNote;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Languages,
                cancellationToken);

        if (stepState is null)
        {
            dbContext.VenueSetupStepStates.Add(new VenueSetupStepState
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                StepKey = SetupStepKeys.Languages,
                Status = SetupStepStatuses.Complete,
                CompletionSource = SetupCompletionSources.ManualAttestation,
                CompletedAtUtc = nowUtc,
                CompletedByUserId = _currentUserService.UserId,
                CompletedByRole = actorRole,
                AttestationNote = note,
                UpdatedAtUtc = nowUtc
            });
        }
        else
        {
            stepState.Status = SetupStepStatuses.Complete;
            stepState.CompletionSource = SetupCompletionSources.ManualAttestation;
            stepState.CompletedAtUtc ??= nowUtc;
            stepState.CompletedByUserId = _currentUserService.UserId;
            stepState.CompletedByRole = actorRole;
            stepState.AttestationNote = note;
            stepState.BlockedReason = null;
            stepState.UpdatedAtUtc = nowUtc;
        }

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SingleLanguageConfirmed",
            TargetType = "SetupLanguages",
            TargetKey = SetupStepKeys.Languages,
            Summary = "Confirmed venue website will launch in English only.",
            MetadataJson = JsonSerializer.Serialize(new { note }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        LogSingleLanguageConfirmed(_logger, tenantId);

        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupLanguagesOverviewDto>> UpdateTranslationFlagAsync(
        UpdateTranslationFlagRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update translation flags for this venue.");
        }

        var entityType = request.EntityType?.Trim() ?? string.Empty;
        if (!SupportedSetupAreaTypes.Contains(entityType))
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status400BadRequest,
                $"Unsupported translation area type '{entityType}'.");
        }

        var workflowMode = request.WorkflowMode?.Trim() ?? string.Empty;
        if (!TranslationWorkflowModes.IsValid(workflowMode))
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status400BadRequest,
                $"Workflow mode must be '{TranslationWorkflowModes.OwnerSelf}' or '{TranslationWorkflowModes.NeedsHelp}'.");
        }

        var cultureCode = request.CultureCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(cultureCode)
            || string.Equals(cultureCode, LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase))
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status400BadRequest,
                "Translation workflow flags apply to enabled non-default languages only.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var activeLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .ToListAsync(cancellationToken);
        var activeLanguage = activeLanguages.FirstOrDefault(l =>
            string.Equals(l.CultureCode, cultureCode, StringComparison.OrdinalIgnoreCase));
        if (activeLanguage is null || activeLanguage.IsDefault)
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status400BadRequest,
                $"Culture '{cultureCode}' is not an active non-default language.");
        }

        var effectiveEntityId = ResolveEffectiveEntityId(entityType, request.EntityId, tenantId);
        var exists = await AreaEntityExistsForTenantAsync(dbContext, tenantId, entityType, effectiveEntityId, cancellationToken);
        if (!exists)
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Requested venue content area was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var note = NormalizeOptional(request.Note, MaxNoteLength);
        var config = ParseLocalizationConfig(tenant.LocalizationConfigJson);
        var enabledCodes = NormalizeEnabledCodes(config.EnabledCultureCodes);

        var flags = (config.TranslationFlags ?? [])
            .Where(f => !(string.Equals(f.EntityType, entityType, StringComparison.Ordinal)
                          && f.EntityId == effectiveEntityId
                          && string.Equals(f.CultureCode, activeLanguage.CultureCode, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (string.Equals(workflowMode, TranslationWorkflowModes.NeedsHelp, StringComparison.Ordinal) || note is not null)
        {
            flags.Add(new TranslationFlagConfigDto(
                EntityType: entityType,
                EntityId: effectiveEntityId,
                CultureCode: activeLanguage.CultureCode,
                WorkflowMode: workflowMode,
                Note: note,
                UpdatedAtUtc: nowUtc));
        }

        tenant.LocalizationConfigJson = JsonSerializer.Serialize(
            new TenantLocalizationConfigDto(enabledCodes, flags),
            JsonOptions);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "TranslationFlagUpdated",
            TargetType = entityType,
            TargetKey = $"{effectiveEntityId:N}:{activeLanguage.CultureCode}",
            Summary = $"Set translation workflow for {entityType} ({activeLanguage.CultureCode}) to {workflowMode}.",
            MetadataJson = JsonSerializer.Serialize(new { entityType, entityId = effectiveEntityId, cultureCode = activeLanguage.CultureCode, workflowMode, note }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        LogTranslationFlagUpdated(_logger, tenantId, entityType, activeLanguage.CultureCode, workflowMode);

        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupTranslationEditorDto>> GetAreaTranslationEditorAsync(
        string entityType,
        Guid entityId,
        string cultureCode,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var normalizedType = entityType?.Trim() ?? string.Empty;
        if (!SupportedSetupAreaTypes.Contains(normalizedType))
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status400BadRequest,
                $"Unsupported translation area type '{normalizedType}'.");
        }

        var trimmedCulture = cultureCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedCulture)
            || string.Equals(trimmedCulture, LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase))
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status400BadRequest,
                "Select a non-default target language to edit translations.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await BuildEditorAsync(dbContext, tenantId, normalizedType, entityId, trimmedCulture, cancellationToken);
    }

    public async Task<SetupResult<SetupTranslationEditorDto>> SaveAreaTranslationAsync(
        SaveSetupAreaTranslationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to edit translations for this venue.");
        }

        var normalizedType = request.EntityType?.Trim() ?? string.Empty;
        if (!SupportedSetupAreaTypes.Contains(normalizedType))
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status400BadRequest,
                $"Unsupported translation area type '{normalizedType}'.");
        }

        var trimmedCulture = request.CultureCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedCulture)
            || string.Equals(trimmedCulture, LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase))
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status400BadRequest,
                "Select a non-default target language to save translations.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var activeLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .ToListAsync(cancellationToken);
        var activeLanguage = activeLanguages.FirstOrDefault(l =>
            string.Equals(l.CultureCode, trimmedCulture, StringComparison.OrdinalIgnoreCase));
        if (activeLanguage is null || activeLanguage.IsDefault)
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status400BadRequest,
                $"Culture '{trimmedCulture}' is not an active non-default language.");
        }

        var effectiveEntityId = ResolveEffectiveEntityId(normalizedType, request.EntityId, tenantId);
        var existingRows = await dbContext.ContentTranslations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId
                        && t.EntityType == normalizedType
                        && t.EntityId == effectiveEntityId)
            .ToListAsync(cancellationToken);
        var existingRow = existingRows.FirstOrDefault(t =>
            string.Equals(t.CultureCode, activeLanguage.CultureCode, StringComparison.OrdinalIgnoreCase));

        var fieldValues = request.FieldValues ?? new Dictionary<string, string?>();
        var serializedPayload = await BuildSerializedPayloadAsync(
            dbContext,
            tenant,
            normalizedType,
            effectiveEntityId,
            existingRow?.DraftPayloadJson,
            fieldValues,
            cancellationToken);

        if (serializedPayload is null)
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status404NotFound,
                "Requested venue content area was not found.");
        }

        var saveResult = await _localizationService.SaveDraftTranslationAsync(
            new SaveContentTranslationRequest(
                EntityType: normalizedType,
                EntityId: effectiveEntityId,
                CultureCode: activeLanguage.CultureCode,
                DraftPayloadJson: serializedPayload,
                PublishImmediately: request.PublishImmediately),
            cancellationToken);

        if (!saveResult.Succeeded)
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                saveResult.StatusCode,
                saveResult.ErrorMessage ?? "Unable to save translation.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "TranslationSavedFromSetup",
            TargetType = normalizedType,
            TargetKey = $"{effectiveEntityId:N}:{activeLanguage.CultureCode}",
            Summary = request.PublishImmediately
                ? $"Saved and published {activeLanguage.CultureCode} translation for {normalizedType}."
                : $"Saved {activeLanguage.CultureCode} draft translation for {normalizedType}.",
            MetadataJson = JsonSerializer.Serialize(new
            {
                entityType = normalizedType,
                entityId = effectiveEntityId,
                cultureCode = activeLanguage.CultureCode,
                publishImmediately = request.PublishImmediately
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        LogTranslationSaved(_logger, tenantId, normalizedType, activeLanguage.CultureCode, request.PublishImmediately);

        return await BuildEditorAsync(dbContext, tenantId, normalizedType, effectiveEntityId, activeLanguage.CultureCode, cancellationToken);
    }

    private async Task<SetupResult<SetupLanguagesOverviewDto>> BuildOverviewAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<SetupLanguagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var activeLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.CultureCode)
            .ToListAsync(cancellationToken);

        var config = ParseLocalizationConfig(tenant.LocalizationConfigJson);
        var enabledSet = new HashSet<string>(NormalizeEnabledCodes(config.EnabledCultureCodes), StringComparer.OrdinalIgnoreCase);

        var enabledNonDefaultLanguages = activeLanguages
            .Where(l => !l.IsDefault && enabledSet.Contains(l.CultureCode))
            .ToList();

        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Languages,
                cancellationToken);

        var packages = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.IsActive)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);

        var spaces = await dbContext.VenueSpaces
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.IsActive)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);

        var cmsPages = await dbContext.CmsPages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.IsEnabled)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Title)
            .ToListAsync(cancellationToken);

        var translations = await dbContext.ContentTranslations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        var translationLookup = translations.ToDictionary(
            t => BuildAreaCultureKey(t.EntityType, t.EntityId, t.CultureCode),
            t => t,
            StringComparer.OrdinalIgnoreCase);

        var flagLookup = (config.TranslationFlags ?? [])
            .GroupBy(f => BuildAreaCultureKey(f.EntityType, f.EntityId, f.CultureCode), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);

        var homeContent = DeserializeHomeContent(tenant.HomePageConfigJson);
        var navConfig = DeserializeNavigationDraft(tenant.SiteNavigationJson);

        var rawAreas = new List<(string EntityType, Guid EntityId, string Label, string Category, bool IsSample, bool EnglishHasPlaceholder)>
        {
            (LocalizableEntityTypes.HomePage, tenantId, "Homepage", "Core Site", false, HasHomePlaceholder(homeContent)),
            (LocalizableEntityTypes.SiteNavigation, tenantId, "Site Navigation", "Core Site", false, HasNavigationPlaceholder(navConfig))
        };

        foreach (var pkg in packages)
        {
            rawAreas.Add((
                LocalizableEntityTypes.EventPackage,
                pkg.Id,
                pkg.Name,
                "Event Package",
                pkg.IsSample,
                HasPackagePlaceholder(pkg)));
        }

        foreach (var space in spaces)
        {
            rawAreas.Add((
                LocalizableEntityTypes.VenueSpace,
                space.Id,
                space.Name,
                "Venue Space",
                false,
                HasSpacePlaceholder(space)));
        }

        foreach (var page in cmsPages)
        {
            rawAreas.Add((
                LocalizableEntityTypes.CmsPage,
                page.Id,
                page.Title,
                "CMS Page",
                false,
                HasCmsPagePlaceholder(page)));
        }

        var placeholderWarnings = new List<SetupLanguageWarningDto>();
        var langStats = activeLanguages.ToDictionary(
            l => l.CultureCode,
            _ => new LanguageStatAccumulator(),
            StringComparer.OrdinalIgnoreCase);

        var areas = new List<SetupTranslationAreaDto>(rawAreas.Count);
        var totalTranslationNeeded = 0;
        var totalNeedsHelp = 0;
        var totalOwnerTodo = 0;
        var totalTranslated = 0;

        foreach (var area in rawAreas)
        {
            if (area.EnglishHasPlaceholder)
            {
                if (langStats.TryGetValue(LocalizationDefaults.DefaultCultureCode, out var enStat))
                {
                    enStat.PlaceholderWarnings++;
                }

                placeholderWarnings.Add(new SetupLanguageWarningDto(
                    CultureCode: LocalizationDefaults.DefaultCultureCode,
                    LanguageName: "English (US)",
                    EntityType: area.EntityType,
                    EntityId: area.EntityId,
                    AreaLabel: area.Label,
                    Message: $"English source copy for '{area.Label}' contains placeholder text."));
            }

            if (langStats.TryGetValue(LocalizationDefaults.DefaultCultureCode, out var enCompleteStat))
            {
                enCompleteStat.TranslatedAreas++;
            }

            var areaLanguages = new List<SetupTranslationAreaLanguageDto>(enabledNonDefaultLanguages.Count);
            foreach (var lang in enabledNonDefaultLanguages)
            {
                var key = BuildAreaCultureKey(area.EntityType, area.EntityId, lang.CultureCode);
                translationLookup.TryGetValue(key, out var row);
                flagLookup.TryGetValue(key, out var flag);

                var evaluation = EvaluateAreaLanguage(row);
                var workflowMode = flag is not null && TranslationWorkflowModes.IsValid(flag.WorkflowMode)
                    ? flag.WorkflowMode
                    : TranslationWorkflowModes.OwnerSelf;
                var workflowNote = flag?.Note;

                var stat = langStats[lang.CultureCode];
                if (evaluation.Status == SetupTranslationAreaStatuses.Translated)
                {
                    stat.TranslatedAreas++;
                    totalTranslated++;
                }
                else
                {
                    stat.TranslationNeeded++;
                    totalTranslationNeeded++;
                    if (string.Equals(workflowMode, TranslationWorkflowModes.OwnerSelf, StringComparison.Ordinal))
                    {
                        totalOwnerTodo++;
                    }
                }

                if (string.Equals(workflowMode, TranslationWorkflowModes.NeedsHelp, StringComparison.Ordinal))
                {
                    stat.NeedsHelp++;
                    totalNeedsHelp++;
                }

                if (evaluation.HasPlaceholderCopy)
                {
                    stat.PlaceholderWarnings++;
                    placeholderWarnings.Add(new SetupLanguageWarningDto(
                        CultureCode: lang.CultureCode,
                        LanguageName: lang.EnglishName,
                        EntityType: area.EntityType,
                        EntityId: area.EntityId,
                        AreaLabel: area.Label,
                        Message: $"{lang.EnglishName} ({lang.CultureCode}) copy for '{area.Label}' contains placeholder text."));
                }

                var isRtl = LocalizationDirectionHelper.IsRightToLeft(lang.CultureCode);
                areaLanguages.Add(new SetupTranslationAreaLanguageDto(
                    CultureCode: lang.CultureCode,
                    LanguageName: lang.EnglishName,
                    Direction: isRtl ? "rtl" : "ltr",
                    IsRtl: isRtl,
                    Status: evaluation.Status,
                    IsTranslationNeeded: evaluation.Status != SetupTranslationAreaStatuses.Translated,
                    IsStale: row?.IsStale ?? false,
                    HasDraft: evaluation.HasDraft,
                    HasPublished: evaluation.HasPublished,
                    HasPlaceholderCopy: evaluation.HasPlaceholderCopy,
                    WorkflowMode: workflowMode,
                    WorkflowNote: workflowNote,
                    UpdatedAtUtc: row?.UpdatedAtUtc,
                    PublishedAtUtc: row?.PublishedAtUtc));
            }

            areas.Add(new SetupTranslationAreaDto(
                EntityType: area.EntityType,
                EntityId: area.EntityId,
                AreaLabel: area.Label,
                AreaCategory: area.Category,
                IsSample: area.IsSample,
                EnglishHasPlaceholder: area.EnglishHasPlaceholder,
                Languages: areaLanguages));
        }

        var supportedLanguageDtos = activeLanguages.Select(lang =>
        {
            var isEnabled = lang.IsDefault || enabledSet.Contains(lang.CultureCode);
            var isRtl = LocalizationDirectionHelper.IsRightToLeft(lang.CultureCode);
            var stat = langStats[lang.CultureCode];
            return new SetupLanguageOptionDto(
                CultureCode: lang.CultureCode,
                EnglishName: lang.EnglishName,
                NativeName: lang.NativeName,
                UrlPrefix: lang.UrlPrefix,
                IsDefault: lang.IsDefault,
                IsEnabled: isEnabled,
                IsRtl: isRtl,
                Direction: isRtl ? "rtl" : "ltr",
                TranslatedAreaCount: isEnabled ? stat.TranslatedAreas : 0,
                TotalAreaCount: rawAreas.Count,
                TranslationNeededCount: isEnabled && !lang.IsDefault ? stat.TranslationNeeded : 0,
                NeedsHelpCount: isEnabled && !lang.IsDefault ? stat.NeedsHelp : 0,
                PlaceholderWarningCount: isEnabled ? stat.PlaceholderWarnings : 0);
        }).ToList();

        var hasManualAttestation = stepState is not null
            && string.Equals(stepState.CompletionSource, SetupCompletionSources.ManualAttestation, StringComparison.Ordinal)
            && string.Equals(stepState.Status, SetupStepStatuses.Complete, StringComparison.Ordinal);

        var singleLanguageConfirmed = hasManualAttestation && enabledNonDefaultLanguages.Count == 0;
        var hasConfiguredJson = HasNonEmptyJsonObject(tenant.LocalizationConfigJson);
        var isStepComplete = enabledNonDefaultLanguages.Count > 0 || singleLanguageConfirmed || hasConfiguredJson;
        var completionSource = singleLanguageConfirmed
            ? SetupCompletionSources.ManualAttestation
            : (isStepComplete ? SetupCompletionSources.Automatic : null);

        var (canEdit, _) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);

        var nonBlockingNote = _policyOptions.BlockGoLiveOnMissingTranslations
            ? "Platform policy currently requires enabled languages to be translated before go-live."
            : "Missing translations and 'Needs help' flags appear as review warnings and will not block your venue from going live.";

        return SetupResult.Ok(new SetupLanguagesOverviewDto(
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            CanEdit: canEdit,
            IsStepComplete: isStepComplete,
            CompletionSource: completionSource,
            SingleLanguageConfirmed: singleLanguageConfirmed,
            EnabledNonDefaultCount: enabledNonDefaultLanguages.Count,
            TotalAreaCount: rawAreas.Count,
            TotalTranslationNeededCount: totalTranslationNeeded,
            TotalNeedsHelpCount: totalNeedsHelp,
            TotalOwnerTodoCount: totalOwnerTodo,
            TotalTranslatedCount: totalTranslated,
            PlaceholderCopyWarningCount: placeholderWarnings.Count,
            BlocksGoLiveOnMissingTranslations: _policyOptions.BlockGoLiveOnMissingTranslations,
            FallbackPolicyNote: "English (en-US) is always enabled as your source language. Any blank translated field automatically falls back to English so visitors never see empty sections.",
            NonBlockingPolicyNote: nonBlockingNote,
            SupportedLanguages: supportedLanguageDtos,
            PlaceholderWarnings: placeholderWarnings,
            Areas: areas));
    }

    private static async Task<SetupResult<SetupTranslationEditorDto>> BuildEditorAsync(
        AppDbContext dbContext,
        Guid tenantId,
        string entityType,
        Guid entityId,
        string cultureCode,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var activeLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .ToListAsync(cancellationToken);
        var language = activeLanguages.FirstOrDefault(l =>
            string.Equals(l.CultureCode, cultureCode, StringComparison.OrdinalIgnoreCase));
        if (language is null || language.IsDefault)
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status400BadRequest,
                $"Culture '{cultureCode}' is not an active non-default language.");
        }

        var effectiveEntityId = ResolveEffectiveEntityId(entityType, entityId, tenantId);
        var candidateRows = await dbContext.ContentTranslations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId
                        && t.EntityType == entityType
                        && t.EntityId == effectiveEntityId)
            .ToListAsync(cancellationToken);
        var row = candidateRows.FirstOrDefault(t =>
            string.Equals(t.CultureCode, language.CultureCode, StringComparison.OrdinalIgnoreCase));

        var built = await BuildEditorFieldsAsync(dbContext, tenant, entityType, effectiveEntityId, row?.DraftPayloadJson, cancellationToken);
        if (built is null)
        {
            return SetupResult.Fail<SetupTranslationEditorDto>(
                StatusCodes.Status404NotFound,
                "Requested venue content area was not found.");
        }

        var config = ParseLocalizationConfig(tenant.LocalizationConfigJson);
        var flag = (config.TranslationFlags ?? []).LastOrDefault(f =>
            string.Equals(f.EntityType, entityType, StringComparison.Ordinal)
            && f.EntityId == effectiveEntityId
            && string.Equals(f.CultureCode, language.CultureCode, StringComparison.OrdinalIgnoreCase));

        var evaluation = EvaluateAreaLanguage(row);
        var isRtl = LocalizationDirectionHelper.IsRightToLeft(language.CultureCode);
        var displayName = string.Equals(language.EnglishName, language.NativeName, StringComparison.OrdinalIgnoreCase)
            ? language.EnglishName
            : $"{language.EnglishName} ({language.NativeName})";

        return SetupResult.Ok(new SetupTranslationEditorDto(
            EntityType: entityType,
            EntityId: effectiveEntityId,
            AreaLabel: built.Value.AreaLabel,
            CultureCode: language.CultureCode,
            LanguageDisplayName: displayName,
            Direction: isRtl ? "rtl" : "ltr",
            IsRtl: isRtl,
            Status: evaluation.Status,
            IsStale: row?.IsStale ?? false,
            HasPublished: evaluation.HasPublished,
            WorkflowMode: flag is not null && TranslationWorkflowModes.IsValid(flag.WorkflowMode)
                ? flag.WorkflowMode
                : TranslationWorkflowModes.OwnerSelf,
            WorkflowNote: flag?.Note,
            UpdatedAtUtc: row?.UpdatedAtUtc,
            PublishedAtUtc: row?.PublishedAtUtc,
            Fields: built.Value.Fields));
    }

    private static async Task<bool> AreaEntityExistsForTenantAsync(
        AppDbContext dbContext,
        Guid tenantId,
        string entityType,
        Guid effectiveEntityId,
        CancellationToken cancellationToken) =>
        entityType switch
        {
            LocalizableEntityTypes.HomePage => effectiveEntityId == tenantId,
            LocalizableEntityTypes.SiteNavigation => effectiveEntityId == tenantId,
            LocalizableEntityTypes.EventPackage => await dbContext.EventPackages
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(p => p.TenantId == tenantId && p.Id == effectiveEntityId, cancellationToken),
            LocalizableEntityTypes.VenueSpace => await dbContext.VenueSpaces
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(s => s.TenantId == tenantId && s.Id == effectiveEntityId, cancellationToken),
            LocalizableEntityTypes.CmsPage => await dbContext.CmsPages
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(p => p.TenantId == tenantId && p.Id == effectiveEntityId, cancellationToken),
            _ => false
        };

    private static (string Status, bool HasDraft, bool HasPublished, bool HasPlaceholderCopy) EvaluateAreaLanguage(
        ContentTranslation? row)
    {
        if (row is null)
        {
            return (SetupTranslationAreaStatuses.TranslationNeeded, false, false, false);
        }

        var hasDraft = HasAnyNonEmptyJsonText(row.DraftPayloadJson);
        var hasPublished = HasAnyNonEmptyJsonText(row.PublishedPayloadJson);
        var hasPlaceholder = TranslationPlaceholderDetector.ContainsPlaceholderInJson(row.DraftPayloadJson)
            || TranslationPlaceholderDetector.ContainsPlaceholderInJson(row.PublishedPayloadJson);

        if (!hasDraft && !hasPublished)
        {
            return (SetupTranslationAreaStatuses.TranslationNeeded, false, false, false);
        }

        if (row.IsStale)
        {
            return (SetupTranslationAreaStatuses.NeedsRefresh, hasDraft, hasPublished, hasPlaceholder);
        }

        if (hasPlaceholder)
        {
            return (SetupTranslationAreaStatuses.TranslatedWithPlaceholder, hasDraft, hasPublished, true);
        }

        if (!hasPublished)
        {
            return (SetupTranslationAreaStatuses.DraftOnly, hasDraft, false, false);
        }

        return (SetupTranslationAreaStatuses.Translated, hasDraft, true, false);
    }

    private static TenantLocalizationConfigDto ParseLocalizationConfig(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new TenantLocalizationConfigDto([LocalizationDefaults.DefaultCultureCode], []);
        }

        var parsed = TryDeserialize<TenantLocalizationConfigDto>(json);
        return parsed is null
            ? new TenantLocalizationConfigDto([LocalizationDefaults.DefaultCultureCode], [])
            : parsed;
    }

    private static List<string> NormalizeEnabledCodes(IReadOnlyList<string>? codes)
    {
        var list = new List<string> { LocalizationDefaults.DefaultCultureCode };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { LocalizationDefaults.DefaultCultureCode };

        if (codes is not null)
        {
            foreach (var code in codes)
            {
                var trimmed = code?.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add(trimmed))
                {
                    list.Add(trimmed);
                }
            }
        }

        return list;
    }

    private static Guid ResolveEffectiveEntityId(string entityType, Guid entityId, Guid tenantId)
    {
        if (string.Equals(entityType, LocalizableEntityTypes.HomePage, StringComparison.Ordinal)
            || string.Equals(entityType, LocalizableEntityTypes.SiteNavigation, StringComparison.Ordinal))
        {
            return tenantId;
        }

        return entityId;
    }

    private static string BuildAreaCultureKey(string entityType, Guid entityId, string cultureCode) =>
        $"{entityType}|{entityId:N}|{cultureCode.Trim().ToLowerInvariant()}";

    private static bool HasAnyNonEmptyJsonText(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return ElementHasNonEmptyString(doc.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ElementHasNonEmptyString(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.String => !string.IsNullOrWhiteSpace(element.GetString()),
            JsonValueKind.Object => element.EnumerateObject().Any(prop =>
                !string.Equals(prop.Name, "BlockId", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(prop.Name, "Index", StringComparison.OrdinalIgnoreCase)
                && ElementHasNonEmptyString(prop.Value)),
            JsonValueKind.Array => element.EnumerateArray().Any(ElementHasNonEmptyString),
            _ => false
        };

    private static bool HasNonEmptyJsonObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        var trimmed = json.Trim();
        return trimmed.Length > 2 && !string.Equals(trimmed, "{}", StringComparison.Ordinal);
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static T? TryDeserialize<T>(string json)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private bool TryGetTenantId(out Guid tenantId)
    {
        if (!_tenantContext.IsResolved || _tenantContext.IsPlatformRoot || !_tenantContext.TenantId.HasValue)
        {
            tenantId = Guid.Empty;
            return false;
        }

        tenantId = _tenantContext.TenantId.Value;
        return true;
    }

    private async Task<(bool CanEdit, string ActorRole)> ResolveWriteCapabilityAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.IsAdministrator)
        {
            return (true, AppRoles.Administrator);
        }

        if (_currentUserService.UserId is not Guid userId)
        {
            return (false, VenueMembershipRoles.ReadOnly);
        }

        var membership = await _membershipService.GetMembershipAsync(userId, tenantId, cancellationToken);
        if (membership is null)
        {
            return (false, VenueMembershipRoles.ReadOnly);
        }

        return (VenueMembershipRoles.CanWrite(membership.Role), membership.Role);
    }

    private sealed class LanguageStatAccumulator
    {
        public int TranslatedAreas { get; set; }
        public int TranslationNeeded { get; set; }
        public int NeedsHelp { get; set; }
        public int PlaceholderWarnings { get; set; }
    }

    [LoggerMessage(
        EventId = 11201,
        Level = LogLevel.Information,
        Message = "Updated enabled setup languages for tenant {TenantId} ({EnabledCount} active)")]
    private static partial void LogLanguagesUpdated(ILogger logger, Guid tenantId, int enabledCount);

    [LoggerMessage(
        EventId = 11202,
        Level = LogLevel.Information,
        Message = "Confirmed single-language English-only setup for tenant {TenantId}")]
    private static partial void LogSingleLanguageConfirmed(ILogger logger, Guid tenantId);

    [LoggerMessage(
        EventId = 11203,
        Level = LogLevel.Information,
        Message = "Updated translation flag for tenant {TenantId}, entity {EntityType}, culture {CultureCode} to {WorkflowMode}")]
    private static partial void LogTranslationFlagUpdated(ILogger logger, Guid tenantId, string entityType, string cultureCode, string workflowMode);

    [LoggerMessage(
        EventId = 11204,
        Level = LogLevel.Information,
        Message = "Saved setup translation for tenant {TenantId}, entity {EntityType}, culture {CultureCode}, published={Published}")]
    private static partial void LogTranslationSaved(ILogger logger, Guid tenantId, string entityType, string cultureCode, bool published);
}
