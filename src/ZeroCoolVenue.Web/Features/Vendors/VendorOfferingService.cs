using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed class VendorOfferingService : IVendorOfferingService
{
    private const int MaxUnitPriceCents = 100_000_000;

    private static readonly HashSet<string> AllowedCategories = new(VendorCategories.All, StringComparer.Ordinal);

    private static readonly HashSet<string> AllowedPricingModels = new(StringComparer.Ordinal)
    {
        VendorPricingModels.Flat,
        VendorPricingModels.PerHour,
        VendorPricingModels.PerGuest,
        VendorPricingModels.Quantity
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILocalizationService _localizationService;
    private readonly TimeProvider _timeProvider;

    public VendorOfferingService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        ILocalizationService localizationService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _localizationService = localizationService;
        _timeProvider = timeProvider;
    }

    public async Task<VendorResult<IReadOnlyList<VendorOfferingDto>>> GetAdminOfferingsAsync(
        Guid? venueVendorId = null,
        bool includeInactive = true,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<IReadOnlyList<VendorOfferingDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        IQueryable<VendorOffering> query = dbContext.VendorOfferings
            .AsNoTracking()
            .Include(o => o.VenueVendor)
            .ThenInclude(v => v!.VendorAccount);

        if (venueVendorId.HasValue)
        {
            query = query.Where(o => o.VenueVendorId == venueVendorId.Value);
        }

        if (!includeInactive)
        {
            query = query.Where(o => o.IsActive);
        }

        var items = await query.ToListAsync(cancellationToken);
        var ordered = items
            .OrderByDescending(o => o.IsActive)
            .ThenBy(o => o.SortOrder)
            .ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .Select(MapDto)
            .ToList();

        return VendorResult.Ok<IReadOnlyList<VendorOfferingDto>>(ordered);
    }

    public async Task<VendorResult<VendorOfferingDto>> CreateOfferingAsAdminAsync(
        Guid venueVendorId,
        UpsertVendorOfferingRequest request,
        bool visibleOnStorefront = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validationError = ValidateOfferingRequest(request);
        if (validationError is not null)
        {
            return VendorResult.Fail<VendorOfferingDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var vendor = await dbContext.VenueVendors
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(v => v.Id == venueVendorId, cancellationToken);

        if (vendor is null || vendor.ApprovalStatus == VenueVendorApprovalStatuses.Removed)
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status404NotFound,
                "Vendor not found for this venue.");
        }

        if (visibleOnStorefront
            && (!string.Equals(vendor.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal)
                || !request.IsActive))
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status409Conflict,
                "Offerings can only be visible on the storefront when the vendor is Approved and the offering is active.");
        }

        var now = _timeProvider.GetUtcNow();
        var offering = CreateEntity(tenant.Id, vendor, request, visibleOnStorefront, now);
        dbContext.VendorOfferings.Add(offering);
        await dbContext.SaveChangesAsync(cancellationToken);

        return VendorResult.Ok(MapDto(offering), StatusCodes.Status201Created);
    }

    public async Task<VendorResult<VendorOfferingDto>> UpdateOfferingAsAdminAsync(
        Guid offeringId,
        UpsertVendorOfferingRequest request,
        bool? visibleOnStorefront = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validationError = ValidateOfferingRequest(request);
        if (validationError is not null)
        {
            return VendorResult.Fail<VendorOfferingDto>(StatusCodes.Status400BadRequest, validationError);
        }

        VendorOfferingDto updatedDto;
        bool sourceTextChanged;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<VendorOfferingDto>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var offering = await dbContext.VendorOfferings
                .Include(o => o.VenueVendor)
                .ThenInclude(v => v!.VendorAccount)
                .FirstOrDefaultAsync(o => o.Id == offeringId, cancellationToken);

            if (offering is null || offering.VenueVendor is null)
            {
                return VendorResult.Fail<VendorOfferingDto>(
                    StatusCodes.Status404NotFound,
                    "Vendor offering not found for this venue.");
            }

            var targetVisibility = visibleOnStorefront ?? offering.IsVisibleOnStorefront;
            if (!request.IsActive)
            {
                targetVisibility = false;
            }

            if (targetVisibility
                && !string.Equals(offering.VenueVendor.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal))
            {
                return VendorResult.Fail<VendorOfferingDto>(
                    StatusCodes.Status409Conflict,
                    "Offerings can only be visible on the storefront when the vendor is Approved.");
            }

            var oldName = offering.Name;
            var oldDesc = offering.Description;

            ApplyRequest(offering, request, _timeProvider.GetUtcNow());
            offering.IsVisibleOnStorefront = targetVisibility;

            await dbContext.SaveChangesAsync(cancellationToken);

            sourceTextChanged = !string.Equals(oldName, offering.Name, StringComparison.Ordinal)
                || !string.Equals(oldDesc, offering.Description, StringComparison.Ordinal);
            updatedDto = MapDto(offering);
        }

        if (sourceTextChanged)
        {
            await _localizationService.MarkSourceUpdatedAsync(
                LocalizableEntityTypes.VendorOffering,
                offeringId,
                cancellationToken);
        }

        return VendorResult.Ok(updatedDto);
    }

    public async Task<VendorResult<VendorOfferingDto>> SetOfferingVisibilityAsync(
        Guid offeringId,
        SetOfferingVisibilityRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var offering = await dbContext.VendorOfferings
            .Include(o => o.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .FirstOrDefaultAsync(o => o.Id == offeringId, cancellationToken);

        if (offering is null || offering.VenueVendor is null)
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status404NotFound,
                "Vendor offering not found for this venue.");
        }

        if (request.IsVisibleOnStorefront
            && (!offering.IsActive
                || !string.Equals(offering.VenueVendor.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal)))
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status409Conflict,
                "Offerings can only be visible on the storefront when the vendor is Approved and the offering is active.");
        }

        offering.IsVisibleOnStorefront = request.IsVisibleOnStorefront;
        offering.UpdatedAtUtc = _timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken);

        return VendorResult.Ok(MapDto(offering));
    }

    public async Task<VendorResult> ArchiveOfferingAsAdminAsync(
        Guid offeringId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Active venue tenant was not found.");
        }

        var offering = await dbContext.VendorOfferings
            .FirstOrDefaultAsync(o => o.Id == offeringId, cancellationToken);

        if (offering is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Vendor offering not found for this venue.");
        }

        offering.IsActive = false;
        offering.IsVisibleOnStorefront = false;
        offering.UpdatedAtUtc = _timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken);
        return VendorResult.Ok();
    }

    public async Task<VendorResult<IReadOnlyList<VendorOfferingDto>>> GetMyOfferingsAsync(
        bool includeInactive = true,
        CancellationToken cancellationToken = default)
    {
        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail<IReadOnlyList<VendorOfferingDto>>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var myVendor = await GetMyVenueVendorAsync(dbContext, vendorUserId.Value, cancellationToken);
        if (myVendor is null)
        {
            return VendorResult.Fail<IReadOnlyList<VendorOfferingDto>>(
                StatusCodes.Status404NotFound,
                "Vendor profile not found for this venue.");
        }

        IQueryable<VendorOffering> query = dbContext.VendorOfferings
            .AsNoTracking()
            .Include(o => o.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .Where(o => o.VenueVendorId == myVendor.Id);

        if (!includeInactive)
        {
            query = query.Where(o => o.IsActive);
        }

        var items = await query.ToListAsync(cancellationToken);
        var ordered = items
            .OrderByDescending(o => o.IsActive)
            .ThenBy(o => o.SortOrder)
            .ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .Select(MapDto)
            .ToList();

        return VendorResult.Ok<IReadOnlyList<VendorOfferingDto>>(ordered);
    }

    public async Task<VendorResult<VendorOfferingDto>> CreateMyOfferingAsync(
        UpsertVendorOfferingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        var validationError = ValidateOfferingRequest(request);
        if (validationError is not null)
        {
            return VendorResult.Fail<VendorOfferingDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var myVendor = await GetMyVenueVendorAsync(dbContext, vendorUserId.Value, cancellationToken);
        if (myVendor is null)
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status404NotFound,
                "Vendor profile not found for this venue.");
        }

        // Vendor-created offerings always start hidden until the venue enables storefront visibility.
        var offering = CreateEntity(tenant.Id, myVendor, request, visibleOnStorefront: false, _timeProvider.GetUtcNow());
        dbContext.VendorOfferings.Add(offering);
        await dbContext.SaveChangesAsync(cancellationToken);

        return VendorResult.Ok(MapDto(offering), StatusCodes.Status201Created);
    }

    public async Task<VendorResult<VendorOfferingDto>> UpdateMyOfferingAsync(
        Guid offeringId,
        UpsertVendorOfferingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail<VendorOfferingDto>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        var validationError = ValidateOfferingRequest(request);
        if (validationError is not null)
        {
            return VendorResult.Fail<VendorOfferingDto>(StatusCodes.Status400BadRequest, validationError);
        }

        VendorOfferingDto updatedDto;
        bool sourceTextChanged;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var myVendor = await GetMyVenueVendorAsync(dbContext, vendorUserId.Value, cancellationToken);
            if (myVendor is null)
            {
                return VendorResult.Fail<VendorOfferingDto>(
                    StatusCodes.Status404NotFound,
                    "Vendor profile not found for this venue.");
            }

            var offering = await dbContext.VendorOfferings
                .Include(o => o.VenueVendor)
                .ThenInclude(v => v!.VendorAccount)
                .FirstOrDefaultAsync(
                    o => o.Id == offeringId && o.VenueVendorId == myVendor.Id,
                    cancellationToken);

            if (offering is null)
            {
                return VendorResult.Fail<VendorOfferingDto>(
                    StatusCodes.Status404NotFound,
                    "Vendor offering not found.");
            }

            var oldName = offering.Name;
            var oldDesc = offering.Description;

            ApplyRequest(offering, request, _timeProvider.GetUtcNow());
            if (!offering.IsActive)
            {
                offering.IsVisibleOnStorefront = false;
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            sourceTextChanged = !string.Equals(oldName, offering.Name, StringComparison.Ordinal)
                || !string.Equals(oldDesc, offering.Description, StringComparison.Ordinal);
            updatedDto = MapDto(offering);
        }

        if (sourceTextChanged)
        {
            await _localizationService.MarkSourceUpdatedAsync(
                LocalizableEntityTypes.VendorOffering,
                offeringId,
                cancellationToken);
        }

        return VendorResult.Ok(updatedDto);
    }

    public async Task<VendorResult> ArchiveMyOfferingAsync(
        Guid offeringId,
        CancellationToken cancellationToken = default)
    {
        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail(StatusCodes.Status403Forbidden, "Vendor authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var myVendor = await GetMyVenueVendorAsync(dbContext, vendorUserId.Value, cancellationToken);
        if (myVendor is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Vendor profile not found for this venue.");
        }

        var offering = await dbContext.VendorOfferings
            .FirstOrDefaultAsync(o => o.Id == offeringId && o.VenueVendorId == myVendor.Id, cancellationToken);

        if (offering is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Vendor offering not found.");
        }

        offering.IsActive = false;
        offering.IsVisibleOnStorefront = false;
        offering.UpdatedAtUtc = _timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken);
        return VendorResult.Ok();
    }

    private async Task<Tenant?> GetActiveTenantAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        var tenantId = _tenantContext.TenantId.Value;
        return await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
    }

    private async Task<VenueVendor?> GetMyVenueVendorAsync(
        AppDbContext dbContext,
        Guid vendorUserId,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        return await dbContext.VenueVendors
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(
                v => v.VendorAccount != null
                     && v.VendorAccount.UserId == vendorUserId
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);
    }

    private Guid? ResolveAuthenticatedVendorUserId()
    {
        if (!_currentUserService.IsAuthenticated
            || !_currentUserService.UserId.HasValue
            || _currentUserService.TenantId.HasValue
            || !_currentUserService.IsInRole(AppRoles.Vendor))
        {
            return null;
        }

        return _currentUserService.UserId.Value;
    }

    private static VendorOffering CreateEntity(
        Guid tenantId,
        VenueVendor vendor,
        UpsertVendorOfferingRequest request,
        bool visibleOnStorefront,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VenueVendorId = vendor.Id,
            VenueVendor = vendor,
            Name = request.Name.Trim(),
            Description = request.Description.Trim(),
            Category = request.Category.Trim(),
            PricingModel = request.PricingModel.Trim(),
            UnitPriceCents = request.UnitPriceCents,
            MinimumGuestCount = request.MinimumGuestCount,
            MinimumChargeCents = request.MinimumChargeCents,
            MaxQuantity = request.MaxQuantity,
            LeadTimeDays = request.LeadTimeDays,
            FinalCountDeadlineDaysBeforeEvent = request.FinalCountDeadlineDaysBeforeEvent,
            CapacityNote = NormalizeOptional(request.CapacityNote, 300),
            IsVisibleOnStorefront = visibleOnStorefront,
            IsActive = request.IsActive,
            SortOrder = request.SortOrder,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

    private static void ApplyRequest(VendorOffering offering, UpsertVendorOfferingRequest request, DateTimeOffset now)
    {
        offering.Name = request.Name.Trim();
        offering.Description = request.Description.Trim();
        offering.Category = request.Category.Trim();
        offering.PricingModel = request.PricingModel.Trim();
        offering.UnitPriceCents = request.UnitPriceCents;
        offering.MinimumGuestCount = request.MinimumGuestCount;
        offering.MinimumChargeCents = request.MinimumChargeCents;
        offering.MaxQuantity = request.MaxQuantity;
        offering.LeadTimeDays = request.LeadTimeDays;
        offering.FinalCountDeadlineDaysBeforeEvent = request.FinalCountDeadlineDaysBeforeEvent;
        offering.CapacityNote = NormalizeOptional(request.CapacityNote, 300);
        offering.IsActive = request.IsActive;
        offering.SortOrder = request.SortOrder;
        offering.UpdatedAtUtc = now;
    }

    private static string? ValidateOfferingRequest(UpsertVendorOfferingRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length < 2 || request.Name.Trim().Length > 200)
        {
            return "Offering name must be between 2 and 200 characters.";
        }

        if (string.IsNullOrWhiteSpace(request.Description) || request.Description.Trim().Length < 2 || request.Description.Trim().Length > 2000)
        {
            return "Offering description must be between 2 and 2000 characters.";
        }

        var category = request.Category?.Trim() ?? string.Empty;
        if (!AllowedCategories.Contains(category))
        {
            return $"Category must be one of: {string.Join(", ", VendorCategories.All)}.";
        }

        var model = request.PricingModel?.Trim() ?? string.Empty;
        if (!AllowedPricingModels.Contains(model))
        {
            return "PricingModel must be Flat, PerHour, PerGuest, or Quantity.";
        }

        if (request.UnitPriceCents < 0 || request.UnitPriceCents > MaxUnitPriceCents)
        {
            return "UnitPriceCents must be between 0 and 100,000,000.";
        }

        if (request.MinimumGuestCount is < 1 or > 10000)
        {
            return "MinimumGuestCount must be between 1 and 10,000.";
        }

        if (request.MinimumChargeCents is < 0 or > MaxUnitPriceCents)
        {
            return "MinimumChargeCents must be between 0 and 100,000,000.";
        }

        if (request.MaxQuantity is < 1 or > 500)
        {
            return "MaxQuantity must be between 1 and 500.";
        }

        if (request.LeadTimeDays is < 0 or > 365)
        {
            return "LeadTimeDays must be between 0 and 365.";
        }

        if (request.FinalCountDeadlineDaysBeforeEvent is < 0 or > 365)
        {
            return "FinalCountDeadlineDaysBeforeEvent must be between 0 and 365.";
        }

        return null;
    }

    private static VendorOfferingDto MapDto(VendorOffering offering)
    {
        var vendorDisplayName = !string.IsNullOrWhiteSpace(offering.VenueVendor?.DisplayNameOverride)
            ? offering.VenueVendor.DisplayNameOverride
            : offering.VenueVendor?.VendorAccount?.BusinessName ?? string.Empty;

        return new VendorOfferingDto(
            Id: offering.Id,
            VenueVendorId: offering.VenueVendorId,
            VendorDisplayName: vendorDisplayName,
            Name: offering.Name,
            Description: offering.Description,
            Category: offering.Category,
            PricingModel: offering.PricingModel,
            UnitPriceCents: offering.UnitPriceCents,
            MinimumGuestCount: offering.MinimumGuestCount,
            MinimumChargeCents: offering.MinimumChargeCents,
            MaxQuantity: offering.MaxQuantity,
            LeadTimeDays: offering.LeadTimeDays,
            FinalCountDeadlineDaysBeforeEvent: offering.FinalCountDeadlineDaysBeforeEvent,
            CapacityNote: offering.CapacityNote,
            IsVisibleOnStorefront: offering.IsVisibleOnStorefront,
            IsActive: offering.IsActive,
            SortOrder: offering.SortOrder,
            CreatedAtUtc: offering.CreatedAtUtc,
            UpdatedAtUtc: offering.UpdatedAtUtc);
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
}
