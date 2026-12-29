using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PackageModeler;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.PackageModeler;

public sealed class PackageModelerService : IPackageModelerService
{
    private const int MaxSavedModelsPerCustomer = 25;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _timeProvider;
    private readonly IVendorAvailabilityService? _vendorAvailabilityService;

    public PackageModelerService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        TimeProvider timeProvider,
        IVendorAvailabilityService? vendorAvailabilityService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _timeProvider = timeProvider;
        _vendorAvailabilityService = vendorAvailabilityService;
    }

    public async Task<PackageModelerResult<IReadOnlyList<SavedPackageModelResponse>>> GetMySavedModelsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var context = await ResolveCallerContextAsync(dbContext, cancellationToken);
        if (!context.Succeeded)
        {
            return PackageModelerResult.Fail<IReadOnlyList<SavedPackageModelResponse>>(
                context.StatusCode,
                context.ErrorMessage!);
        }

        var models = await dbContext.SavedPackageModels
            .AsNoTracking()
            .Where(m => m.CustomerUserId == context.UserId)
            .ToListAsync(cancellationToken);

        var ordered = models
            .OrderByDescending(m => m.UpdatedAtUtc)
            .Select(MapModel)
            .ToList();

        return PackageModelerResult.Ok<IReadOnlyList<SavedPackageModelResponse>>(ordered);
    }

    public async Task<PackageModelerResult<SavedPackageModelResponse>> GetMySavedModelByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var context = await ResolveCallerContextAsync(dbContext, cancellationToken);
        if (!context.Succeeded)
        {
            return PackageModelerResult.Fail<SavedPackageModelResponse>(
                context.StatusCode,
                context.ErrorMessage!);
        }

        var model = await dbContext.SavedPackageModels
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == id && m.CustomerUserId == context.UserId, cancellationToken);

        if (model is null)
        {
            return PackageModelerResult.Fail<SavedPackageModelResponse>(
                StatusCodes.Status404NotFound,
                "Saved package model not found.");
        }

        return PackageModelerResult.Ok(MapModel(model));
    }

    public async Task<PackageModelerResult<SavedPackageModelResponse>> SaveModelAsync(
        SavePackageModelRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var context = await ResolveCallerContextAsync(dbContext, cancellationToken);
        if (!context.Succeeded)
        {
            return PackageModelerResult.Fail<SavedPackageModelResponse>(
                context.StatusCode,
                context.ErrorMessage!);
        }

        var trimmedName = string.IsNullOrWhiteSpace(request.Name)
            ? "Custom Event Package"
            : request.Name.Trim();

        if (trimmedName.Length > 150)
        {
            return PackageModelerResult.Fail<SavedPackageModelResponse>(
                StatusCodes.Status400BadRequest,
                "Package model name must be 150 characters or fewer.");
        }

        if (request.GuestCount is < 1 or > 10000)
        {
            return PackageModelerResult.Fail<SavedPackageModelResponse>(
                StatusCodes.Status400BadRequest,
                "Guest count must be between 1 and 10,000.");
        }

        if (request.EventDurationHours is < 0.5m or > 24m)
        {
            return PackageModelerResult.Fail<SavedPackageModelResponse>(
                StatusCodes.Status400BadRequest,
                "Event duration must be between 0.5 and 24 hours.");
        }

        if (!string.IsNullOrWhiteSpace(request.Notes) && request.Notes.Trim().Length > 1000)
        {
            return PackageModelerResult.Fail<SavedPackageModelResponse>(
                StatusCodes.Status400BadRequest,
                "Notes must be 1000 characters or fewer.");
        }

        var existingCount = await dbContext.SavedPackageModels
            .AsNoTracking()
            .CountAsync(m => m.CustomerUserId == context.UserId, cancellationToken);

        if (existingCount >= MaxSavedModelsPerCustomer)
        {
            return PackageModelerResult.Fail<SavedPackageModelResponse>(
                StatusCodes.Status400BadRequest,
                $"You can save up to {MaxSavedModelsPerCustomer} package estimates per venue. Please delete an older estimate first.");
        }

        Guid? resolvedSpaceId = null;
        string? resolvedSpaceName = null;
        if (request.SpaceId.HasValue && request.SpaceId.Value != Guid.Empty)
        {
            var space = await dbContext.VenueSpaces
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == request.SpaceId.Value && s.IsActive, cancellationToken);

            if (space is null)
            {
                return PackageModelerResult.Fail<SavedPackageModelResponse>(
                    StatusCodes.Status400BadRequest,
                    "Selected venue space is invalid for this venue.");
            }

            resolvedSpaceId = space.Id;
            resolvedSpaceName = space.Name;
        }

        Guid? resolvedPackageId = null;
        string? resolvedPackageName = null;
        var packagePriceCents = 0;
        if (request.PackageId.HasValue && request.PackageId.Value != Guid.Empty)
        {
            var package = await dbContext.EventPackages
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    p => p.Id == request.PackageId.Value && p.IsActive && !p.IsSample && !p.IsDraft,
                    cancellationToken);

            if (package is null)
            {
                return PackageModelerResult.Fail<SavedPackageModelResponse>(
                    StatusCodes.Status400BadRequest,
                    "Selected event package is invalid or not bookable for this venue.");
            }

            resolvedPackageId = package.Id;
            resolvedPackageName = package.Name;
            packagePriceCents = Math.Max(0, package.PriceCents ?? 0);
        }

        var requestedAddOns = (request.VendorAddOns ?? [])
            .Where(a => a.OfferingId != Guid.Empty && a.Quantity > 0)
            .GroupBy(a => a.OfferingId)
            .Select(g => new PackageAddOnSelectionInput(g.Key, Math.Clamp(g.Sum(x => x.Quantity), 1, 100)))
            .ToList();

        var resolvedAddOns = new List<SavedPackageAddOnDto>();
        var addOnsTotalCents = 0;

        if (requestedAddOns.Count > 0)
        {
            var offeringIds = requestedAddOns.Select(a => a.OfferingId).ToList();
            var offerings = await dbContext.VendorOfferings
                .AsNoTracking()
                .Include(o => o.VenueVendor)
                    .ThenInclude(v => v!.VendorAccount)
                .Where(o => offeringIds.Contains(o.Id)
                            && o.IsActive
                            && o.IsVisibleOnStorefront
                            && o.VenueVendor != null
                            && o.VenueVendor.ApprovalStatus == VenueVendorApprovalStatuses.Approved
                            && o.VenueVendor.IsVisibleOnStorefront)
                .ToListAsync(cancellationToken);

            if (offerings.Count != offeringIds.Count)
            {
                return PackageModelerResult.Fail<SavedPackageModelResponse>(
                    StatusCodes.Status400BadRequest,
                    "One or more selected vendor add-ons are unavailable for this venue.");
            }

            if (request.EventDate.HasValue && _vendorAvailabilityService is not null)
            {
                var accountIds = offerings
                    .Where(o => o.VenueVendor is not null)
                    .Select(o => o.VenueVendor!.VendorAccountId)
                    .Distinct()
                    .ToList();

                var availabilityMap = await _vendorAvailabilityService.EvaluateForDateAsync(
                    accountIds,
                    request.EventDate.Value,
                    cancellationToken);

                foreach (var offering in offerings)
                {
                    if (offering.VenueVendor is not null
                        && availabilityMap.TryGetValue(offering.VenueVendor.VendorAccountId, out var avail)
                        && !avail.IsAvailable)
                    {
                        var unavailableVendorName = !string.IsNullOrWhiteSpace(offering.VenueVendor.DisplayNameOverride)
                            ? offering.VenueVendor.DisplayNameOverride.Trim()
                            : offering.VenueVendor.VendorAccount?.BusinessName ?? offering.Name;

                        return PackageModelerResult.Fail<SavedPackageModelResponse>(
                            StatusCodes.Status409Conflict,
                            $"'{unavailableVendorName}' is not available on {request.EventDate.Value:yyyy-MM-dd}: {avail.Message ?? avail.Reason}");
                    }
                }
            }

            var offeringMap = offerings.ToDictionary(o => o.Id);
            foreach (var selection in requestedAddOns)
            {
                var offering = offeringMap[selection.OfferingId];
                var effectiveQuantity = offering.MaxQuantity.HasValue
                    ? Math.Min(selection.Quantity, Math.Max(1, offering.MaxQuantity.Value))
                    : selection.Quantity;

                var calc = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
                    PricingModel: offering.PricingModel,
                    UnitPriceCents: offering.UnitPriceCents,
                    Quantity: effectiveQuantity,
                    GuestCount: request.GuestCount,
                    DurationHours: request.EventDurationHours,
                    MinimumGuestCount: offering.MinimumGuestCount,
                    MinimumChargeCents: offering.MinimumChargeCents));

                var vendorName = !string.IsNullOrWhiteSpace(offering.VenueVendor?.DisplayNameOverride)
                    ? offering.VenueVendor.DisplayNameOverride.Trim()
                    : offering.VenueVendor?.VendorAccount?.BusinessName ?? "Preferred Vendor";

                resolvedAddOns.Add(new SavedPackageAddOnDto(
                    OfferingId: offering.Id,
                    OfferingName: offering.Name,
                    VendorDisplayName: vendorName,
                    Category: offering.Category,
                    Quantity: effectiveQuantity,
                    SubtotalCents: calc.SubtotalCents));

                addOnsTotalCents += calc.SubtotalCents;
            }
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var entity = new SavedPackageModel
        {
            Id = Guid.NewGuid(),
            TenantId = context.TenantId,
            CustomerUserId = context.UserId,
            Name = trimmedName,
            EventDate = request.EventDate,
            EventType = NormalizeOptional(request.EventType, 80),
            GuestCount = request.GuestCount,
            EventDurationHours = request.EventDurationHours,
            IncludesAlcoholService = request.IncludesAlcoholService,
            SpaceId = resolvedSpaceId,
            SpaceName = resolvedSpaceName,
            PackageId = resolvedPackageId,
            PackageName = resolvedPackageName,
            PackagePriceCents = packagePriceCents,
            SelectedAddOnsJson = JsonSerializer.Serialize(resolvedAddOns),
            AddOnsTotalCents = addOnsTotalCents,
            EstimatedTotalCents = packagePriceCents + addOnsTotalCents,
            Notes = NormalizeOptional(request.Notes, 1000),
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        dbContext.SavedPackageModels.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return PackageModelerResult.Ok(MapModel(entity), StatusCodes.Status201Created);
    }

    public async Task<PackageModelerResult> DeleteModelAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var context = await ResolveCallerContextAsync(dbContext, cancellationToken);
        if (!context.Succeeded)
        {
            return PackageModelerResult.Fail(context.StatusCode, context.ErrorMessage!);
        }

        var model = await dbContext.SavedPackageModels
            .FirstOrDefaultAsync(m => m.Id == id && m.CustomerUserId == context.UserId, cancellationToken);

        if (model is null)
        {
            return PackageModelerResult.Fail(StatusCodes.Status404NotFound, "Saved package model not found.");
        }

        dbContext.SavedPackageModels.Remove(model);
        await dbContext.SaveChangesAsync(cancellationToken);
        return PackageModelerResult.Ok(StatusCodes.Status204NoContent);
    }

    private async Task<CallerContext> ResolveCallerContextAsync(
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return CallerContext.Fail(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return CallerContext.Fail(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var isAdministrator = _currentUserService.Roles.Contains(AppRoles.Administrator, StringComparer.Ordinal);
        if (!isAdministrator)
        {
            var isVenueCustomerOrAdmin =
                _currentUserService.Roles.Contains(AppRoles.VenueCustomer, StringComparer.Ordinal)
                || _currentUserService.Roles.Contains(AppRoles.VenueAdmin, StringComparer.Ordinal);

            if (!isVenueCustomerOrAdmin
                || !_currentUserService.TenantId.HasValue
                || _currentUserService.TenantId.Value != tenantId)
            {
                return CallerContext.Fail(StatusCodes.Status403Forbidden, "Access is restricted to your registered venue.");
            }
        }

        var tenantExists = await dbContext.Tenants
            .AsNoTracking()
            .AnyAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

        if (!tenantExists)
        {
            return CallerContext.Fail(StatusCodes.Status404NotFound, "Active venue tenant not found.");
        }

        return CallerContext.Ok(tenantId, _currentUserService.UserId.Value);
    }

    private static SavedPackageModelResponse MapModel(SavedPackageModel entity) =>
        new(
            Id: entity.Id,
            Name: entity.Name,
            EventDate: entity.EventDate,
            EventType: entity.EventType,
            GuestCount: entity.GuestCount,
            EventDurationHours: entity.EventDurationHours,
            IncludesAlcoholService: entity.IncludesAlcoholService,
            SpaceId: entity.SpaceId,
            SpaceName: entity.SpaceName,
            PackageId: entity.PackageId,
            PackageName: entity.PackageName,
            PackagePriceCents: entity.PackagePriceCents,
            VendorAddOns: DeserializeAddOns(entity.SelectedAddOnsJson),
            AddOnsTotalCents: entity.AddOnsTotalCents,
            EstimatedTotalCents: entity.EstimatedTotalCents,
            Notes: entity.Notes,
            CreatedAtUtc: entity.CreatedAtUtc,
            UpdatedAtUtc: entity.UpdatedAtUtc);

    private static List<SavedPackageAddOnDto> DeserializeAddOns(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<SavedPackageAddOnDto>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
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

    private readonly record struct CallerContext(
        bool Succeeded,
        int StatusCode,
        string? ErrorMessage,
        Guid TenantId,
        Guid UserId)
    {
        public static CallerContext Ok(Guid tenantId, Guid userId) =>
            new(true, StatusCodes.Status200OK, null, tenantId, userId);

        public static CallerContext Fail(int statusCode, string errorMessage) =>
            new(false, statusCode, errorMessage, Guid.Empty, Guid.Empty);
    }
}
