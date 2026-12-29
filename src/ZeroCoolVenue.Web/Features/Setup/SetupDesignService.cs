using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Features.Homepage;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupDesignService : ISetupDesignService
{
    private const int MaxNoteLength = 500;
    private const int MaxPresetKeyLength = 100;
    private const string PresetAttestationPrefix = "preset:";
    private const string BlankStartDefaultNote = "Blank start confirmed";

    private static readonly HomePageStyleDto FallbackStyle = CreateFallbackStyle();

    private static readonly HashSet<string> AllowedButtonShapes = new(StringComparer.OrdinalIgnoreCase)
    {
        ButtonShapes.Pill,
        ButtonShapes.Rounded,
        ButtonShapes.Square
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly IHomePageService _homePageService;
    private readonly ISetupPresetProvider _presetProvider;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupDesignService> _logger;

    public SetupDesignService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IHomePageService homePageService,
        ISetupPresetProvider presetProvider,
        TimeProvider timeProvider,
        ILogger<SetupDesignService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(homePageService);
        ArgumentNullException.ThrowIfNull(presetProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _homePageService = homePageService;
        _presetProvider = presetProvider;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SetupDesignOverviewDto>> GetDesignOverviewAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupDesignOverviewDto>> ConfirmBlankStartAsync(
        ConfirmBlankDesignRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update design settings for this venue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var note = NormalizeOptional(request?.Note, MaxNoteLength) ?? BlankStartDefaultNote;

        await UpsertDesignStepCompleteAsync(
            dbContext,
            tenantId,
            SetupCompletionSources.ManualAttestation,
            note,
            actorRole,
            nowUtc,
            cancellationToken);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "StartingDesignBlankConfirmed",
            TargetType = "SetupStep",
            TargetKey = SetupStepKeys.StartingDesign,
            Summary = "Confirmed clean blank starting design.",
            MetadataJson = JsonSerializer.Serialize(new { note }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var tenantSlug = tenant.Slug;
        LogBlankDesignConfirmed(_logger, tenantSlug);

        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupDesignOverviewDto>> ApplyPresetAsync(
        ApplySetupPresetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to apply a design preset for this venue.");
        }

        var presetKey = request.PresetKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(presetKey) || presetKey.Length > MaxPresetKeyLength)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status400BadRequest,
                "A valid preset key is required.");
        }

        var preset = await _presetProvider.GetPresetByKeyAsync(presetKey, cancellationToken);
        if (preset is null)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status404NotFound,
                $"Starter preset '{presetKey}' is not available.");
        }

        var currentStyleResult = await _homePageService.GetAdminStyleAsync(cancellationToken);
        var baseStyle = currentStyleResult is { Succeeded: true, Value: not null }
            ? currentStyleResult.Value
            : FallbackStyle;

        var updatedStyle = baseStyle with
        {
            PrimaryColor = preset.PrimaryColor,
            SecondaryColor = preset.SecondaryColor,
            AccentColor = preset.AccentColor,
            HeadingFont = preset.HeadingFont,
            BodyFont = preset.BodyFont
        };

        var saveResult = await _homePageService.UpdateAdminStyleAsync(updatedStyle, cancellationToken);
        if (!saveResult.Succeeded)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                saveResult.StatusCode,
                saveResult.ErrorMessage ?? "Unable to apply starter preset style.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await UpsertDesignStepCompleteAsync(
            dbContext,
            tenantId,
            SetupCompletionSources.Automatic,
            $"{PresetAttestationPrefix}{preset.Key}",
            actorRole,
            nowUtc,
            cancellationToken);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "StartingDesignPresetApplied",
            TargetType = "SetupStep",
            TargetKey = SetupStepKeys.StartingDesign,
            Summary = $"Applied starter preset '{preset.Name}'.",
            MetadataJson = JsonSerializer.Serialize(new { presetKey = preset.Key, presetName = preset.Name }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var tenantSlug = tenant.Slug;
        var appliedKey = preset.Key;
        LogPresetApplied(_logger, tenantSlug, appliedKey);

        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupDesignOverviewDto>> SaveQuickBrandStyleAsync(
        UpdateSetupBrandStyleRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update brand colors and fonts for this venue.");
        }

        var primaryColor = request.PrimaryColor?.Trim() ?? string.Empty;
        var secondaryColor = request.SecondaryColor?.Trim() ?? string.Empty;
        var accentColor = request.AccentColor?.Trim() ?? string.Empty;
        if (!IsValidHexColor(primaryColor)
            || !IsValidHexColor(secondaryColor)
            || !IsValidHexColor(accentColor))
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status400BadRequest,
                "Primary, secondary, and accent colors must be valid 6-digit hex values (e.g. #4f5f4d).");
        }

        var headingFont = FontCatalog.ResolveSelectedValue(request.HeadingFont);
        var bodyFont = FontCatalog.ResolveSelectedValue(request.BodyFont);
        if (!FontCatalog.IsInCatalog(headingFont) || !FontCatalog.IsInCatalog(bodyFont))
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status400BadRequest,
                "Please choose heading and body fonts from the curated font catalog.");
        }

        var buttonShape = request.ButtonShape?.Trim().ToLowerInvariant() ?? ButtonShapes.Pill;
        if (!AllowedButtonShapes.Contains(buttonShape))
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status400BadRequest,
                "Button shape must be pill, rounded, or square.");
        }

        var currentStyleResult = await _homePageService.GetAdminStyleAsync(cancellationToken);
        var baseStyle = currentStyleResult is { Succeeded: true, Value: not null }
            ? currentStyleResult.Value
            : FallbackStyle;

        var updatedStyle = baseStyle with
        {
            PrimaryColor = primaryColor,
            SecondaryColor = secondaryColor,
            AccentColor = accentColor,
            HeadingFont = headingFont,
            BodyFont = bodyFont,
            ButtonShape = buttonShape
        };

        var saveResult = await _homePageService.UpdateAdminStyleAsync(updatedStyle, cancellationToken);
        if (!saveResult.Succeeded)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                saveResult.StatusCode,
                saveResult.ErrorMessage ?? "Unable to save brand colors and fonts.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await UpsertDesignStepCompleteAsync(
            dbContext,
            tenantId,
            SetupCompletionSources.Automatic,
            "Brand colors and fonts customized",
            actorRole,
            nowUtc,
            cancellationToken);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "StartingDesignBrandStyleSaved",
            TargetType = "SetupStep",
            TargetKey = SetupStepKeys.StartingDesign,
            Summary = "Saved guided brand colors, fonts, and button shape.",
            MetadataJson = JsonSerializer.Serialize(new
            {
                primaryColor,
                secondaryColor,
                accentColor,
                headingFont,
                bodyFont,
                buttonShape
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var tenantSlug = tenant.Slug;
        LogBrandStyleSaved(_logger, tenantSlug);

        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    private async Task<SetupResult<SetupDesignOverviewDto>> BuildOverviewAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupDesignOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var presetCatalog = await _presetProvider.GetAvailablePresetsAsync(cancellationToken);
        var styleResult = await _homePageService.GetAdminStyleAsync(cancellationToken);
        var currentStyle = styleResult is { Succeeded: true, Value: not null }
            ? styleResult.Value
            : FallbackStyle;

        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.StartingDesign,
                cancellationToken);

        var unconfirmedSamplePhotos = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(
                m => m.TenantId == tenantId && m.IsPublished && m.IsSample && !m.StockConfirmedAtUtc.HasValue,
                cancellationToken);

        var sampleOrDraftPackages = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(
                p => p.TenantId == tenantId && (p.IsSample || p.IsDraft),
                cancellationToken);

        var sampleOrDraftAddOns = await dbContext.VenueAddOns
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(
                a => a.TenantId == tenantId && (a.IsSample || a.IsDraft),
                cancellationToken);

        var warnings = BuildPlaceholderWarnings(
            unconfirmedSamplePhotos,
            sampleOrDraftPackages,
            sampleOrDraftAddOns);

        var placeholders = new SetupPlaceholderSummaryDto(
            UnconfirmedSamplePhotoCount: unconfirmedSamplePhotos,
            SampleOrDraftPackageCount: sampleOrDraftPackages,
            SampleOrDraftAddOnCount: sampleOrDraftAddOns,
            TotalPlaceholderCount: unconfirmedSamplePhotos + sampleOrDraftPackages + sampleOrDraftAddOns,
            Warnings: warnings);

        var hasManualAttestation = stepState is not null
            && string.Equals(stepState.CompletionSource, SetupCompletionSources.ManualAttestation, StringComparison.Ordinal)
            && string.Equals(stepState.Status, SetupStepStatuses.Complete, StringComparison.Ordinal);

        var selectedPresetKey = ExtractPresetKey(stepState?.AttestationNote);
        var isComplete = hasManualAttestation
            || tenant.IsSitePublished
            || HasNonEmptyJsonObject(tenant.ThemeJson)
            || string.Equals(stepState?.Status, SetupStepStatuses.Complete, StringComparison.Ordinal);

        var (canEdit, _) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);

        return SetupResult.Ok(new SetupDesignOverviewDto(
            VenueName: tenant.Name,
            CanEdit: canEdit,
            IsDesignComplete: isComplete,
            CompletionSource: stepState?.CompletionSource ?? (isComplete ? SetupCompletionSources.Automatic : null),
            SelectedPresetKey: selectedPresetKey,
            BlankStartConfirmed: hasManualAttestation && selectedPresetKey is null,
            CompletedAtUtc: stepState?.CompletedAtUtc,
            PresetCatalog: presetCatalog,
            CurrentStyle: currentStyle,
            Placeholders: placeholders));
    }

    private async Task UpsertDesignStepCompleteAsync(
        AppDbContext dbContext,
        Guid tenantId,
        string completionSource,
        string? note,
        string actorRole,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.StartingDesign,
                cancellationToken);

        if (stepState is null)
        {
            dbContext.VenueSetupStepStates.Add(new VenueSetupStepState
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                StepKey = SetupStepKeys.StartingDesign,
                Status = SetupStepStatuses.Complete,
                CompletionSource = completionSource,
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
            stepState.CompletionSource = completionSource;
            stepState.CompletedAtUtc ??= nowUtc;
            stepState.CompletedByUserId = _currentUserService.UserId;
            stepState.CompletedByRole = actorRole;
            stepState.AttestationNote = note;
            stepState.BlockedReason = null;
            stepState.UpdatedAtUtc = nowUtc;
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

    private static List<string> BuildPlaceholderWarnings(
        int unconfirmedSamplePhotos,
        int sampleOrDraftPackages,
        int sampleOrDraftAddOns)
    {
        var warnings = new List<string>();
        if (unconfirmedSamplePhotos > 0)
        {
            var noun = unconfirmedSamplePhotos == 1 ? "photo" : "photos";
            warnings.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{unconfirmedSamplePhotos} unconfirmed sample {noun} still need replacement or stock confirmation."));
        }

        if (sampleOrDraftPackages > 0)
        {
            var noun = sampleOrDraftPackages == 1 ? "package" : "packages";
            warnings.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{sampleOrDraftPackages} sample or draft event {noun} cannot be booked until published as real packages."));
        }

        if (sampleOrDraftAddOns > 0)
        {
            var noun = sampleOrDraftAddOns == 1 ? "add-on" : "add-ons";
            warnings.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{sampleOrDraftAddOns} sample or draft {noun} still need review before launch."));
        }

        return warnings;
    }

    private static string? ExtractPresetKey(string? note)
    {
        if (string.IsNullOrWhiteSpace(note)
            || !note.StartsWith(PresetAttestationPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var key = note[PresetAttestationPrefix.Length..].Trim();
        return key.Length == 0 ? null : key;
    }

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

    private static HomePageStyleDto CreateFallbackStyle()
    {
        var cfg = HomePageDefaults.CreateOasisThemeConfig();
        return new HomePageStyleDto(
            VenueTitle: "Your Venue",
            HeaderByline: cfg.HeaderByline,
            Tagline: cfg.Tagline,
            PrimaryColor: cfg.PrimaryColor,
            SecondaryColor: cfg.SecondaryColor,
            AccentColor: cfg.AccentColor,
            TextColor: cfg.TextColor,
            SurfaceWarmColor: cfg.SurfaceWarmColor,
            ErrorColor: cfg.ErrorColor,
            HeadingFont: cfg.HeadingFont,
            BodyFont: cfg.BodyFont,
            ButtonShape: cfg.ButtonShape,
            EnableAnimations: cfg.EnableAnimations,
            HeroOverlayOpacity: cfg.HeroOverlayOpacity,
            TourBannerOverlayOpacity: cfg.TourBannerOverlayOpacity);
    }

    private static bool IsValidHexColor(string value) =>
        HexColorRegex().IsMatch(value);

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();

    [LoggerMessage(
        EventId = 10901,
        Level = LogLevel.Information,
        Message = "Confirmed clean blank starting design for venue {VenueSlug}")]
    private static partial void LogBlankDesignConfirmed(ILogger logger, string venueSlug);

    [LoggerMessage(
        EventId = 10902,
        Level = LogLevel.Information,
        Message = "Applied starter preset {PresetKey} for venue {VenueSlug}")]
    private static partial void LogPresetApplied(ILogger logger, string venueSlug, string presetKey);

    [LoggerMessage(
        EventId = 10903,
        Level = LogLevel.Information,
        Message = "Saved guided brand style for venue {VenueSlug}")]
    private static partial void LogBrandStyleSaved(ILogger logger, string venueSlug);
}
