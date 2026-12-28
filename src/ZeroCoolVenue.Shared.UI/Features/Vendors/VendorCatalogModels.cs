namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public sealed record PublicVendorCatalogOfferingDto(
    Guid OfferingId,
    Guid VenueVendorId,
    string VendorDisplayName,
    string? VendorDescription,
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
    bool IsAvailableForDate = true,
    string? AvailabilityReason = null,
    string? AvailabilityMessage = null);

public sealed record PublicVendorCatalogResponse(
    string VenueName,
    int VendorConfirmationHoldHours,
    string PartialFailurePolicy,
    VendorCancellationPolicyTemplate CancellationPolicy,
    IReadOnlyList<PublicVendorCatalogOfferingDto> Offerings);

public sealed record ReservationVendorLegDto(
    Guid Id,
    Guid ReservationId,
    Guid VenueVendorId,
    Guid? VendorOfferingId,
    string VendorNameSnapshot,
    string OfferingNameSnapshot,
    string CategorySnapshot,
    string PricingModelSnapshot,
    int UnitPriceCentsSnapshot,
    int Quantity,
    int? GuestCountSnapshot,
    decimal? DurationHoursSnapshot,
    int? MinimumGuestCountSnapshot,
    int? MinimumChargeCentsSnapshot,
    int SubtotalCents,
    int RefundedCents,
    string LegStatus,
    string? DecisionReason,
    DateTimeOffset HoldExpiresAtUtc,
    DateTimeOffset? RespondedAtUtc,
    DateOnly? FinalCountDeadlineDate,
    Guid? ReplacedByLegId,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Vendor-scoped view of a booking leg. Customer contact details are omitted (null) until LegStatus == Confirmed.
/// </summary>
public sealed record VendorBookingLegDto(
    Guid LegId,
    Guid ReservationId,
    DateOnly EventDate,
    string PackageName,
    int? GuestCount,
    decimal? EventDurationHours,
    string OfferingNameSnapshot,
    string CategorySnapshot,
    string PricingModelSnapshot,
    int UnitPriceCentsSnapshot,
    int Quantity,
    int SubtotalCents,
    int RefundedCents,
    string LegStatus,
    string? DecisionReason,
    DateTimeOffset HoldExpiresAtUtc,
    DateTimeOffset? RespondedAtUtc,
    DateOnly? FinalCountDeadlineDate,
    string? CustomerName,
    string? CustomerEmail,
    string? CustomerPhone,
    DateTimeOffset CreatedAtUtc);

public interface IVendorCatalogService
{
    Task<VendorResult<PublicVendorCatalogResponse>> GetPublicCatalogAsync(
        CancellationToken cancellationToken = default);

    Task<VendorResult<PublicVendorCatalogResponse>> GetPublicCatalogForDateAsync(
        DateOnly? eventDate,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<ReservationVendorLegDto>>> GetCustomerReservationLegsAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<ReservationVendorLegDto>>> GetAdminReservationLegsAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<VendorBookingLegDto>>> GetMyVendorBookingLegsAsync(
        CancellationToken cancellationToken = default);
}
