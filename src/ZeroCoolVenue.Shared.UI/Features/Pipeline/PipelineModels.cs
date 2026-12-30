namespace ZeroCoolVenue.Shared.UI.Features.Pipeline;

public static class ReservationStatuses
{
    public const string PendingDeposit = "PendingDeposit";
    public const string DateHeld = "DateHeld";
    public const string Contracted = "Contracted";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string NoShow = "NoShow";
}

public static class DateUnavailableReasons
{
    public const string PastDate = "PastDate";
    public const string Reserved = "Reserved";
    public const string ExternalCalendarBusy = "ExternalCalendarBusy";
}

public sealed record DateAvailabilityResponse(
    DateOnly RequestedDate,
    bool IsAvailable,
    string? UnavailableReason,
    IReadOnlyList<DateOnly> NearbyAvailableDates,
    string TimeZoneId);

public sealed record MonthAvailabilityResponse(
    int Year,
    int Month,
    IReadOnlyList<DateOnly> ReservedDates,
    string TimeZoneId);

public sealed record SubmitInquiryRequest(
    string FullName,
    string Email,
    string? Phone,
    string? EventType,
    DateOnly? PreferredEventDate,
    string? GuestCountRange,
    string? Notes);

public sealed record InquiryResponse(
    Guid LeadId,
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

public sealed record AdminLeadResponse(
    Guid Id,
    Guid? CustomerUserId,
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

public sealed record UpdateLeadStatusRequest(string Status);

public sealed record CreateReservationRequest(
    Guid LeadId,
    DateOnly EventDate,
    IReadOnlyList<Guid>? SelectedSpaceIds,
    Guid? PackageId,
    string? PackageName,
    IReadOnlyList<string>? SelectedOptions,
    string Status,
    int TotalContractCents,
    int DepositPaidCents);

public sealed record UpdateReservationStatusRequest(string Status);

public sealed record RescheduleReservationRequest(DateOnly NewEventDate, string? Reason = null);

public sealed record AdminReservationResponse(
    Guid Id,
    Guid LeadId,
    Guid? CustomerUserId,
    string GuestFullName,
    string GuestEmail,
    DateOnly EventDate,
    IReadOnlyList<Guid> SelectedSpaceIds,
    Guid? PackageId,
    string PackageName,
    IReadOnlyList<string> SelectedOptions,
    string Status,
    int TotalContractCents,
    int DepositPaidCents,
    DateOnly? BalanceDueDate,
    DateTimeOffset CreatedAtUtc);

public sealed record PipelineResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static PipelineResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static PipelineResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static PipelineResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static PipelineResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record PipelineResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IPipelineService
{
    Task<PipelineResult<DateAvailabilityResponse>> CheckDateAvailabilityAsync(
        DateOnly date,
        CancellationToken cancellationToken = default);

    Task<PipelineResult<MonthAvailabilityResponse>> GetMonthAvailabilityAsync(
        int year,
        int month,
        CancellationToken cancellationToken = default);

    Task<PipelineResult<InquiryResponse>> SubmitInquiryAsync(
        SubmitInquiryRequest request,
        CancellationToken cancellationToken = default);

    Task<PipelineResult<IReadOnlyList<AdminLeadResponse>>> GetLeadsAsync(
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<PipelineResult<AdminLeadResponse>> UpdateLeadStatusAsync(
        Guid leadId,
        UpdateLeadStatusRequest request,
        CancellationToken cancellationToken = default);

    Task<PipelineResult<IReadOnlyList<AdminReservationResponse>>> GetReservationsAsync(
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<PipelineResult<AdminReservationResponse>> CreateReservationAsync(
        CreateReservationRequest request,
        CancellationToken cancellationToken = default);

    Task<PipelineResult<AdminReservationResponse>> UpdateReservationStatusAsync(
        Guid reservationId,
        UpdateReservationStatusRequest request,
        CancellationToken cancellationToken = default);

    Task<PipelineResult<AdminReservationResponse>> RescheduleReservationAsync(
        Guid reservationId,
        RescheduleReservationRequest request,
        CancellationToken cancellationToken = default);
}
