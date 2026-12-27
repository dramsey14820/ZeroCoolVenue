using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.VenueAdmin;

public sealed partial class VenueCloneService : IVenueCloneService
{
    public const string SnapshotIsolationNotice =
        "Copied settings and catalog items are independent snapshots. Stripe keys, provider credentials, domains, bookings, and vendor approvals were not copied, and future edits remain strictly per venue.";

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly ITenantResolver _tenantResolver;
    private readonly ILogger<VenueCloneService> _logger;

    public VenueCloneService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        ITenantResolver tenantResolver,
        ILogger<VenueCloneService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _tenantResolver = tenantResolver;
        _logger = logger;
    }

    public async Task<VenueAdminResult<IReadOnlyList<SiblingCloneSourceDto>>> GetCloneSourcesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueAdminResult.Fail<IReadOnlyList<SiblingCloneSourceDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not resolved.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VenueAdminResult.Fail<IReadOnlyList<SiblingCloneSourceDto>>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        var currentTenantId = _tenantContext.TenantId.Value;

        if (_currentUserService.IsAdministrator)
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var otherTenants = await dbContext.Tenants
                .AsNoTracking()
                .Where(t => t.IsActive && t.Id != currentTenantId)
                .OrderBy(t => t.Name)
                .Select(t => new SiblingCloneSourceDto(t.Id, t.Name, t.Slug, t.CityStateZip, "PlatformAdmin"))
                .ToListAsync(cancellationToken);

            return VenueAdminResult.Ok<IReadOnlyList<SiblingCloneSourceDto>>(otherTenants);
        }

        var accessible = await _membershipService.GetUserVenuesAsync(
            _currentUserService.UserId.Value,
            includeInactiveTenants: false,
            cancellationToken);

        var sources = accessible
            .Where(v => v.TenantId != currentTenantId)
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .Select(v => new SiblingCloneSourceDto(v.TenantId, v.Name, v.Slug, v.CityStateZip, v.Role))
            .ToList();

        return VenueAdminResult.Ok<IReadOnlyList<SiblingCloneSourceDto>>(sources);
    }

    public async Task<VenueAdminResult<CloneSettingsFromSiblingResponse>> CloneFromSiblingAsync(
        CloneSettingsFromSiblingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueAdminResult.Fail<CloneSettingsFromSiblingResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not resolved.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VenueAdminResult.Fail<CloneSettingsFromSiblingResponse>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        var targetTenantId = _tenantContext.TenantId.Value;
        var currentUserId = _currentUserService.UserId.Value;

        if (request.SourceTenantId == Guid.Empty || request.SourceTenantId == targetTenantId)
        {
            return VenueAdminResult.Fail<CloneSettingsFromSiblingResponse>(
                StatusCodes.Status400BadRequest,
                "Please select a different sibling venue as the copy source.");
        }

        if (!request.CopyBrandingAndTheme
            && !request.CopyBookingAndPaymentRules
            && !request.CopyEnabledLanguages
            && !request.CopyHomepageAndNavigation
            && !request.CopySpacesAndPackages)
        {
            return VenueAdminResult.Fail<CloneSettingsFromSiblingResponse>(
                StatusCodes.Status400BadRequest,
                "Select at least one settings or catalog section to copy.");
        }

        if (!_currentUserService.IsAdministrator)
        {
            var isTargetOwner = await _membershipService.HasAccessAsync(
                currentUserId,
                targetTenantId,
                VenueMembershipRoles.Owner,
                cancellationToken);
            if (!isTargetOwner)
            {
                LogCloneDenied(_logger, currentUserId, request.SourceTenantId, targetTenantId, "not-target-owner");
                return VenueAdminResult.Fail<CloneSettingsFromSiblingResponse>(
                    StatusCodes.Status403Forbidden,
                    "Only an Owner of the active venue can clone settings from a sibling location.");
            }

            var canReadSource = await _membershipService.HasAccessAsync(
                currentUserId,
                request.SourceTenantId,
                VenueMembershipRoles.ReadOnly,
                cancellationToken);
            if (!canReadSource)
            {
                LogCloneDenied(_logger, currentUserId, request.SourceTenantId, targetTenantId, "no-source-membership");
                return VenueAdminResult.Fail<CloneSettingsFromSiblingResponse>(
                    StatusCodes.Status403Forbidden,
                    "You can only copy settings from your own sibling locations.");
            }
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var sourceTenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == request.SourceTenantId && t.IsActive, cancellationToken);

        if (sourceTenant is null)
        {
            return VenueAdminResult.Fail<CloneSettingsFromSiblingResponse>(
                StatusCodes.Status404NotFound,
                "Source sibling venue was not found.");
        }

        var targetTenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == targetTenantId && t.IsActive, cancellationToken);

        if (targetTenant is null)
        {
            return VenueAdminResult.Fail<CloneSettingsFromSiblingResponse>(
                StatusCodes.Status404NotFound,
                "Active target venue was not found.");
        }

        var copiedSections = new List<string>();

        // Strictly selective copy — NEVER touches ProviderConfigJson (Stripe/notification/calendar secrets),
        // TenantDomains, Name, Slug, Address/Contact, Bookings, Vendors, Memberships, or Subscriptions.
        if (request.CopyBrandingAndTheme)
        {
            targetTenant.ThemeJson = sourceTenant.ThemeJson;
            copiedSections.Add("BrandingAndTheme");
        }

        if (request.CopyBookingAndPaymentRules)
        {
            targetTenant.BookingRulesJson = sourceTenant.BookingRulesJson;
            targetTenant.PaymentRulesJson = sourceTenant.PaymentRulesJson;
            copiedSections.Add("BookingAndPaymentRules");
        }

        if (request.CopyEnabledLanguages)
        {
            targetTenant.LocalizationConfigJson = sourceTenant.LocalizationConfigJson;
            copiedSections.Add("EnabledLanguages");
        }

        if (request.CopyHomepageAndNavigation)
        {
            targetTenant.HomePageConfigJson = sourceTenant.HomePageConfigJson;
            targetTenant.SiteNavigationJson = sourceTenant.SiteNavigationJson;
            copiedSections.Add("HomepageAndNavigation");
        }

        var spacesCopied = 0;
        var packagesCopied = 0;

        if (request.CopySpacesAndPackages)
        {
            var sourceSpaces = await dbContext.VenueSpaces
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(s => s.TenantId == sourceTenant.Id && s.IsActive)
                .OrderBy(s => s.SortOrder)
                .ToListAsync(cancellationToken);

            var existingSpaceSlugs = (await dbContext.VenueSpaces
                .AsNoTracking()
                .Select(s => s.Slug)
                .ToListAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var srcSpace in sourceSpaces)
            {
                if (!existingSpaceSlugs.Add(srcSpace.Slug))
                {
                    continue;
                }

                dbContext.VenueSpaces.Add(new VenueSpace
                {
                    Id = Guid.NewGuid(),
                    TenantId = targetTenantId,
                    Slug = srcSpace.Slug,
                    Name = srcSpace.Name,
                    CapacityMin = srcSpace.CapacityMin,
                    CapacityMax = srcSpace.CapacityMax,
                    Description = srcSpace.Description,
                    AmenitiesJson = srcSpace.AmenitiesJson,
                    PresentationJson = srcSpace.PresentationJson,
                    SortOrder = srcSpace.SortOrder,
                    IsActive = true
                });
                spacesCopied++;
            }

            var sourcePackages = await dbContext.EventPackages
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(p => p.TenantId == sourceTenant.Id && p.IsActive)
                .OrderBy(p => p.SortOrder)
                .ToListAsync(cancellationToken);

            var existingPackageSlugs = (await dbContext.EventPackages
                .AsNoTracking()
                .Select(p => p.Slug)
                .ToListAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var srcPkg in sourcePackages)
            {
                if (!existingPackageSlugs.Add(srcPkg.Slug))
                {
                    continue;
                }

                dbContext.EventPackages.Add(new EventPackage
                {
                    Id = Guid.NewGuid(),
                    TenantId = targetTenantId,
                    Slug = srcPkg.Slug,
                    Name = srcPkg.Name,
                    GuestTierLabel = srcPkg.GuestTierLabel,
                    IncludedSpacesJson = srcPkg.IncludedSpacesJson,
                    FeaturesJson = srcPkg.FeaturesJson,
                    PresentationJson = srcPkg.PresentationJson,
                    PriceDisplay = srcPkg.PriceDisplay,
                    PriceCents = srcPkg.PriceCents,
                    SortOrder = srcPkg.SortOrder,
                    IsActive = true
                });
                packagesCopied++;
            }

            copiedSections.Add("SpacesAndPackages");
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        foreach (var domain in targetTenant.Domains)
        {
            _tenantResolver.EvictHost(domain.HostName);
        }

        _tenantResolver.EvictSlug(targetTenant.Slug);

        LogCloneCompleted(_logger, currentUserId, sourceTenant.Id, targetTenantId, copiedSections.Count, spacesCopied, packagesCopied);

        return VenueAdminResult.Ok(new CloneSettingsFromSiblingResponse(
            SourceTenantId: sourceTenant.Id,
            SourceVenueName: sourceTenant.Name,
            TargetTenantId: targetTenantId,
            SectionsCopied: copiedSections,
            SpacesCopiedCount: spacesCopied,
            PackagesCopiedCount: packagesCopied,
            IsolationNotice: SnapshotIsolationNotice));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Denied sibling settings clone by user {UserId} from {SourceTenantId} to {TargetTenantId}: {Reason}")]
    private static partial void LogCloneDenied(ILogger logger, Guid userId, Guid sourceTenantId, Guid targetTenantId, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} cloned {SectionCount} sections ({Spaces} spaces, {Packages} packages) from {SourceTenantId} to {TargetTenantId}")]
    private static partial void LogCloneCompleted(ILogger logger, Guid userId, Guid sourceTenantId, Guid targetTenantId, int sectionCount, int spaces, int packages);
}
