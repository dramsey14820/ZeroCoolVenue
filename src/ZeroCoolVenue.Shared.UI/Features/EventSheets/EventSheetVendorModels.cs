using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public sealed record CreateManualVendorEntryRequest(
    string VendorName,
    string Category = VendorCategories.Other,
    string? OfferingName = null,
    string? DayOfContactName = null,
    string? DayOfContactPhone = null,
    string? DayOfContactEmail = null,
    string ContactVisibility = SheetContactVisibilities.AllParticipants,
    int ArrivalDayOffset = 0,
    TimeOnly? ArrivalLocal = null,
    int SetupReadyDayOffset = 0,
    TimeOnly? SetupReadyLocal = null,
    int TeardownStartDayOffset = 0,
    TimeOnly? TeardownStartLocal = null,
    int DepartureDayOffset = 0,
    TimeOnly? DepartureLocal = null,
    string? LoadInNotes = null);

public sealed record UpdateVendorEntryRequest(
    string? VendorName = null,
    string? Category = null,
    string? OfferingName = null,
    string? DayOfContactName = null,
    string? DayOfContactPhone = null,
    string? DayOfContactEmail = null,
    string ContactVisibility = SheetContactVisibilities.AllParticipants,
    int ArrivalDayOffset = 0,
    TimeOnly? ArrivalLocal = null,
    int SetupReadyDayOffset = 0,
    TimeOnly? SetupReadyLocal = null,
    int TeardownStartDayOffset = 0,
    TimeOnly? TeardownStartLocal = null,
    int DepartureDayOffset = 0,
    TimeOnly? DepartureLocal = null,
    string? LoadInNotes = null);

public interface IEventSheetVendorService
{
    Task<EventSheetResult<EventSheetVendorEntrySummaryDto>> CreateManualVendorEntryAsync(
        Guid reservationId,
        CreateManualVendorEntryRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetVendorEntrySummaryDto>> UpdateVendorEntryAsync(
        Guid reservationId,
        Guid vendorEntryId,
        UpdateVendorEntryRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> DeleteManualVendorEntryAsync(
        Guid reservationId,
        Guid vendorEntryId,
        CancellationToken cancellationToken = default);
}
