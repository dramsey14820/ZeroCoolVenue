namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public static class EventSheetWarningCodes
{
    public const string VendorArrivalAfterEventStart = "VENDOR_ARRIVAL_AFTER_EVENT_START";
    public const string VendorSetupReadyAfterServedItem = "VENDOR_SETUP_READY_AFTER_SERVED_ITEM";
    public const string TeardownBeforeEventEnd = "TEARDOWN_BEFORE_EVENT_END";
    public const string TeardownPastRentalWindow = "TEARDOWN_PAST_RENTAL_WINDOW";
    public const string LoadInBeforeRentalOpens = "LOAD_IN_BEFORE_RENTAL_OPENS";
    public const string OverlappingExclusiveItems = "OVERLAPPING_EXCLUSIVE_ITEMS";
    public const string TimelineItemOutsideRentalWindow = "TIMELINE_ITEM_OUTSIDE_RENTAL_WINDOW";
    public const string ChairsBelowFinalGuestCount = "CHAIRS_BELOW_FINAL_GUEST_COUNT";
    public const string RequiredVendorMissingArrivalTime = "REQUIRED_VENDOR_MISSING_ARRIVAL_TIME";

    public static readonly IReadOnlyList<string> All =
    [
        VendorArrivalAfterEventStart,
        VendorSetupReadyAfterServedItem,
        TeardownBeforeEventEnd,
        TeardownPastRentalWindow,
        LoadInBeforeRentalOpens,
        OverlappingExclusiveItems,
        TimelineItemOutsideRentalWindow,
        ChairsBelowFinalGuestCount,
        RequiredVendorMissingArrivalTime
    ];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class EventSheetWarningSeverities
{
    public const string Warning = "Warning";
    public const string Info = "Info";
}

public sealed record EventSheetConflictWarningDto(
    string Code,
    string Fingerprint,
    string Severity,
    string Summary,
    Guid? RelatedItemId,
    Guid? RelatedVendorEntryId,
    bool IsAcknowledged,
    string? AcknowledgedReason,
    string? AcknowledgedByLabel,
    DateTimeOffset? AcknowledgedAtUtc);

public sealed record AcknowledgeWarningRequest(
    string WarningCode,
    string WarningFingerprint,
    string Reason);

public interface IEventSheetConflictService
{
    Task<EventSheetResult<IReadOnlyList<EventSheetConflictWarningDto>>> GetWarningsAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetConflictWarningDto>> AcknowledgeWarningAsync(
        Guid reservationId,
        AcknowledgeWarningRequest request,
        CancellationToken cancellationToken = default);
}
