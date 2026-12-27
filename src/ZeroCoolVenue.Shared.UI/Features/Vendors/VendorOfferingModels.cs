namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public sealed record VendorOfferingDto(
    Guid Id,
    Guid VenueVendorId,
    string VendorDisplayName,
    string Name,
    string Description,
    string Category,
    string PricingModel,
    int UnitPriceCents,
    int? MinimumGuestCount,
    int? MinimumChargeCents,
    int? MaxQuantity,
    int LeadTimeDays,
    int? FinalCountDeadlineDaysBeforeEvent,
    string? CapacityNote,
    bool IsVisibleOnStorefront,
    bool IsActive,
    int SortOrder,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertVendorOfferingRequest(
    string Name,
    string Description,
    string Category,
    string PricingModel,
    int UnitPriceCents,
    int? MinimumGuestCount,
    int? MinimumChargeCents,
    int? MaxQuantity,
    int LeadTimeDays,
    int? FinalCountDeadlineDaysBeforeEvent,
    string? CapacityNote,
    bool IsActive = true,
    int SortOrder = 0);

public sealed record SetOfferingVisibilityRequest(bool IsVisibleOnStorefront);

public sealed record OfferingPriceCalculationInput(
    string PricingModel,
    int UnitPriceCents,
    int Quantity,
    int? GuestCount,
    decimal? DurationHours,
    int? MinimumGuestCount,
    int? MinimumChargeCents);

public sealed record OfferingPriceCalculationResult(
    int SubtotalCents,
    int EffectiveGuestCount,
    decimal? EffectiveDurationHours,
    bool MinimumGuestCountApplied,
    bool MinimumChargeApplied);

public static class VendorOfferingPricingCalculator
{
    public static OfferingPriceCalculationResult Calculate(OfferingPriceCalculationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var unitPrice = Math.Max(0, input.UnitPriceCents);
        var quantity = Math.Max(1, input.Quantity);
        var requestedGuests = Math.Max(1, input.GuestCount ?? 1);
        var effectiveGuests = requestedGuests;
        var minGuestApplied = false;
        decimal? effectiveHours = null;

        long rawSubtotal;
        switch (input.PricingModel)
        {
            case VendorPricingModels.PerHour:
                effectiveHours = Math.Max(0.5m, input.DurationHours ?? 1m);
                rawSubtotal = (long)Math.Round(unitPrice * effectiveHours.Value * quantity, MidpointRounding.AwayFromZero);
                break;

            case VendorPricingModels.PerGuest:
                if (input.MinimumGuestCount.HasValue && input.MinimumGuestCount.Value > requestedGuests)
                {
                    effectiveGuests = input.MinimumGuestCount.Value;
                    minGuestApplied = true;
                }

                rawSubtotal = (long)unitPrice * effectiveGuests * quantity;
                break;

            case VendorPricingModels.Quantity:
            case VendorPricingModels.Flat:
            default:
                rawSubtotal = (long)unitPrice * quantity;
                break;
        }

        var minChargeApplied = false;
        if (input.MinimumChargeCents.HasValue && input.MinimumChargeCents.Value > rawSubtotal)
        {
            rawSubtotal = input.MinimumChargeCents.Value;
            minChargeApplied = true;
        }

        var subtotal = (int)Math.Clamp(rawSubtotal, 0L, int.MaxValue);
        return new OfferingPriceCalculationResult(
            SubtotalCents: subtotal,
            EffectiveGuestCount: effectiveGuests,
            EffectiveDurationHours: effectiveHours,
            MinimumGuestCountApplied: minGuestApplied,
            MinimumChargeApplied: minChargeApplied);
    }
}

public interface IVendorOfferingService
{
    Task<VendorResult<IReadOnlyList<VendorOfferingDto>>> GetAdminOfferingsAsync(
        Guid? venueVendorId = null,
        bool includeInactive = true,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorOfferingDto>> CreateOfferingAsAdminAsync(
        Guid venueVendorId,
        UpsertVendorOfferingRequest request,
        bool visibleOnStorefront = false,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorOfferingDto>> UpdateOfferingAsAdminAsync(
        Guid offeringId,
        UpsertVendorOfferingRequest request,
        bool? visibleOnStorefront = null,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorOfferingDto>> SetOfferingVisibilityAsync(
        Guid offeringId,
        SetOfferingVisibilityRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult> ArchiveOfferingAsAdminAsync(
        Guid offeringId,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<VendorOfferingDto>>> GetMyOfferingsAsync(
        bool includeInactive = true,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorOfferingDto>> CreateMyOfferingAsync(
        UpsertVendorOfferingRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorOfferingDto>> UpdateMyOfferingAsync(
        Guid offeringId,
        UpsertVendorOfferingRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult> ArchiveMyOfferingAsync(
        Guid offeringId,
        CancellationToken cancellationToken = default);
}
