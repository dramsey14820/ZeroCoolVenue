using System.Globalization;

namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public static class EventSheetStates
{
    public const string Draft = "Draft";
    public const string Finalized = "Finalized";
    public const string Archived = "Archived";

    public static readonly IReadOnlyList<string> All = [Draft, Finalized, Archived];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class TimelineCategories
{
    public const string LoadIn = "LoadIn";
    public const string Setup = "Setup";
    public const string Ceremony = "Ceremony";
    public const string Reception = "Reception";
    public const string MealService = "MealService";
    public const string Entertainment = "Entertainment";
    public const string Teardown = "Teardown";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All =
    [
        LoadIn,
        Setup,
        Ceremony,
        Reception,
        MealService,
        Entertainment,
        Teardown,
        Other
    ];

    public static readonly IReadOnlySet<string> DefaultExclusiveCategories = new HashSet<string>(StringComparer.Ordinal)
    {
        Ceremony,
        Reception
    };

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);

    public static bool IsDefaultExclusive(string? category) =>
        !string.IsNullOrWhiteSpace(category) && DefaultExclusiveCategories.Contains(category.Trim());
}

public static class TimelineOwnerTypes
{
    public const string Venue = "Venue";
    public const string Couple = "Couple";
    public const string Vendor = "Vendor";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All = [Venue, Couple, Vendor, Other];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class TimelineVisibilities
{
    public const string Shared = "Shared";
    public const string VenueOnly = "VenueOnly";

    public static readonly IReadOnlyList<string> All = [Shared, VenueOnly];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class TimelineItemSources
{
    public const string Manual = "Manual";
    public const string Template = "Template";
    public const string VendorTimeGenerated = "VendorTimeGenerated";

    public static readonly IReadOnlyList<string> All = [Manual, Template, VendorTimeGenerated];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class LinkedVendorTimeRoles
{
    public const string LoadIn = "LoadIn";
    public const string Teardown = "Teardown";

    public static readonly IReadOnlyList<string> All = [LoadIn, Teardown];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class SheetContactVisibilities
{
    public const string VenueOnly = "VenueOnly";
    public const string VenueAndCouple = "VenueAndCouple";
    public const string AllParticipants = "AllParticipants";
    public const string Shareable = "Shareable";

    public static readonly IReadOnlyList<string> All =
    [
        VenueOnly,
        VenueAndCouple,
        AllParticipants,
        Shareable
    ];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);

    public static bool IsVisibleToCouple(string? visibility) =>
        visibility?.Trim() is VenueAndCouple or AllParticipants or Shareable;

    public static bool IsVisibleToVendor(string? visibility) =>
        visibility?.Trim() is AllParticipants or Shareable;

    public static bool IsVisibleToShareLink(string? visibility) =>
        string.Equals(visibility?.Trim(), Shareable, StringComparison.Ordinal);
}

public static class SheetShareLinkScopes
{
    public const string ReadOnly = "ReadOnly";
    public const string CoupleEdit = "CoupleEdit";

    public static readonly IReadOnlyList<string> All = [ReadOnly, CoupleEdit];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class TemplateAnchorTypes
{
    public const string RentalStart = "RentalStart";
    public const string EventStart = "EventStart";
    public const string RentalEnd = "RentalEnd";

    public static readonly IReadOnlyList<string> All = [RentalStart, EventStart, RentalEnd];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class EventTemplateTypes
{
    public const string Wedding = "Wedding";
    public const string Quinceanera = "Quinceanera";
    public const string Corporate = "Corporate";
    public const string Party = "Party";
    public const string Blank = "Blank";
    public const string Custom = "Custom";

    public static readonly IReadOnlyList<string> All = [Wedding, Quinceanera, Corporate, Party, Blank, Custom];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class SheetNotificationModes
{
    public const string Default = "Default";
    public const string Immediate = "Immediate";
    public const string DigestOnly = "DigestOnly";
    public const string Muted = "Muted";

    public static readonly IReadOnlyList<string> All = [Default, Immediate, DigestOnly, Muted];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class EventSheetActorRoles
{
    public const string PlatformAdmin = "PlatformAdmin";
    public const string VenueOwner = "VenueOwner";
    public const string VenueManager = "VenueManager";
    public const string VenueReadOnly = "VenueReadOnly";
    public const string Couple = "Couple";
    public const string Vendor = "Vendor";
    public const string System = "System";
}

public static class EventSheetChangeTypes
{
    public const string SheetCreated = "SheetCreated";
    public const string BookingDateChanged = "BookingDateChanged";
    public const string BookingPackageChanged = "BookingPackageChanged";
    public const string FinalGuestCountChanged = "FinalGuestCountChanged";
    public const string RentalWindowChanged = "RentalWindowChanged";
    public const string SheetFinalized = "SheetFinalized";
    public const string SheetUnfinalized = "SheetUnfinalized";
    public const string SheetArchived = "SheetArchived";
    public const string TimelineItemAdded = "TimelineItemAdded";
    public const string TimelineItemUpdated = "TimelineItemUpdated";
    public const string TimelineItemDeleted = "TimelineItemDeleted";
    public const string VendorEntryUpdated = "VendorEntryUpdated";
    public const string LayoutUpdated = "LayoutUpdated";
    public const string ContactUpdated = "ContactUpdated";
    public const string TemplateApplied = "TemplateApplied";
    public const string WarningAcknowledged = "WarningAcknowledged";
    public const string CoupleEditLinkCreated = "CoupleEditLinkCreated";
    public const string CoupleEditLinkRevoked = "CoupleEditLinkRevoked";
    public const string ReadOnlyLinkCreated = "ReadOnlyLinkCreated";
    public const string ReadOnlyLinkRevoked = "ReadOnlyLinkRevoked";
}

/// <summary>
/// Configurable policy defaults for Day-of Event Sheets.
/// Bound from the "EventSheets" configuration section so product defaults can be adjusted without code rewrites.
/// </summary>
public sealed class EventSheetPolicyOptions
{
    public const string SectionName = "EventSheets";

    /// <summary>Policy default: venue-local fallback rental start when a booking has no explicit rental window.</summary>
    public string DefaultRentalStartLocal { get; set; } = "10:00";

    /// <summary>Policy default: venue-local fallback rental end when a booking has no explicit rental window.</summary>
    public string DefaultRentalEndLocal { get; set; } = "22:00";

    /// <summary>
    /// Policy default: 0 (off). Config seam to optionally freeze couple edits inside N hours before the event.
    /// Finalizing the sheet does NOT lock editing by default.
    /// </summary>
    public int CoupleEditFreezeHoursBeforeEvent { get; set; }

    /// <summary>Policy default: read-only share links expire 7 days after the event date.</summary>
    public int ReadOnlyLinkExpiryDaysAfterEvent { get; set; } = 7;

    /// <summary>Policy default: signed couple-edit links expire 30 days after the event date.</summary>
    public int CoupleEditLinkExpiryDaysAfterEvent { get; set; } = 30;

    /// <summary>Policy default: > 7 days out batches into at most twice-daily digests; <= 7 days batches daily.</summary>
    public int DigestFarThresholdDays { get; set; } = 7;

    /// <summary>Policy default: inside 48 hours, on event day, or when Finalized, notifications send immediately.</summary>
    public int ImmediateThresholdHours { get; set; } = 48;

    /// <summary>Policy default: morning digest hour in venue-local time (09:00).</summary>
    public int DigestMorningHourLocal { get; set; } = 9;

    /// <summary>Policy default: evening digest hour in venue-local time (18:00).</summary>
    public int DigestEveningHourLocal { get; set; } = 18;

    /// <summary>Policy default: quiet hours begin at 22:00 venue-local time.</summary>
    public string QuietHoursStartLocal { get; set; } = "22:00";

    /// <summary>Policy default: quiet hours end at 07:00 venue-local time.</summary>
    public string QuietHoursEndLocal { get; set; } = "07:00";

    /// <summary>Policy default: venue print includes venue-only items when toggle is on (default on for venue).</summary>
    public bool IncludeVenueOnlyItemsDefaultForVenue { get; set; } = true;

    /// <summary>Policy default: unacknowledged warnings print in a small check box for venue prints only.</summary>
    public bool ShowUnacknowledgedWarningsOnVenuePrint { get; set; } = true;

    /// <summary>Policy default: up to 3 supplemental layout images in addition to the 1 primary diagram.</summary>
    public int MaxAdditionalDiagrams { get; set; } = 3;

    /// <summary>Policy default: active vendor categories that trigger a non-blocking warning when arrival time is missing.</summary>
    public IReadOnlyList<string> RequiredArrivalVendorCategories { get; set; } =
    [
        "Catering",
        "Bartending",
        "Security",
        "Decorating",
        "Rentals"
    ];

    public TimeOnly ResolveDefaultRentalStart() =>
        ParseTimeOrFallback(DefaultRentalStartLocal, new TimeOnly(10, 0));

    public TimeOnly ResolveDefaultRentalEnd() =>
        ParseTimeOrFallback(DefaultRentalEndLocal, new TimeOnly(22, 0));

    public TimeOnly ResolveQuietHoursStart() =>
        ParseTimeOrFallback(QuietHoursStartLocal, new TimeOnly(22, 0));

    public TimeOnly ResolveQuietHoursEnd() =>
        ParseTimeOrFallback(QuietHoursEndLocal, new TimeOnly(7, 0));

    public static TimeOnly ParseTimeOrFallback(string? value, TimeOnly fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        return TimeOnly.TryParseExact(value.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;
    }
}
