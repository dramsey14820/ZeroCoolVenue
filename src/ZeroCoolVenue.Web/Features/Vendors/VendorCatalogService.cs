using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed class VendorCatalogService : IVendorCatalogService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILocalizationService _localizationService;
    private readonly ILanguageContext _languageContext;
    private readonly VendorMarketplacePolicyOptions _policyOptions;
    private readonly IVendorAvailabilityService? _vendorAvailabilityService;

    public VendorCatalogService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        ILocalizationService localizationService,
        ILanguageContext languageContext,
        IOptions<VendorMarketplacePolicyOptions> policyOptions,
        IVendorAvailabilityService? vendorAvailabilityService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(languageContext);
        ArgumentNullException.ThrowIfNull(policyOptions);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _localizationService = localizationService;
        _languageContext = languageContext;
        _policyOptions = policyOptions.Value;
        _vendorAvailabilityService = vendorAvailabilityService;
    }

    public Task<VendorResult<PublicVendorCatalogResponse>> GetPublicCatalogAsync(
        CancellationToken cancellationToken = default) =>
        GetPublicCatalogForDateAsync(eventDate: null, cancellationToken);

    public async Task<VendorResult<PublicVendorCatalogResponse>> GetPublicCatalogForDateAsync(
        DateOnly? eventDate,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<PublicVendorCatalogResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var policy = ResolveVenuePolicy(tenant.VendorPolicyJson, _policyOptions);

        var rows = await dbContext.VendorOfferings
            .AsNoTracking()
            .Include(o => o.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .Where(o =>
                o.IsActive
                && o.IsVisibleOnStorefront
                && o.VenueVendor != null
                && o.VenueVendor.ApprovalStatus == VenueVendorApprovalStatuses.Approved
                && o.VenueVendor.IsVisibleOnStorefront)
            .ToListAsync(cancellationToken);

        var cultureCode = _languageContext.CurrentCultureCode;
        var isNonEnglish = !string.IsNullOrWhiteSpace(cultureCode)
            && !string.Equals(cultureCode, LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase);

        IReadOnlyDictionary<Guid, VendorDateAvailabilityDto>? availabilityByAccount = null;
        if (eventDate.HasValue && _vendorAvailabilityService is not null && rows.Count > 0)
        {
            var accountIds = rows
                .Where(r => r.VenueVendor is not null)
                .Select(r => r.VenueVendor!.VendorAccountId)
                .Distinct()
                .ToList();

            availabilityByAccount = await _vendorAvailabilityService.EvaluateForDateAsync(
                accountIds,
                eventDate.Value,
                cancellationToken);
        }

        var offerings = new List<PublicVendorCatalogOfferingDto>(rows.Count);
        foreach (var row in rows
            .OrderBy(o => o.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.SortOrder)
            .ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase))
        {
            var vendor = row.VenueVendor!;
            var vendorName = !string.IsNullOrWhiteSpace(vendor.DisplayNameOverride)
                ? vendor.DisplayNameOverride
                : vendor.VendorAccount?.BusinessName ?? string.Empty;
            var vendorDesc = !string.IsNullOrWhiteSpace(vendor.DescriptionOverride)
                ? vendor.DescriptionOverride
                : vendor.VendorAccount?.Description;
            var offeringName = row.Name;
            var offeringDesc = row.Description;

            if (isNonEnglish)
            {
                var localizedVendor = await _localizationService.ResolveVenueVendorAsync(
                    new VenueVendorSummaryDto(
                        Id: vendor.Id,
                        VendorAccountId: vendor.VendorAccountId,
                        HasLoginAccount: vendor.VendorAccount?.UserId.HasValue == true,
                        BusinessName: vendor.VendorAccount?.BusinessName ?? vendorName,
                        DisplayName: vendorName,
                        ContactName: string.Empty,
                        Email: string.Empty,
                        Phone: null,
                        WebsiteUrl: null,
                        Description: vendor.VendorAccount?.Description,
                        EffectiveDescription: vendorDesc,
                        LogoUrl: null,
                        PrimaryCategory: vendor.PrimaryCategory,
                        ApprovalStatus: vendor.ApprovalStatus,
                        DisplayNameOverride: vendor.DisplayNameOverride,
                        DescriptionOverride: vendor.DescriptionOverride,
                        PhotoUrls: [],
                        LoadInNotes: null,
                        ManagedByVenue: vendor.ManagedByVenue,
                        IsVisibleOnStorefront: vendor.IsVisibleOnStorefront,
                        ApprovedAtUtc: vendor.ApprovedAtUtc,
                        SuspendedOrRemovedAtUtc: vendor.SuspendedOrRemovedAtUtc,
                        CreatedAtUtc: vendor.CreatedAtUtc,
                        UpdatedAtUtc: vendor.UpdatedAtUtc,
                        LatestInvite: null),
                    cultureCode,
                    includeDraft: false,
                    cancellationToken);

                var localizedOffering = await _localizationService.ResolveVendorOfferingAsync(
                    new VendorOfferingDto(
                        Id: row.Id,
                        VenueVendorId: row.VenueVendorId,
                        VendorDisplayName: localizedVendor.DisplayName,
                        Name: row.Name,
                        Description: row.Description,
                        Category: row.Category,
                        PricingModel: row.PricingModel,
                        UnitPriceCents: row.UnitPriceCents,
                        MinimumGuestCount: row.MinimumGuestCount,
                        MinimumChargeCents: row.MinimumChargeCents,
                        MaxQuantity: row.MaxQuantity,
                        LeadTimeDays: row.LeadTimeDays,
                        FinalCountDeadlineDaysBeforeEvent: row.FinalCountDeadlineDaysBeforeEvent,
                        CapacityNote: row.CapacityNote,
                        IsVisibleOnStorefront: row.IsVisibleOnStorefront,
                        IsActive: row.IsActive,
                        SortOrder: row.SortOrder,
                        CreatedAtUtc: row.CreatedAtUtc,
                        UpdatedAtUtc: row.UpdatedAtUtc),
                    cultureCode,
                    includeDraft: false,
                    cancellationToken);

                vendorName = localizedVendor.DisplayName;
                vendorDesc = localizedVendor.EffectiveDescription;
                offeringName = localizedOffering.Name;
                offeringDesc = localizedOffering.Description;
            }

            VendorDateAvailabilityDto? availability = null;
            availabilityByAccount?.TryGetValue(vendor.VendorAccountId, out availability);

            offerings.Add(new PublicVendorCatalogOfferingDto(
                OfferingId: row.Id,
                VenueVendorId: row.VenueVendorId,
                VendorDisplayName: vendorName,
                VendorDescription: vendorDesc,
                Name: offeringName,
                Description: offeringDesc,
                Category: row.Category,
                PricingModel: row.PricingModel,
                UnitPriceCents: row.UnitPriceCents,
                MinimumGuestCount: row.MinimumGuestCount,
                MinimumChargeCents: row.MinimumChargeCents,
                MaxQuantity: row.MaxQuantity,
                LeadTimeDays: row.LeadTimeDays,
                FinalCountDeadlineDaysBeforeEvent: row.FinalCountDeadlineDaysBeforeEvent,
                CapacityNote: row.CapacityNote,
                IsAvailableForDate: availability?.IsAvailable ?? true,
                AvailabilityReason: availability?.Reason,
                AvailabilityMessage: availability?.Message));
        }

        return VendorResult.Ok(new PublicVendorCatalogResponse(
            VenueName: tenant.Name,
            VendorConfirmationHoldHours: policy.VendorConfirmationHoldHours,
            PartialFailurePolicy: policy.PartialFailurePolicy,
            CancellationPolicy: policy.DefaultCancellationPolicy,
            Offerings: offerings));
    }

    public async Task<VendorResult<IReadOnlyList<ReservationVendorLegDto>>> GetCustomerReservationLegsAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VendorResult.Fail<IReadOnlyList<ReservationVendorLegDto>>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<IReadOnlyList<ReservationVendorLegDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var reservation = await dbContext.EventReservations
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.Id == reservationId && r.CustomerUserId == _currentUserService.UserId.Value,
                cancellationToken);

        if (reservation is null)
        {
            return VendorResult.Fail<IReadOnlyList<ReservationVendorLegDto>>(
                StatusCodes.Status404NotFound,
                "Event reservation not found.");
        }

        var legs = await dbContext.ReservationVendorLegs
            .AsNoTracking()
            .Where(l => l.ReservationId == reservationId)
            .ToListAsync(cancellationToken);

        return VendorResult.Ok<IReadOnlyList<ReservationVendorLegDto>>(
            legs.OrderBy(l => l.CreatedAtUtc).Select(MapLeg).ToList());
    }

    public async Task<VendorResult<IReadOnlyList<ReservationVendorLegDto>>> GetAdminReservationLegsAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<IReadOnlyList<ReservationVendorLegDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var exists = await dbContext.EventReservations
            .AsNoTracking()
            .AnyAsync(r => r.Id == reservationId, cancellationToken);

        if (!exists)
        {
            return VendorResult.Fail<IReadOnlyList<ReservationVendorLegDto>>(
                StatusCodes.Status404NotFound,
                "Event reservation not found for this venue.");
        }

        var legs = await dbContext.ReservationVendorLegs
            .AsNoTracking()
            .Where(l => l.ReservationId == reservationId)
            .ToListAsync(cancellationToken);

        return VendorResult.Ok<IReadOnlyList<ReservationVendorLegDto>>(
            legs.OrderBy(l => l.CreatedAtUtc).Select(MapLeg).ToList());
    }

    public async Task<VendorResult<IReadOnlyList<VendorBookingLegDto>>> GetMyVendorBookingLegsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAuthenticated
            || !_currentUserService.UserId.HasValue
            || _currentUserService.TenantId.HasValue
            || !_currentUserService.IsInRole(AppRoles.Vendor))
        {
            return VendorResult.Fail<IReadOnlyList<VendorBookingLegDto>>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<IReadOnlyList<VendorBookingLegDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var myVendor = await dbContext.VenueVendors
            .AsNoTracking()
            .FirstOrDefaultAsync(
                v => v.VendorAccount != null
                     && v.VendorAccount.UserId == _currentUserService.UserId.Value
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        if (myVendor is null)
        {
            return VendorResult.Fail<IReadOnlyList<VendorBookingLegDto>>(
                StatusCodes.Status404NotFound,
                "Vendor profile not found for this venue.");
        }

        var legs = await dbContext.ReservationVendorLegs
            .AsNoTracking()
            .Include(l => l.Reservation)
            .ThenInclude(r => r!.Lead)
            .Where(l => l.VenueVendorId == myVendor.Id)
            .ToListAsync(cancellationToken);

        var mapped = legs
            .OrderByDescending(l => l.CreatedAtUtc)
            .Select(l =>
            {
                var isConfirmed = string.Equals(l.LegStatus, VendorLegStatuses.Confirmed, StringComparison.Ordinal);
                var lead = l.Reservation?.Lead;
                return new VendorBookingLegDto(
                    LegId: l.Id,
                    ReservationId: l.ReservationId,
                    EventDate: l.Reservation?.EventDate ?? default,
                    PackageName: l.Reservation?.PackageName ?? string.Empty,
                    GuestCount: l.GuestCountSnapshot ?? l.Reservation?.GuestCount,
                    EventDurationHours: l.DurationHoursSnapshot ?? l.Reservation?.EventDurationHours,
                    OfferingNameSnapshot: l.OfferingNameSnapshot,
                    CategorySnapshot: l.CategorySnapshot,
                    PricingModelSnapshot: l.PricingModelSnapshot,
                    UnitPriceCentsSnapshot: l.UnitPriceCentsSnapshot,
                    Quantity: l.Quantity,
                    SubtotalCents: l.SubtotalCents,
                    RefundedCents: l.RefundedCents,
                    LegStatus: l.LegStatus,
                    DecisionReason: l.DecisionReason,
                    HoldExpiresAtUtc: l.HoldExpiresAtUtc,
                    RespondedAtUtc: l.RespondedAtUtc,
                    FinalCountDeadlineDate: l.FinalCountDeadlineDate,
                    CustomerName: isConfirmed ? lead?.FullName : null,
                    CustomerEmail: isConfirmed ? lead?.Email : null,
                    CustomerPhone: isConfirmed ? lead?.Phone : null,
                    CreatedAtUtc: l.CreatedAtUtc);
            })
            .ToList();

        return VendorResult.Ok<IReadOnlyList<VendorBookingLegDto>>(mapped);
    }

    public static VendorMarketplacePolicyOptions ResolveVenuePolicy(
        string? vendorPolicyJson,
        VendorMarketplacePolicyOptions defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);

        var effective = new VendorMarketplacePolicyOptions
        {
            PartialFailurePolicy = defaults.PartialFailurePolicy,
            VendorConfirmationHoldHours = defaults.VendorConfirmationHoldHours,
            CredentialPolicyMode = defaults.CredentialPolicyMode,
            DefaultCancellationPolicy = defaults.DefaultCancellationPolicy,
            DocumentReminderDaysBeforeEvent = [.. defaults.DocumentReminderDaysBeforeEvent],
            DefaultFinalCountDeadlineDaysBeforeEvent = defaults.DefaultFinalCountDeadlineDaysBeforeEvent
        };

        if (string.IsNullOrWhiteSpace(vendorPolicyJson) || string.Equals(vendorPolicyJson.Trim(), "{}", StringComparison.Ordinal))
        {
            return effective;
        }

        try
        {
            var overrides = JsonSerializer.Deserialize<VendorMarketplacePolicyOptions>(vendorPolicyJson, JsonOptions);
            if (overrides is null)
            {
                return effective;
            }

            if (!string.IsNullOrWhiteSpace(overrides.PartialFailurePolicy))
            {
                effective.PartialFailurePolicy = overrides.PartialFailurePolicy;
            }

            if (overrides.VendorConfirmationHoldHours > 0)
            {
                effective.VendorConfirmationHoldHours = overrides.VendorConfirmationHoldHours;
            }

            if (!string.IsNullOrWhiteSpace(overrides.CredentialPolicyMode))
            {
                effective.CredentialPolicyMode = overrides.CredentialPolicyMode;
            }

            if (overrides.DefaultCancellationPolicy is not null)
            {
                effective.DefaultCancellationPolicy = overrides.DefaultCancellationPolicy;
            }

            if (overrides.DefaultFinalCountDeadlineDaysBeforeEvent >= 0)
            {
                effective.DefaultFinalCountDeadlineDaysBeforeEvent = overrides.DefaultFinalCountDeadlineDaysBeforeEvent;
            }
        }
        catch (JsonException)
        {
            // Malformed JSON falls back safely to platform defaults.
        }

        return effective;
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

    private static ReservationVendorLegDto MapLeg(ReservationVendorLeg l) =>
        new(
            Id: l.Id,
            ReservationId: l.ReservationId,
            VenueVendorId: l.VenueVendorId,
            VendorOfferingId: l.VendorOfferingId,
            VendorNameSnapshot: l.VendorNameSnapshot,
            OfferingNameSnapshot: l.OfferingNameSnapshot,
            CategorySnapshot: l.CategorySnapshot,
            PricingModelSnapshot: l.PricingModelSnapshot,
            UnitPriceCentsSnapshot: l.UnitPriceCentsSnapshot,
            Quantity: l.Quantity,
            GuestCountSnapshot: l.GuestCountSnapshot,
            DurationHoursSnapshot: l.DurationHoursSnapshot,
            MinimumGuestCountSnapshot: l.MinimumGuestCountSnapshot,
            MinimumChargeCentsSnapshot: l.MinimumChargeCentsSnapshot,
            SubtotalCents: l.SubtotalCents,
            RefundedCents: l.RefundedCents,
            LegStatus: l.LegStatus,
            DecisionReason: l.DecisionReason,
            HoldExpiresAtUtc: l.HoldExpiresAtUtc,
            RespondedAtUtc: l.RespondedAtUtc,
            FinalCountDeadlineDate: l.FinalCountDeadlineDate,
            ReplacedByLegId: l.ReplacedByLegId,
            CreatedAtUtc: l.CreatedAtUtc);
}
