using ZeroCoolVenue.Shared.UI.Features.Payments;

namespace ZeroCoolVenue.Shared.UI.Features.Portal;

public sealed record CustomerLeadDto(
    Guid Id,
    string FullName,
    string Email,
    string? Phone,
    string? EventType,
    DateOnly? PreferredEventDate,
    string? GuestCountRange,
    string? Notes,
    string Source,
    string Status,
    DateTimeOffset CreatedAtUtc);

public sealed record CustomerTourDto(
    Guid BookingId,
    DateTimeOffset TourStartUtc,
    DateTimeOffset TourEndUtc,
    string LocalTourLabel,
    string Status,
    bool CanCancel,
    DateTimeOffset CreatedAtUtc);

public sealed record CustomerReservationDto(
    Guid Id,
    DateOnly EventDate,
    IReadOnlyList<Guid> SelectedSpaceIds,
    Guid? PackageId,
    string PackageName,
    IReadOnlyList<string> SelectedOptions,
    string Status,
    int TotalContractCents,
    int DepositPaidCents,
    int RemainingBalanceCents,
    DateOnly? BalanceDueDate,
    bool CanEditOptions,
    DateTimeOffset CreatedAtUtc);

public sealed record CustomerPaymentDto(
    Guid Id,
    Guid? ReservationId,
    string Provider,
    string ExternalCheckoutId,
    string? ExternalPaymentId,
    string PaymentType,
    int AmountCents,
    string Currency,
    string Status,
    DateTimeOffset CreatedAtUtc);

public sealed record PortalSpaceOptionDto(
    Guid Id,
    string Name,
    int CapacityMin,
    int CapacityMax);

public sealed record PortalPackageOptionDto(
    Guid Id,
    string Name,
    string GuestTierLabel,
    string PriceDisplay,
    int? PriceCents);

public sealed record CustomerPortalOverviewResponse(
    string VenueName,
    string CustomerFullName,
    string CustomerEmail,
    int MinTourNoticeHours,
    IReadOnlyList<CustomerLeadDto> Requests,
    IReadOnlyList<CustomerTourDto> Tours,
    IReadOnlyList<CustomerReservationDto> Reservations,
    IReadOnlyList<CustomerPaymentDto> Payments,
    IReadOnlyList<PortalSpaceOptionDto> AvailableSpaces,
    IReadOnlyList<PortalPackageOptionDto> AvailablePackages);

public sealed record UpdateCustomerRequestInput(
    string? EventType,
    DateOnly? PreferredEventDate,
    string? GuestCountRange,
    string? Notes);

public sealed record UpdateReservationOptionsRequest(
    IReadOnlyList<Guid>? SelectedSpaceIds,
    Guid? PackageId,
    IReadOnlyList<string>? SelectedOptions);

public sealed record CustomerInitiatePaymentRequest(
    string PaymentType,
    bool AcceptedNonRefundableTerms,
    string? SuccessUrl = null,
    string? CancelUrl = null);

public sealed record PortalResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static PortalResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static PortalResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static PortalResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static PortalResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record PortalResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ICustomerPortalService
{
    Task<PortalResult<CustomerPortalOverviewResponse>> GetOverviewAsync(CancellationToken cancellationToken = default);

    Task<PortalResult<CustomerLeadDto>> UpdateRequestAsync(
        Guid leadId,
        UpdateCustomerRequestInput request,
        CancellationToken cancellationToken = default);

    Task<PortalResult<CustomerTourDto>> CancelTourAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default);

    Task<PortalResult<CustomerReservationDto>> UpdateReservationOptionsAsync(
        Guid reservationId,
        UpdateReservationOptionsRequest request,
        CancellationToken cancellationToken = default);

    Task<PortalResult<CheckoutSessionResponse>> InitiateReservationPaymentAsync(
        Guid reservationId,
        CustomerInitiatePaymentRequest request,
        CancellationToken cancellationToken = default);
}
