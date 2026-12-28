namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public static class VendorAvailabilityOverrideStatuses
{
    public const string Available = "Available";
    public const string Unavailable = "Unavailable";
    public const string Booked = "Booked";

    public static IReadOnlyList<string> All { get; } =
    [
        Available,
        Unavailable,
        Booked
    ];
}

public static class VendorAvailabilityReasons
{
    public const string Available = "Available";
    public const string ClosedDayOfWeek = "ClosedDayOfWeek";
    public const string BlackoutDate = "BlackoutDate";
    public const string ManuallyBlocked = "ManuallyBlocked";
    public const string AlreadyBooked = "AlreadyBooked";
}

public sealed record VendorWeeklyAvailabilityDayDto(
    int DayOfWeek,
    bool IsAvailable,
    string? StartTime = null,
    string? EndTime = null,
    int MaxEventsPerDay = 1);

public sealed record UpdateVendorWeeklyAvailabilityRequest(
    IReadOnlyList<VendorWeeklyAvailabilityDayDto> Days);

public sealed record VendorAvailabilityOverrideDto(
    Guid Id,
    DateOnly Date,
    string Status,
    int? MaxEventsOverride,
    string? Note,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertVendorAvailabilityOverrideRequest(
    DateOnly Date,
    string Status,
    int? MaxEventsOverride = null,
    string? Note = null);

public sealed record VendorCalendarBookedEventDto(
    Guid ReservationId,
    Guid TenantId,
    string VenueName,
    string OfferingName,
    string LegStatus);

public sealed record VendorCalendarDayDto(
    DateOnly Date,
    bool IsAvailable,
    string Reason,
    bool WeeklyAvailable,
    string? OverrideStatus,
    string? OverrideNote,
    int MaxEventsPerDay,
    int BookedEventCount,
    IReadOnlyList<VendorCalendarBookedEventDto> BookedEvents);

public sealed record VendorAvailabilityScheduleResponse(
    Guid VendorAccountId,
    IReadOnlyList<VendorWeeklyAvailabilityDayDto> WeeklyDays,
    IReadOnlyList<VendorAvailabilityOverrideDto> Overrides);

public sealed record VendorCalendarMonthResponse(
    Guid VendorAccountId,
    int Year,
    int Month,
    IReadOnlyList<VendorCalendarDayDto> Days);

public sealed record VendorDateAvailabilityDto(
    Guid VendorAccountId,
    DateOnly Date,
    bool IsAvailable,
    string Reason,
    int MaxEventsPerDay,
    int BookedEventCount,
    string? Message);

public interface IVendorAvailabilityService
{
    Task<VendorResult<VendorAvailabilityScheduleResponse>> GetMyScheduleAsync(
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorAvailabilityScheduleResponse>> UpdateMyWeeklyScheduleAsync(
        UpdateVendorWeeklyAvailabilityRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorAvailabilityOverrideDto>> UpsertMyOverrideAsync(
        UpsertVendorAvailabilityOverrideRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult> DeleteMyOverrideAsync(
        DateOnly date,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorCalendarMonthResponse>> GetMyCalendarMonthAsync(
        int year,
        int month,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, VendorDateAvailabilityDto>> EvaluateForDateAsync(
        IReadOnlyCollection<Guid> vendorAccountIds,
        DateOnly eventDate,
        CancellationToken cancellationToken = default);
}
