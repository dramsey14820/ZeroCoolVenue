namespace ZeroCoolVenue.Shared.UI.Features.Tours;

public static class TourBookingStatuses
{
    public const string Confirmed = "Confirmed";
    public const string Cancelled = "Cancelled";
    public const string Completed = "Completed";
    public const string NoShow = "NoShow";
}

public static class LeadSources
{
    public const string TourBooking = "TourBooking";
    public const string Inquiry = "Inquiry";
    public const string CustomerRegistration = "CustomerRegistration";
}

public static class LeadStatuses
{
    public const string New = "New";
    public const string TourScheduled = "TourScheduled";
    public const string ProposalSent = "ProposalSent";
    public const string Booked = "Booked";
    public const string Closed = "Closed";
}

public static class TourSlotUnavailableReasons
{
    public const string AlreadyBooked = "AlreadyBooked";
    public const string NoticeRequired = "NoticeRequired";
    public const string ExternalCalendarBusy = "ExternalCalendarBusy";
}

public sealed record TourSlotResponse(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string LocalStartLabel,
    string LocalEndLabel,
    bool IsAvailable,
    string? UnavailableReason = null);

public sealed record TourDaySlotsResponse(
    DateOnly Date,
    string TimeZoneId,
    int SlotDurationMinutes,
    int MinLeadHours,
    bool IsClosedDay,
    IReadOnlyList<TourSlotResponse> Slots);

public sealed record BookTourRequest(
    DateTimeOffset TourStartUtc,
    string FullName,
    string Email,
    string? Phone,
    string? EventType,
    DateOnly? PreferredEventDate,
    string? GuestCountRange,
    string? Notes);

public sealed record RegisterAndBookTourRequest(
    DateTimeOffset TourStartUtc,
    string FullName,
    string Email,
    string Password,
    string? Phone,
    string? EventType,
    DateOnly? PreferredEventDate,
    string? GuestCountRange,
    string? Notes);

public sealed record TourBookingResponse(
    Guid BookingId,
    Guid LeadId,
    DateTimeOffset TourStartUtc,
    DateTimeOffset TourEndUtc,
    string LocalTourLabel,
    string TimeZoneId,
    string Status,
    string FullName,
    string Email,
    string? Phone,
    bool EmailConfirmationSent,
    bool SmsConfirmationSent,
    DateTimeOffset CreatedAtUtc);

public sealed record AdminTourBookingResponse(
    Guid BookingId,
    Guid LeadId,
    Guid? CustomerUserId,
    DateTimeOffset TourStartUtc,
    DateTimeOffset TourEndUtc,
    string LocalTourLabel,
    string Status,
    string FullName,
    string Email,
    string? Phone,
    string? EventType,
    DateOnly? PreferredEventDate,
    string? GuestCountRange,
    string? Notes,
    DateTimeOffset CreatedAtUtc);

public sealed record TourResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static TourResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static TourResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static TourResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static TourResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record TourResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ITourBookingService
{
    Task<TourResult<TourDaySlotsResponse>> GetAvailableSlotsAsync(
        DateOnly date,
        CancellationToken cancellationToken = default);

    Task<TourResult<TourBookingResponse>> BookTourAsync(
        BookTourRequest request,
        CancellationToken cancellationToken = default);

    Task<TourResult<TourBookingResponse>> RegisterAndBookTourAsync(
        RegisterAndBookTourRequest request,
        CancellationToken cancellationToken = default);

    Task<TourResult<IReadOnlyList<AdminTourBookingResponse>>> GetAdminToursAsync(
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<TourResult<AdminTourBookingResponse>> CancelTourAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default);
}
