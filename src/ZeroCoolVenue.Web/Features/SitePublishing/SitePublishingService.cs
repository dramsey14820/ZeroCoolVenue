using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Features.Cms;
using ZeroCoolVenue.Web.Features.Homepage;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.SitePublishing;

public sealed partial class SitePublishingService : ISitePublishingService
{
    private const int MaxLabelLength = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> AllowedButtonShapes = new(StringComparer.OrdinalIgnoreCase)
    {
        ButtonShapes.Pill,
        ButtonShapes.Rounded,
        ButtonShapes.Square
    };

    private static readonly HashSet<string> AllowedUsageScopes = new(StringComparer.OrdinalIgnoreCase)
    {
        MediaUsageScopes.Gallery,
        MediaUsageScopes.CmsAsset,
        MediaUsageScopes.Both,
        MediaUsageScopes.EventSheet
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantResolver _tenantResolver;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _timeProvider;
    private readonly SelfServeSetupPolicyOptions _setupPolicyOptions;

    public SitePublishingService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ITenantResolver tenantResolver,
        ICurrentUserService currentUserService,
        TimeProvider timeProvider,
        IOptions<SelfServeSetupPolicyOptions>? setupPolicyOptions = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _tenantResolver = tenantResolver;
        _currentUserService = currentUserService;
        _timeProvider = timeProvider;
        _setupPolicyOptions = setupPolicyOptions?.Value ?? new SelfServeSetupPolicyOptions();
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();

    [GeneratedRegex("^[A-Za-z0-9 ,'\"\\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex FontFamilyRegex();

    public async Task<SitePublishingResult<SitePublishingStatusDto>> GetStatusAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return SitePublishingResult.Fail<SitePublishingStatusDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SitePublishingResult.Fail<SitePublishingStatusDto>(
                StatusCodes.Status404NotFound,
                "Tenant not found.");
        }

        var versionNumbers = await dbContext.SiteVersionSnapshots
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .Select(s => s.VersionNumber)
            .ToListAsync(cancellationToken);

        return SitePublishingResult.Ok(BuildStatusDto(tenant, versionNumbers));
    }

    public async Task<SitePublishingResult<SiteDraftResponse>> GetDraftAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return SitePublishingResult.Fail<SiteDraftResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SitePublishingResult.Fail<SiteDraftResponse>(
                StatusCodes.Status404NotFound,
                "Tenant not found.");
        }

        var mediaRows = await LoadTenantMediaNoTrackingAsync(dbContext, tenantId, cancellationToken);
        var hasDraft = !string.IsNullOrWhiteSpace(tenant.SiteDraftJson);
        var payload = TryDeserializeSnapshot(tenant.SiteDraftJson)
            ?? BuildLiveSnapshotPayload(tenant, mediaRows);

        return SitePublishingResult.Ok(new SiteDraftResponse(
            TenantId: tenant.Id,
            HasUnpublishedDraft: hasDraft,
            DraftUpdatedAtUtc: tenant.SiteDraftUpdatedAtUtc,
            Payload: payload));
    }

    public async Task<SitePublishingResult<SiteDraftResponse>> SaveDraftAsync(
        SaveSiteDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return SitePublishingResult.Fail<SiteDraftResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var validationError = ValidateDraftRequest(request);
        if (validationError is not null)
        {
            return SitePublishingResult.Fail<SiteDraftResponse>(
                StatusCodes.Status400BadRequest,
                validationError);
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SitePublishingResult.Fail<SiteDraftResponse>(
                StatusCodes.Status404NotFound,
                "Tenant not found.");
        }

        var mediaRows = await LoadTenantMediaNoTrackingAsync(dbContext, tenantId, cancellationToken);
        var basePayload = TryDeserializeSnapshot(tenant.SiteDraftJson)
            ?? BuildLiveSnapshotPayload(tenant, mediaRows);

        var merged = MergeDraftPayload(basePayload, request, mediaRows);
        var now = _timeProvider.GetUtcNow();

        tenant.SiteDraftJson = JsonSerializer.Serialize(merged);
        tenant.SiteDraftUpdatedAtUtc = now;

        await dbContext.SaveChangesAsync(cancellationToken);

        return SitePublishingResult.Ok(new SiteDraftResponse(
            TenantId: tenant.Id,
            HasUnpublishedDraft: true,
            DraftUpdatedAtUtc: now,
            Payload: merged));
    }

    public async Task<SitePublishingResult<SitePublishingStatusDto>> DiscardDraftAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return SitePublishingResult.Fail<SitePublishingStatusDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SitePublishingResult.Fail<SitePublishingStatusDto>(
                StatusCodes.Status404NotFound,
                "Tenant not found.");
        }

        tenant.SiteDraftJson = null;
        tenant.SiteDraftUpdatedAtUtc = null;
        await dbContext.SaveChangesAsync(cancellationToken);

        var versionNumbers = await dbContext.SiteVersionSnapshots
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .Select(s => s.VersionNumber)
            .ToListAsync(cancellationToken);

        return SitePublishingResult.Ok(BuildStatusDto(tenant, versionNumbers));
    }

    public async Task<SitePublishingResult<SiteVersionSummaryDto>> PublishDraftAsync(
        PublishSiteDraftRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                StatusCodes.Status404NotFound,
                "Tenant not found.");
        }

        if (!tenant.IsSitePublished)
        {
            var effectiveGateMode = SetupChecklistService.ResolveEffectiveGoLiveGateMode(tenant, _setupPolicyOptions);
            if (!string.Equals(effectiveGateMode, GoLiveGateModes.AutoApprove, StringComparison.Ordinal))
            {
                return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                    StatusCodes.Status403Forbidden,
                    "First-time go-live requires completing the Setup Checklist and submitting for review at /admin/setup.");
            }
        }

        var hasDraft = !string.IsNullOrWhiteSpace(tenant.SiteDraftJson);
        if (!hasDraft && tenant.IsSitePublished)
        {
            return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                StatusCodes.Status400BadRequest,
                "There are no unpublished draft changes to publish.");
        }

        var mediaRows = (await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId)
            .ToListAsync(cancellationToken))
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.CreatedAtUtc)
            .ToList();

        var payloadToPublish = hasDraft
            ? TryDeserializeSnapshot(tenant.SiteDraftJson)
            : BuildLiveSnapshotPayload(tenant, mediaRows);

        if (payloadToPublish is null)
        {
            return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                StatusCodes.Status400BadRequest,
                "Stored draft payload could not be parsed.");
        }

        var existingSnapshots = await dbContext.SiteVersionSnapshots
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .OrderByDescending(s => s.VersionNumber)
            .ToListAsync(cancellationToken);

        var now = _timeProvider.GetUtcNow();
        var nextVersion = (existingSnapshots.FirstOrDefault()?.VersionNumber ?? 0) + 1;
        var allSnapshots = new List<SiteVersionSnapshot>(existingSnapshots);

        if (tenant.IsSitePublished && existingSnapshots.Count == 0)
        {
            var baselinePayload = BuildLiveSnapshotPayload(tenant, mediaRows);
            var baselineSnapshot = new SiteVersionSnapshot
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                VersionNumber = 1,
                Label = "Initial published version",
                SnapshotJson = JsonSerializer.Serialize(baselinePayload),
                CreatedByUserId = null,
                CreatedByName = "System",
                CreatedAtUtc = tenant.SitePublishedAtUtc ?? tenant.CreatedAtUtc
            };

            dbContext.SiteVersionSnapshots.Add(baselineSnapshot);
            allSnapshots.Add(baselineSnapshot);
            nextVersion = 2;
        }

        ApplySnapshotToLiveTenant(tenant, payloadToPublish, now);
        ApplyMediaStatesNonDestructively(mediaRows, payloadToPublish.MediaStates, unpublishUnlistedMedia: false);

        tenant.SiteDraftJson = null;
        tenant.SiteDraftUpdatedAtUtc = null;
        tenant.IsSitePublished = true;
        tenant.SitePublishedAtUtc = now;

        var requestedLabel = request?.Label?.Trim();
        var effectiveLabel = string.IsNullOrWhiteSpace(requestedLabel)
            ? $"Published version #{nextVersion}"
            : requestedLabel.Length > MaxLabelLength
                ? requestedLabel[..MaxLabelLength]
                : requestedLabel;

        var publishedPayload = BuildLiveSnapshotPayload(tenant, mediaRows);
        var newSnapshot = new SiteVersionSnapshot
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VersionNumber = nextVersion,
            Label = effectiveLabel,
            SnapshotJson = JsonSerializer.Serialize(publishedPayload),
            CreatedByUserId = _currentUserService.UserId,
            CreatedByName = _currentUserService.FullName,
            CreatedAtUtc = now
        };

        dbContext.SiteVersionSnapshots.Add(newSnapshot);
        allSnapshots.Add(newSnapshot);

        PruneExcessSnapshots(dbContext, allSnapshots);

        await dbContext.SaveChangesAsync(cancellationToken);
        EvictTenantCaches(tenant);

        return SitePublishingResult.Ok(MapVersionSummary(newSnapshot, publishedPayload));
    }

    public async Task<SitePublishingResult<IReadOnlyList<SiteVersionSummaryDto>>> GetVersionsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return SitePublishingResult.Fail<IReadOnlyList<SiteVersionSummaryDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var snapshots = await dbContext.SiteVersionSnapshots
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .OrderByDescending(s => s.VersionNumber)
            .Take(SitePublishingConstants.MaxRetainedVersions)
            .ToListAsync(cancellationToken);

        IReadOnlyList<SiteVersionSummaryDto> items = snapshots
            .Select(s => MapVersionSummary(s, TryDeserializeSnapshot(s.SnapshotJson)))
            .ToList();

        return SitePublishingResult.Ok(items);
    }

    public async Task<SitePublishingResult<SiteVersionDetailDto>> GetVersionDetailAsync(
        Guid versionId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return SitePublishingResult.Fail<SiteVersionDetailDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var snapshot = await dbContext.SiteVersionSnapshots
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == versionId && s.TenantId == tenantId, cancellationToken);

        if (snapshot is null)
        {
            return SitePublishingResult.Fail<SiteVersionDetailDto>(
                StatusCodes.Status404NotFound,
                "Site version snapshot not found.");
        }

        var payload = TryDeserializeSnapshot(snapshot.SnapshotJson);
        if (payload is null)
        {
            return SitePublishingResult.Fail<SiteVersionDetailDto>(
                StatusCodes.Status500InternalServerError,
                "Site version snapshot payload is corrupt.");
        }

        return SitePublishingResult.Ok(new SiteVersionDetailDto(
            Id: snapshot.Id,
            VersionNumber: snapshot.VersionNumber,
            Label: snapshot.Label,
            CreatedByUserId: snapshot.CreatedByUserId,
            CreatedByName: snapshot.CreatedByName,
            CreatedAtUtc: snapshot.CreatedAtUtc,
            Payload: payload));
    }

    public async Task<SitePublishingResult<SiteVersionSummaryDto>> RestoreVersionAsync(
        Guid versionId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var targetSnapshot = await dbContext.SiteVersionSnapshots
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == versionId && s.TenantId == tenantId, cancellationToken);

        if (targetSnapshot is null)
        {
            return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                StatusCodes.Status404NotFound,
                "Site version snapshot not found.");
        }

        var targetPayload = TryDeserializeSnapshot(targetSnapshot.SnapshotJson);
        if (targetPayload is null)
        {
            return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                StatusCodes.Status400BadRequest,
                "Target version snapshot payload is invalid.");
        }

        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                StatusCodes.Status404NotFound,
                "Tenant not found.");
        }

        if (!tenant.IsSitePublished)
        {
            var effectiveGateMode = SetupChecklistService.ResolveEffectiveGoLiveGateMode(tenant, _setupPolicyOptions);
            if (!string.Equals(effectiveGateMode, GoLiveGateModes.AutoApprove, StringComparison.Ordinal))
            {
                return SitePublishingResult.Fail<SiteVersionSummaryDto>(
                    StatusCodes.Status403Forbidden,
                    "First-time go-live requires completing the Setup Checklist and submitting for review at /admin/setup.");
            }
        }

        var mediaRows = (await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId)
            .ToListAsync(cancellationToken))
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.CreatedAtUtc)
            .ToList();

        var now = _timeProvider.GetUtcNow();

        ApplySnapshotToLiveTenant(tenant, targetPayload, now);
        ApplyMediaStatesNonDestructively(mediaRows, targetPayload.MediaStates, unpublishUnlistedMedia: true);

        tenant.SiteDraftJson = null;
        tenant.SiteDraftUpdatedAtUtc = null;
        tenant.IsSitePublished = true;
        tenant.SitePublishedAtUtc = now;

        var existingSnapshots = await dbContext.SiteVersionSnapshots
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .OrderByDescending(s => s.VersionNumber)
            .ToListAsync(cancellationToken);

        var nextVersion = (existingSnapshots.FirstOrDefault()?.VersionNumber ?? 0) + 1;
        var restoredSnapshot = new SiteVersionSnapshot
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VersionNumber = nextVersion,
            Label = $"Restored from version #{targetSnapshot.VersionNumber}",
            SnapshotJson = JsonSerializer.Serialize(targetPayload),
            CreatedByUserId = _currentUserService.UserId,
            CreatedByName = _currentUserService.FullName,
            CreatedAtUtc = now
        };

        dbContext.SiteVersionSnapshots.Add(restoredSnapshot);
        existingSnapshots.Add(restoredSnapshot);
        PruneExcessSnapshots(dbContext, existingSnapshots);

        await dbContext.SaveChangesAsync(cancellationToken);
        EvictTenantCaches(tenant);

        return SitePublishingResult.Ok(MapVersionSummary(restoredSnapshot, targetPayload));
    }

    public async Task<SiteSnapshotPayload?> GetAuthorizedDraftSnapshotAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var draftJson = await dbContext.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId && t.IsActive)
            .Select(t => t.SiteDraftJson)
            .FirstOrDefaultAsync(cancellationToken);

        return TryDeserializeSnapshot(draftJson);
    }

    public static TenantThemeSnapshot BuildDraftThemeSnapshot(SiteSnapshotPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var style = payload.Style;

        return new TenantThemeSnapshot(
            VenueName: string.IsNullOrWhiteSpace(style.VenueTitle) ? payload.VenueName : style.VenueTitle,
            Tagline: style.Tagline,
            PrimaryColor: style.PrimaryColor,
            SecondaryColor: style.SecondaryColor,
            AccentColor: style.AccentColor,
            TextColor: style.TextColor,
            HeadingFont: style.HeadingFont,
            BodyFont: style.BodyFont,
            HeaderByline: string.IsNullOrWhiteSpace(style.HeaderByline) ? "Luxury Wedding and Event Venue" : style.HeaderByline,
            SurfaceWarmColor: string.IsNullOrWhiteSpace(style.SurfaceWarmColor) ? "#f4ede3" : style.SurfaceWarmColor,
            ErrorColor: string.IsNullOrWhiteSpace(style.ErrorColor) ? "#600a0a" : style.ErrorColor,
            ButtonShape: string.IsNullOrWhiteSpace(style.ButtonShape) ? ButtonShapes.Pill : style.ButtonShape,
            EnableAnimations: style.EnableAnimations,
            HeroOverlayOpacity: style.HeroOverlayOpacity,
            TourBannerOverlayOpacity: style.TourBannerOverlayOpacity,
            FilmSectionBg: style.FilmSectionBg,
            AboutSectionBg: style.AboutSectionBg,
            ExperiencesSectionBg: style.ExperiencesSectionBg,
            GallerySectionBg: style.GallerySectionBg,
            FooterBg: style.FooterBg,
            LogoUrl: style.LogoUrl,
            FaviconUrl: style.FaviconUrl,
            HeaderVariant: string.IsNullOrWhiteSpace(style.HeaderVariant) ? HeaderVariants.Floating : style.HeaderVariant,
            FooterVariant: string.IsNullOrWhiteSpace(style.FooterVariant) ? FooterVariants.Classic : style.FooterVariant);
    }

    public static HomePageResponse BuildDraftHomePageResponse(
        Guid tenantId,
        string tenantSlug,
        SiteSnapshotPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        return new HomePageResponse(
            TenantId: tenantId,
            TenantSlug: tenantSlug,
            ContactPhone: payload.ContactPhone,
            ContactEmail: payload.ContactEmail,
            AddressLine: payload.AddressLine,
            CityStateZip: payload.CityStateZip,
            Style: payload.Style,
            Content: payload.HomePageContent);
    }

    private void EvictTenantCaches(Tenant tenant)
    {
        _tenantResolver.EvictSlug(tenant.Slug);
        foreach (var domain in tenant.Domains)
        {
            _tenantResolver.EvictHost(domain.HostName);
        }
    }

    private static void PruneExcessSnapshots(AppDbContext dbContext, List<SiteVersionSnapshot> snapshots)
    {
        if (snapshots.Count <= SitePublishingConstants.MaxRetainedVersions)
        {
            return;
        }

        var toRemove = snapshots
            .OrderByDescending(s => s.VersionNumber)
            .Skip(SitePublishingConstants.MaxRetainedVersions)
            .ToList();

        if (toRemove.Count > 0)
        {
            dbContext.SiteVersionSnapshots.RemoveRange(toRemove);
        }
    }

    private static void ApplySnapshotToLiveTenant(
        Tenant tenant,
        SiteSnapshotPayload payload,
        DateTimeOffset now)
    {
        var style = payload.Style;
        tenant.Name = string.IsNullOrWhiteSpace(payload.VenueName) ? style.VenueTitle.Trim() : payload.VenueName.Trim();
        tenant.TimeZoneId = string.IsNullOrWhiteSpace(payload.TimeZoneId) ? tenant.TimeZoneId : payload.TimeZoneId.Trim();
        tenant.ContactPhone = payload.ContactPhone?.Trim() ?? string.Empty;
        tenant.ContactEmail = payload.ContactEmail?.Trim() ?? string.Empty;
        tenant.AddressLine = payload.AddressLine?.Trim() ?? string.Empty;
        tenant.CityStateZip = payload.CityStateZip?.Trim() ?? string.Empty;

        var themeConfig = new TenantThemeConfig(
            Tagline: style.Tagline,
            PrimaryColor: style.PrimaryColor,
            SecondaryColor: style.SecondaryColor,
            AccentColor: style.AccentColor,
            TextColor: style.TextColor,
            HeadingFont: style.HeadingFont,
            BodyFont: style.BodyFont,
            LogoUrl: style.LogoUrl,
            FaviconUrl: style.FaviconUrl,
            HeaderByline: style.HeaderByline,
            SurfaceWarmColor: style.SurfaceWarmColor,
            ErrorColor: style.ErrorColor,
            ButtonShape: style.ButtonShape,
            EnableAnimations: style.EnableAnimations,
            HeroOverlayOpacity: style.HeroOverlayOpacity,
            TourBannerOverlayOpacity: style.TourBannerOverlayOpacity,
            FilmSectionBg: style.FilmSectionBg,
            AboutSectionBg: style.AboutSectionBg,
            ExperiencesSectionBg: style.ExperiencesSectionBg,
            GallerySectionBg: style.GallerySectionBg,
            FooterBg: style.FooterBg,
            HeaderVariant: style.HeaderVariant,
            FooterVariant: style.FooterVariant,
            IncludeInOwnerPublicDirectory: payload.IncludeInOwnerPublicDirectory);

        var bookingRules = new TenantBookingRules(
            AllowedDaysOfWeek: payload.BookingRules.AllowedDaysOfWeek.Distinct().Order().ToList(),
            StartHourLocal: payload.BookingRules.StartHourLocal,
            EndHourLocal: payload.BookingRules.EndHourLocal,
            SlotDurationMinutes: payload.BookingRules.SlotDurationMinutes,
            MinLeadHours: payload.BookingRules.MinLeadHours);

        var paymentRules = new TenantPaymentRules(
            DepositAmountCents: payload.PaymentRules.DepositAmountCents,
            DepositNonRefundable: payload.PaymentRules.DepositNonRefundable,
            BalanceDueDaysBeforeEvent: payload.PaymentRules.BalanceDueDaysBeforeEvent);

        tenant.ThemeJson = JsonSerializer.Serialize(themeConfig);
        tenant.BookingRulesJson = JsonSerializer.Serialize(bookingRules);
        tenant.PaymentRulesJson = JsonSerializer.Serialize(paymentRules);
        tenant.HomePageConfigJson = JsonSerializer.Serialize(payload.HomePageContent);
        tenant.SiteNavigationJson = CmsDefaults.SerializePublishedNavigationEnvelope(payload.Navigation, now);
    }

    private static void ApplyMediaStatesNonDestructively(
        List<GalleryMedia> mediaRows,
        IReadOnlyList<SiteMediaStateDto>? mediaStates,
        bool unpublishUnlistedMedia)
    {
        if (mediaRows.Count == 0 || mediaStates is null)
        {
            return;
        }

        var stateById = mediaStates.ToDictionary(s => s.MediaId);
        foreach (var row in mediaRows)
        {
            if (stateById.TryGetValue(row.Id, out var state))
            {
                row.Title = state.Title.Trim();
                row.Category = state.Category.Trim();
                row.AltText = state.AltText.Trim();
                row.SortOrder = state.SortOrder;
                row.IsPublished = state.IsPublished;
                row.UsageScope = NormalizeUsageScope(state.UsageScope);
            }
            else if (unpublishUnlistedMedia)
            {
                // Non-destructive rollback: keep newer uploaded rows & storage blobs intact, hide from public gallery.
                row.IsPublished = false;
            }
        }
    }

    private static SiteSnapshotPayload MergeDraftPayload(
        SiteSnapshotPayload current,
        SaveSiteDraftRequest request,
        List<GalleryMedia> tenantMedia)
    {
        var venueName = current.VenueName;
        var timeZoneId = current.TimeZoneId;
        var contactPhone = current.ContactPhone;
        var contactEmail = current.ContactEmail;
        var addressLine = current.AddressLine;
        var cityStateZip = current.CityStateZip;
        var style = current.Style;
        var includeInOwnerPublicDirectory = current.IncludeInOwnerPublicDirectory;
        var bookingRules = current.BookingRules;
        var paymentRules = current.PaymentRules;
        var homeContent = current.HomePageContent;
        var navigation = current.Navigation;
        var mediaStates = current.MediaStates;

        if (request.VenueSettings is { } vs)
        {
            venueName = vs.Name.Trim();
            timeZoneId = vs.TimeZoneId.Trim();
            contactPhone = vs.ContactPhone?.Trim() ?? string.Empty;
            contactEmail = vs.ContactEmail?.Trim() ?? string.Empty;
            addressLine = vs.AddressLine?.Trim() ?? string.Empty;
            cityStateZip = vs.CityStateZip?.Trim() ?? string.Empty;
            includeInOwnerPublicDirectory = vs.Branding.IncludeInOwnerPublicDirectory;
            style = style with
            {
                VenueTitle = venueName,
                Tagline = vs.Branding.Tagline.Trim(),
                PrimaryColor = vs.Branding.PrimaryColor.Trim(),
                SecondaryColor = vs.Branding.SecondaryColor.Trim(),
                AccentColor = vs.Branding.AccentColor.Trim(),
                TextColor = vs.Branding.TextColor.Trim(),
                HeadingFont = vs.Branding.HeadingFont.Trim(),
                BodyFont = vs.Branding.BodyFont.Trim(),
                LogoUrl = NormalizeOptional(vs.Branding.LogoUrl),
                FaviconUrl = NormalizeOptional(vs.Branding.FaviconUrl)
            };
            bookingRules = new VenueBookingRulesDto(
                vs.BookingRules.AllowedDaysOfWeek.Distinct().Order().ToList(),
                vs.BookingRules.StartHourLocal,
                vs.BookingRules.EndHourLocal,
                vs.BookingRules.SlotDurationMinutes,
                vs.BookingRules.MinLeadHours);
            paymentRules = new VenuePaymentRulesDto(
                vs.PaymentRules.DepositAmountCents,
                vs.PaymentRules.DepositNonRefundable,
                vs.PaymentRules.BalanceDueDaysBeforeEvent);
        }

        if (request.HomePageStyle is { } hs)
        {
            style = NormalizeStyle(hs);
            venueName = style.VenueTitle;
        }

        if (request.HomePageContent is { } hc)
        {
            homeContent = hc;
        }

        if (request.Navigation is { } nav)
        {
            navigation = nav;
        }

        if (request.MediaStates is { } updatedMedia)
        {
            var validTenantIds = tenantMedia.Select(m => m.Id).ToHashSet();
            var mergedById = mediaStates.ToDictionary(m => m.MediaId);

            foreach (var item in updatedMedia)
            {
                if (!validTenantIds.Contains(item.MediaId))
                {
                    continue;
                }

                mergedById[item.MediaId] = item with
                {
                    Title = item.Title.Trim(),
                    Category = item.Category.Trim(),
                    AltText = item.AltText.Trim(),
                    UsageScope = NormalizeUsageScope(item.UsageScope)
                };
            }

            mediaStates = mergedById.Values
                .OrderBy(m => m.SortOrder)
                .ThenBy(m => m.MediaId)
                .ToList();
        }

        return new SiteSnapshotPayload(
            VenueName: venueName,
            TimeZoneId: timeZoneId,
            ContactPhone: contactPhone,
            ContactEmail: contactEmail,
            AddressLine: addressLine,
            CityStateZip: cityStateZip,
            Style: style,
            IncludeInOwnerPublicDirectory: includeInOwnerPublicDirectory,
            BookingRules: bookingRules,
            PaymentRules: paymentRules,
            HomePageContent: homeContent,
            Navigation: navigation,
            MediaStates: mediaStates);
    }

    private static SiteSnapshotPayload BuildLiveSnapshotPayload(
        Tenant tenant,
        List<GalleryMedia> mediaRows)
    {
        var theme = DeserializeTheme(tenant.ThemeJson);
        var booking = DeserializeBookingRules(tenant.BookingRulesJson);
        var payment = DeserializePaymentRules(tenant.PaymentRulesJson);
        var homeContent = DeserializeHomeContent(tenant, theme);
        var navigation = DeserializePublishedNavigation(tenant.SiteNavigationJson);

        var style = new HomePageStyleDto(
            VenueTitle: tenant.Name,
            HeaderByline: string.IsNullOrWhiteSpace(theme.HeaderByline) ? "Luxury Wedding and Event Venue" : theme.HeaderByline,
            Tagline: theme.Tagline,
            PrimaryColor: theme.PrimaryColor,
            SecondaryColor: theme.SecondaryColor,
            AccentColor: theme.AccentColor,
            TextColor: theme.TextColor,
            SurfaceWarmColor: string.IsNullOrWhiteSpace(theme.SurfaceWarmColor) ? "#f4ede3" : theme.SurfaceWarmColor,
            ErrorColor: string.IsNullOrWhiteSpace(theme.ErrorColor) ? "#600a0a" : theme.ErrorColor,
            HeadingFont: theme.HeadingFont,
            BodyFont: theme.BodyFont,
            ButtonShape: string.IsNullOrWhiteSpace(theme.ButtonShape) ? ButtonShapes.Pill : theme.ButtonShape,
            EnableAnimations: theme.EnableAnimations,
            HeroOverlayOpacity: theme.HeroOverlayOpacity,
            TourBannerOverlayOpacity: theme.TourBannerOverlayOpacity,
            FilmSectionBg: theme.FilmSectionBg,
            AboutSectionBg: theme.AboutSectionBg,
            ExperiencesSectionBg: theme.ExperiencesSectionBg,
            GallerySectionBg: theme.GallerySectionBg,
            FooterBg: theme.FooterBg,
            LogoUrl: theme.LogoUrl,
            FaviconUrl: theme.FaviconUrl,
            HeaderVariant: string.IsNullOrWhiteSpace(theme.HeaderVariant) ? HeaderVariants.Floating : theme.HeaderVariant,
            FooterVariant: string.IsNullOrWhiteSpace(theme.FooterVariant) ? FooterVariants.Classic : theme.FooterVariant);

        var mediaStates = mediaRows
            .Select(m => new SiteMediaStateDto(
                MediaId: m.Id,
                Title: m.Title,
                Category: m.Category,
                AltText: m.AltText,
                SortOrder: m.SortOrder,
                IsPublished: m.IsPublished,
                UsageScope: m.UsageScope))
            .ToList();

        return new SiteSnapshotPayload(
            VenueName: tenant.Name,
            TimeZoneId: tenant.TimeZoneId,
            ContactPhone: tenant.ContactPhone,
            ContactEmail: tenant.ContactEmail,
            AddressLine: tenant.AddressLine,
            CityStateZip: tenant.CityStateZip,
            Style: style,
            IncludeInOwnerPublicDirectory: theme.IncludeInOwnerPublicDirectory,
            BookingRules: new VenueBookingRulesDto(
                booking.AllowedDaysOfWeek,
                booking.StartHourLocal,
                booking.EndHourLocal,
                booking.SlotDurationMinutes,
                booking.MinLeadHours),
            PaymentRules: new VenuePaymentRulesDto(
                payment.DepositAmountCents,
                payment.DepositNonRefundable,
                payment.BalanceDueDaysBeforeEvent),
            HomePageContent: homeContent,
            Navigation: navigation,
            MediaStates: mediaStates);
    }

    private static SitePublishingStatusDto BuildStatusDto(Tenant tenant, List<int> versionNumbers) =>
        new(
            TenantId: tenant.Id,
            TenantSlug: tenant.Slug,
            IsSitePublished: tenant.IsSitePublished,
            HasUnpublishedDraft: !string.IsNullOrWhiteSpace(tenant.SiteDraftJson),
            DraftUpdatedAtUtc: tenant.SiteDraftUpdatedAtUtc,
            LastPublishedAtUtc: tenant.SitePublishedAtUtc,
            SavedVersionCount: versionNumbers.Count,
            LatestVersionNumber: versionNumbers.Count > 0 ? versionNumbers.Max() : null,
            MaxRetainedVersions: SitePublishingConstants.MaxRetainedVersions);

    private static SiteVersionSummaryDto MapVersionSummary(
        SiteVersionSnapshot snapshot,
        SiteSnapshotPayload? payload) =>
        new(
            Id: snapshot.Id,
            VersionNumber: snapshot.VersionNumber,
            Label: snapshot.Label,
            CreatedByUserId: snapshot.CreatedByUserId,
            CreatedByName: snapshot.CreatedByName,
            CreatedAtUtc: snapshot.CreatedAtUtc,
            PrimaryColor: payload?.Style.PrimaryColor ?? string.Empty,
            HeadingFont: payload?.Style.HeadingFont ?? string.Empty,
            BodyFont: payload?.Style.BodyFont ?? string.Empty,
            MediaItemCount: payload?.MediaStates?.Count ?? 0);

    private static async Task<List<GalleryMedia>> LoadTenantMediaNoTrackingAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var items = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        return items
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.CreatedAtUtc)
            .ToList();
    }

    private static string? ValidateDraftRequest(SaveSiteDraftRequest request)
    {
        if (request.VenueSettings is null
            && request.HomePageStyle is null
            && request.HomePageContent is null
            && request.Navigation is null
            && request.MediaStates is null)
        {
            return "At least one draft section must be provided.";
        }

        if (request.VenueSettings is { } vs)
        {
            if (string.IsNullOrWhiteSpace(vs.Name) || vs.Name.Trim().Length > 200)
            {
                return "Venue name is required and must be 200 characters or fewer.";
            }

            if (string.IsNullOrWhiteSpace(vs.TimeZoneId) || vs.TimeZoneId.Trim().Length > 100)
            {
                return "TimeZoneId is required and must be 100 characters or fewer.";
            }

            if (vs.Branding is null || vs.BookingRules is null || vs.PaymentRules is null)
            {
                return "Branding, booking rules, and payment rules are required when saving venue settings.";
            }

            if (!IsValidHexColor(vs.Branding.PrimaryColor)
                || !IsValidHexColor(vs.Branding.SecondaryColor)
                || !IsValidHexColor(vs.Branding.AccentColor)
                || !IsValidHexColor(vs.Branding.TextColor))
            {
                return "All branding colors must be valid 6-digit hex values (e.g. #093d2f).";
            }

            if (!IsValidFontFamily(vs.Branding.HeadingFont) || !IsValidFontFamily(vs.Branding.BodyFont))
            {
                return "Heading and body font families contain invalid characters.";
            }

            if (!IsSafeOptionalUrl(vs.Branding.LogoUrl) || !IsSafeOptionalUrl(vs.Branding.FaviconUrl))
            {
                return "Logo and favicon URLs must be safe relative paths or HTTPS URLs.";
            }

            if (vs.BookingRules.AllowedDaysOfWeek is null
                || vs.BookingRules.AllowedDaysOfWeek.Count == 0
                || vs.BookingRules.AllowedDaysOfWeek.Any(d => d is < 0 or > 6))
            {
                return "AllowedDaysOfWeek must include at least one day between 0 (Sunday) and 6 (Saturday).";
            }

            if (vs.BookingRules.StartHourLocal < 0
                || vs.BookingRules.EndHourLocal > 24
                || vs.BookingRules.StartHourLocal >= vs.BookingRules.EndHourLocal)
            {
                return "Tour start hour must be earlier than end hour within 0–24.";
            }

            if (vs.BookingRules.SlotDurationMinutes is < 15 or > 240 || vs.BookingRules.MinLeadHours < 0)
            {
                return "Booking slot duration must be 15–240 minutes and minimum lead hours must be non-negative.";
            }

            if (vs.PaymentRules.DepositAmountCents < 0 || vs.PaymentRules.BalanceDueDaysBeforeEvent < 0)
            {
                return "Payment deposit and balance due days must be non-negative.";
            }
        }

        if (request.HomePageStyle is { } style)
        {
            var styleError = ValidateStyle(style);
            if (styleError is not null)
            {
                return styleError;
            }
        }

        if (request.HomePageContent is { } content)
        {
            if (content.Hero is null || content.VenueFilm is null || content.About is null
                || content.Experiences is null || content.GalleryPreview is null
                || content.TourBanner is null || content.Footer is null)
            {
                return "All homepage sections are required when saving homepage content.";
            }

            if (!IsSafeOptionalUrl(content.Hero.BackgroundImageUrl)
                || !IsSafeOptionalUrl(content.Hero.PrimaryCtaUrl)
                || !IsSafeOptionalUrl(content.VenueFilm.PosterImageUrl)
                || !IsSafeOptionalUrl(content.VenueFilm.VideoUrlEn)
                || !IsSafeOptionalUrl(content.VenueFilm.VideoUrlEs)
                || !IsSafeOptionalUrl(content.VenueFilm.CtaUrl)
                || !IsSafeOptionalUrl(content.About.ImageUrl)
                || !IsSafeOptionalUrl(content.About.CtaUrl)
                || !IsSafeOptionalUrl(content.GalleryPreview.CtaUrl)
                || !IsSafeOptionalUrl(content.TourBanner.BackgroundImageUrl)
                || !IsSafeOptionalUrl(content.TourBanner.CtaUrl))
            {
                return "All homepage image, video, and CTA URLs must be safe relative paths or HTTPS URLs.";
            }

            if (content.Experiences.Cards is null || content.Experiences.Cards.Count > 24)
            {
                return "Experiences cards must contain 24 or fewer items.";
            }

            foreach (var card in content.Experiences.Cards)
            {
                if (string.IsNullOrWhiteSpace(card.Label)
                    || !IsSafeOptionalUrl(card.ImageUrl)
                    || !IsSafeOptionalUrl(card.LinkUrl))
                {
                    return "Each experience card must have a label and safe image/link URLs.";
                }
            }

            if (content.GalleryPreview.Slots is null || content.GalleryPreview.Slots.Count > 12)
            {
                return "GalleryPreview slots must contain 12 or fewer items.";
            }

            foreach (var slot in content.GalleryPreview.Slots)
            {
                if (string.IsNullOrWhiteSpace(slot.CategoryLabel)
                    || string.IsNullOrWhiteSpace(slot.CaptionHeadline)
                    || !IsSafeOptionalUrl(slot.ImageUrl))
                {
                    return "Each gallery preview slot must have valid labels and a safe image URL.";
                }
            }
        }

        if (request.Navigation is { } nav)
        {
            if (nav.HeaderLinks is null || nav.UtilityLinks is null || nav.FooterColumns is null)
            {
                return "Navigation header links, utility links, and footer columns are required when saving navigation.";
            }

            if (nav.HeaderLinks.Count > CmsDefaults.MaxHeaderLinks
                || nav.UtilityLinks.Count > CmsDefaults.MaxUtilityLinks
                || nav.FooterColumns.Count > CmsDefaults.MaxFooterColumns)
            {
                return "Navigation links or footer columns exceed allowed maximum limits.";
            }

            if (nav.PrimaryCta is not null && !IsSafeOptionalUrl(nav.PrimaryCta.Href))
            {
                return "Primary CTA link must use a safe relative path or HTTPS URL.";
            }

            if (nav.HeaderLinks.Any(l => !IsSafeOptionalUrl(l.Href))
                || nav.UtilityLinks.Any(l => !IsSafeOptionalUrl(l.Href)))
            {
                return "All navigation links must use safe relative paths or HTTPS URLs.";
            }

            foreach (var col in nav.FooterColumns)
            {
                if (col.Links is null
                    || col.Links.Count > CmsDefaults.MaxLinksPerFooterColumn
                    || col.Links.Any(l => !IsSafeOptionalUrl(l.Href)))
                {
                    return "All footer column links must be within limits and use safe relative paths or HTTPS URLs.";
                }
            }
        }

        if (request.MediaStates is { } mediaStates)
        {
            foreach (var item in mediaStates)
            {
                if (item.MediaId == Guid.Empty)
                {
                    return "Each media state item must include a valid MediaId.";
                }

                if (string.IsNullOrWhiteSpace(item.UsageScope) || !AllowedUsageScopes.Contains(item.UsageScope.Trim()))
                {
                    return "Media UsageScope must be Gallery, CmsAsset, or Both.";
                }

                if ((item.Title?.Trim().Length ?? 0) > 200
                    || (item.Category?.Trim().Length ?? 0) > 100
                    || (item.AltText?.Trim().Length ?? 0) > 500)
                {
                    return "Media title, category, or alt text exceeds maximum allowed length.";
                }
            }
        }

        return null;
    }

    private static string? ValidateStyle(HomePageStyleDto style)
    {
        if (string.IsNullOrWhiteSpace(style.VenueTitle) || style.VenueTitle.Trim().Length > 200)
        {
            return "VenueTitle is required and must be 200 characters or fewer.";
        }

        if (string.IsNullOrWhiteSpace(style.HeaderByline) || style.HeaderByline.Trim().Length > 140)
        {
            return "HeaderByline is required and must be 140 characters or fewer.";
        }

        if (style.Tagline is not null && style.Tagline.Trim().Length > 250)
        {
            return "Tagline must be 250 characters or fewer.";
        }

        if (!IsValidHexColor(style.PrimaryColor)
            || !IsValidHexColor(style.SecondaryColor)
            || !IsValidHexColor(style.AccentColor)
            || !IsValidHexColor(style.TextColor)
            || !IsValidHexColor(style.SurfaceWarmColor)
            || !IsValidHexColor(style.ErrorColor))
        {
            return "All theme colors must be valid 6-digit hex values (e.g. #093d2f).";
        }

        if (!IsValidOptionalHexColor(style.FilmSectionBg)
            || !IsValidOptionalHexColor(style.AboutSectionBg)
            || !IsValidOptionalHexColor(style.ExperiencesSectionBg)
            || !IsValidOptionalHexColor(style.GallerySectionBg)
            || !IsValidOptionalHexColor(style.FooterBg))
        {
            return "Optional section background colors must be empty or valid 6-digit hex values.";
        }

        if (!IsValidFontFamily(style.HeadingFont) || !IsValidFontFamily(style.BodyFont))
        {
            return "HeadingFont and BodyFont must be valid font-family declarations.";
        }

        if (string.IsNullOrWhiteSpace(style.ButtonShape) || !AllowedButtonShapes.Contains(style.ButtonShape.Trim()))
        {
            return "ButtonShape must be pill, rounded, or square.";
        }

        if (style.HeroOverlayOpacity is < 0 or > 1 || style.TourBannerOverlayOpacity is < 0 or > 1)
        {
            return "Overlay opacities must be between 0.0 and 1.0.";
        }

        if (!IsSafeOptionalUrl(style.LogoUrl) || !IsSafeOptionalUrl(style.FaviconUrl))
        {
            return "LogoUrl and FaviconUrl must be safe relative paths or HTTPS URLs.";
        }

        return null;
    }

    private static HomePageStyleDto NormalizeStyle(HomePageStyleDto style) =>
        style with
        {
            VenueTitle = style.VenueTitle.Trim(),
            HeaderByline = style.HeaderByline.Trim(),
            Tagline = style.Tagline?.Trim() ?? string.Empty,
            PrimaryColor = style.PrimaryColor.Trim(),
            SecondaryColor = style.SecondaryColor.Trim(),
            AccentColor = style.AccentColor.Trim(),
            TextColor = style.TextColor.Trim(),
            SurfaceWarmColor = style.SurfaceWarmColor.Trim(),
            ErrorColor = style.ErrorColor.Trim(),
            HeadingFont = style.HeadingFont.Trim(),
            BodyFont = style.BodyFont.Trim(),
            ButtonShape = style.ButtonShape.Trim().ToLowerInvariant(),
            FilmSectionBg = NormalizeOptional(style.FilmSectionBg),
            AboutSectionBg = NormalizeOptional(style.AboutSectionBg),
            ExperiencesSectionBg = NormalizeOptional(style.ExperiencesSectionBg),
            GallerySectionBg = NormalizeOptional(style.GallerySectionBg),
            FooterBg = NormalizeOptional(style.FooterBg),
            LogoUrl = NormalizeOptional(style.LogoUrl),
            FaviconUrl = NormalizeOptional(style.FaviconUrl),
            HeaderVariant = string.IsNullOrWhiteSpace(style.HeaderVariant) ? HeaderVariants.Floating : style.HeaderVariant.Trim(),
            FooterVariant = string.IsNullOrWhiteSpace(style.FooterVariant) ? FooterVariants.Classic : style.FooterVariant.Trim()
        };

    private static SiteSnapshotPayload? TryDeserializeSnapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}")
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<SiteSnapshotPayload>(json, JsonOptions);
            return payload?.Style is not null && payload.HomePageContent is not null ? payload : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TenantThemeConfig DeserializeTheme(string themeJson)
    {
        if (string.IsNullOrWhiteSpace(themeJson) || themeJson.Trim() == "{}")
        {
            return HomePageDefaults.CreateOasisThemeConfig();
        }

        try
        {
            return JsonSerializer.Deserialize<TenantThemeConfig>(themeJson, JsonOptions)
                ?? HomePageDefaults.CreateOasisThemeConfig();
        }
        catch (JsonException)
        {
            return HomePageDefaults.CreateOasisThemeConfig();
        }
    }

    private static TenantBookingRules DeserializeBookingRules(string bookingJson)
    {
        if (!string.IsNullOrWhiteSpace(bookingJson) && bookingJson.Trim() != "{}")
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<TenantBookingRules>(bookingJson, JsonOptions);
                if (parsed?.AllowedDaysOfWeek is { Count: > 0 })
                {
                    return parsed;
                }
            }
            catch (JsonException)
            {
                // Fall back to default booking rules.
            }
        }

        return new TenantBookingRules([1, 2, 3, 4, 5, 6], 11, 19, 60, 48);
    }

    private static TenantPaymentRules DeserializePaymentRules(string paymentJson)
    {
        if (!string.IsNullOrWhiteSpace(paymentJson) && paymentJson.Trim() != "{}")
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<TenantPaymentRules>(paymentJson, JsonOptions);
                if (parsed is not null)
                {
                    return parsed;
                }
            }
            catch (JsonException)
            {
                // Fall back to default payment rules.
            }
        }

        return new TenantPaymentRules(50000, true, 30);
    }

    private static HomePageContentDto DeserializeHomeContent(Tenant tenant, TenantThemeConfig theme)
    {
        if (!string.IsNullOrWhiteSpace(tenant.HomePageConfigJson) && tenant.HomePageConfigJson.Trim() != "{}")
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<HomePageContentDto>(tenant.HomePageConfigJson, JsonOptions);
                if (parsed?.Hero is not null
                    && parsed.VenueFilm is not null
                    && parsed.About is not null
                    && parsed.Experiences is not null
                    && parsed.GalleryPreview is not null
                    && parsed.TourBanner is not null
                    && parsed.Footer is not null)
                {
                    return parsed;
                }
            }
            catch (JsonException)
            {
                // Fall back to default content.
            }
        }

        return HomePageDefaults.CreateFallbackContentForTenant(tenant, theme);
    }

    private static SiteNavigationConfigDto DeserializePublishedNavigation(string siteNavigationJson)
    {
        if (!string.IsNullOrWhiteSpace(siteNavigationJson) && siteNavigationJson.Trim() != "{}")
        {
            try
            {
                var envelope = JsonSerializer.Deserialize<SiteNavigationStorageEnvelope>(siteNavigationJson, JsonOptions);
                if (envelope?.Published is not null)
                {
                    return envelope.Published;
                }
            }
            catch (JsonException)
            {
                // Fall back to default navigation.
            }
        }

        return CmsDefaults.CreateDefaultNavigation();
    }

    private static string NormalizeUsageScope(string scope)
    {
        var trimmed = scope.Trim();
        if (string.Equals(trimmed, MediaUsageScopes.CmsAsset, StringComparison.OrdinalIgnoreCase))
        {
            return MediaUsageScopes.CmsAsset;
        }

        if (string.Equals(trimmed, MediaUsageScopes.Both, StringComparison.OrdinalIgnoreCase))
        {
            return MediaUsageScopes.Both;
        }

        if (string.Equals(trimmed, MediaUsageScopes.EventSheet, StringComparison.OrdinalIgnoreCase))
        {
            return MediaUsageScopes.EventSheet;
        }

        return MediaUsageScopes.Gallery;
    }

    private static bool IsValidHexColor(string? value) =>
        !string.IsNullOrWhiteSpace(value) && HexColorRegex().IsMatch(value.Trim());

    private static bool IsValidOptionalHexColor(string? value) =>
        string.IsNullOrWhiteSpace(value) || HexColorRegex().IsMatch(value.Trim());

    private static bool IsValidFontFamily(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Trim().Length <= 160
        && FontFamilyRegex().IsMatch(value.Trim());

    private static bool IsSafeOptionalUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > 1000)
        {
            return false;
        }

        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
