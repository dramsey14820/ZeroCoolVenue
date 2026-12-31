using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public static class EventSheetConflictEvaluator
{
    private static readonly HashSet<string> PrimaryEventStartCategories = new(StringComparer.Ordinal)
    {
        TimelineCategories.Ceremony,
        TimelineCategories.Reception
    };

    private static readonly HashSet<string> SupportCategories = new(StringComparer.Ordinal)
    {
        TimelineCategories.LoadIn,
        TimelineCategories.Setup,
        TimelineCategories.Teardown
    };

    private static readonly HashSet<string> EventBodyCategories = new(StringComparer.Ordinal)
    {
        TimelineCategories.Ceremony,
        TimelineCategories.Reception,
        TimelineCategories.MealService,
        TimelineCategories.Entertainment
    };

    private static readonly HashSet<string> MealVendorCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        VendorCategories.Catering,
        VendorCategories.Bartending
    };

    public static IReadOnlyList<EventSheetConflictWarningDto> Evaluate(
        EventSheet sheet,
        EventSheetPolicyOptions? policyOptions = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var options = policyOptions ?? new EventSheetPolicyOptions();
        var requiredCategories = new HashSet<string>(
            options.RequiredArrivalVendorCategories ?? [],
            StringComparer.OrdinalIgnoreCase);

        var activeItems = sheet.TimelineItems
            .Where(i => !i.IsDeleted)
            .OrderBy(i => i.DayOffset)
            .ThenBy(i => i.StartTimeLocal)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.Id)
            .ToList();

        var activeVendors = sheet.VendorEntries
            .Where(v => !v.IsDeparted)
            .OrderBy(v => v.CategorySnapshot, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.VendorNameSnapshot, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.Id)
            .ToList();

        var ackLookup = sheet.WarningAcks
            .Where(a => a.IsActive)
            .GroupBy(a => (a.WarningCode, a.WarningFingerprint))
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(a => a.AcknowledgedAtUtc).First());

        var rentalStartMin = ToMinutes(0, sheet.RentalStartLocal);
        var rentalEndMin = ToMinutes(0, sheet.RentalEndLocal);
        var eventDateKey = sheet.EventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var eventStartAnchor = activeItems
            .Where(i => PrimaryEventStartCategories.Contains(i.Category))
            .OrderBy(i => ToMinutes(i.DayOffset, i.StartTimeLocal))
            .ThenBy(i => i.Id)
            .FirstOrDefault()
            ?? activeItems
                .Where(i => !SupportCategories.Contains(i.Category))
                .OrderBy(i => ToMinutes(i.DayOffset, i.StartTimeLocal))
                .ThenBy(i => i.Id)
                .FirstOrDefault();

        var eventEndAnchor = activeItems
            .Where(i => EventBodyCategories.Contains(i.Category))
            .OrderByDescending(i => ToMinutes(i.DayOffset, i.StartTimeLocal) + i.DurationMinutes)
            .ThenBy(i => i.Id)
            .FirstOrDefault();

        var earliestMealItem = activeItems
            .Where(i => string.Equals(i.Category, TimelineCategories.MealService, StringComparison.Ordinal))
            .OrderBy(i => ToMinutes(i.DayOffset, i.StartTimeLocal))
            .ThenBy(i => i.Id)
            .FirstOrDefault();

        var warnings = new List<EventSheetConflictWarningDto>();

        // 1. Chairs < Final guest count
        if (sheet.ChairsCount.HasValue
            && sheet.FinalGuestCount.HasValue
            && sheet.ChairsCount.Value < sheet.FinalGuestCount.Value)
        {
            var fingerprint = ComputeFingerprint(
                EventSheetWarningCodes.ChairsBelowFinalGuestCount,
                sheet.Id.ToString("N"),
                sheet.ChairsCount.Value.ToString(CultureInfo.InvariantCulture),
                sheet.FinalGuestCount.Value.ToString(CultureInfo.InvariantCulture),
                eventDateKey);

            warnings.Add(BuildWarning(
                EventSheetWarningCodes.ChairsBelowFinalGuestCount,
                fingerprint,
                $"Chairs count ({sheet.ChairsCount.Value}) is below the final guest count ({sheet.FinalGuestCount.Value}).",
                relatedItemId: null,
                relatedVendorEntryId: null,
                ackLookup));
        }

        // 2. Vendor timing & missing arrival rules
        foreach (var vendor in activeVendors)
        {
            if (!vendor.ArrivalLocal.HasValue)
            {
                if (requiredCategories.Contains(vendor.CategorySnapshot))
                {
                    var fingerprint = ComputeFingerprint(
                        EventSheetWarningCodes.RequiredVendorMissingArrivalTime,
                        vendor.Id.ToString("N"),
                        vendor.CategorySnapshot,
                        eventDateKey);

                    warnings.Add(BuildWarning(
                        EventSheetWarningCodes.RequiredVendorMissingArrivalTime,
                        fingerprint,
                        $"{vendor.VendorNameSnapshot} ({vendor.CategorySnapshot}) is missing an arrival time.",
                        relatedItemId: null,
                        relatedVendorEntryId: vendor.Id,
                        ackLookup));
                }
            }
            else
            {
                var arrivalMin = ToMinutes(vendor.ArrivalDayOffset, vendor.ArrivalLocal.Value);

                if (arrivalMin < rentalStartMin)
                {
                    var fingerprint = ComputeFingerprint(
                        EventSheetWarningCodes.LoadInBeforeRentalOpens,
                        vendor.Id.ToString("N"),
                        arrivalMin.ToString(CultureInfo.InvariantCulture),
                        rentalStartMin.ToString(CultureInfo.InvariantCulture),
                        eventDateKey);

                    warnings.Add(BuildWarning(
                        EventSheetWarningCodes.LoadInBeforeRentalOpens,
                        fingerprint,
                        $"{vendor.VendorNameSnapshot} arrives at {FormatDayTime(vendor.ArrivalDayOffset, vendor.ArrivalLocal.Value)}, before the rental window opens at {sheet.RentalStartLocal:HH:mm}.",
                        relatedItemId: null,
                        relatedVendorEntryId: vendor.Id,
                        ackLookup));
                }

                if (eventStartAnchor is not null)
                {
                    var eventStartMin = ToMinutes(eventStartAnchor.DayOffset, eventStartAnchor.StartTimeLocal);
                    if (arrivalMin > eventStartMin)
                    {
                        var fingerprint = ComputeFingerprint(
                            EventSheetWarningCodes.VendorArrivalAfterEventStart,
                            vendor.Id.ToString("N"),
                            arrivalMin.ToString(CultureInfo.InvariantCulture),
                            eventStartAnchor.Id.ToString("N"),
                            eventStartMin.ToString(CultureInfo.InvariantCulture),
                            eventDateKey);

                        warnings.Add(BuildWarning(
                            EventSheetWarningCodes.VendorArrivalAfterEventStart,
                            fingerprint,
                            $"{vendor.VendorNameSnapshot} arrives at {FormatDayTime(vendor.ArrivalDayOffset, vendor.ArrivalLocal.Value)}, after {eventStartAnchor.Title} starts at {FormatDayTime(eventStartAnchor.DayOffset, eventStartAnchor.StartTimeLocal)}.",
                            relatedItemId: eventStartAnchor.Id,
                            relatedVendorEntryId: vendor.Id,
                            ackLookup));
                    }
                }
            }

            if (vendor.SetupReadyLocal.HasValue)
            {
                var setupReadyMin = ToMinutes(vendor.SetupReadyDayOffset, vendor.SetupReadyLocal.Value);
                var servedItem = activeItems
                    .Where(i => i.OwnerVendorEntryId == vendor.Id && !SupportCategories.Contains(i.Category))
                    .OrderBy(i => ToMinutes(i.DayOffset, i.StartTimeLocal))
                    .ThenBy(i => i.Id)
                    .FirstOrDefault();

                if (servedItem is null && MealVendorCategories.Contains(vendor.CategorySnapshot))
                {
                    servedItem = earliestMealItem;
                }

                if (servedItem is not null)
                {
                    var servedStartMin = ToMinutes(servedItem.DayOffset, servedItem.StartTimeLocal);
                    if (setupReadyMin > servedStartMin)
                    {
                        var fingerprint = ComputeFingerprint(
                            EventSheetWarningCodes.VendorSetupReadyAfterServedItem,
                            vendor.Id.ToString("N"),
                            setupReadyMin.ToString(CultureInfo.InvariantCulture),
                            servedItem.Id.ToString("N"),
                            servedStartMin.ToString(CultureInfo.InvariantCulture),
                            eventDateKey);

                        warnings.Add(BuildWarning(
                            EventSheetWarningCodes.VendorSetupReadyAfterServedItem,
                            fingerprint,
                            $"{vendor.VendorNameSnapshot} setup-ready ({FormatDayTime(vendor.SetupReadyDayOffset, vendor.SetupReadyLocal.Value)}) is after {servedItem.Title} starts at {FormatDayTime(servedItem.DayOffset, servedItem.StartTimeLocal)}.",
                            relatedItemId: servedItem.Id,
                            relatedVendorEntryId: vendor.Id,
                            ackLookup));
                    }
                }
            }

            if (vendor.TeardownStartLocal.HasValue && eventEndAnchor is not null)
            {
                var teardownStartMin = ToMinutes(vendor.TeardownStartDayOffset, vendor.TeardownStartLocal.Value);
                var eventEndMin = ToMinutes(eventEndAnchor.DayOffset, eventEndAnchor.StartTimeLocal) + eventEndAnchor.DurationMinutes;
                if (teardownStartMin < eventEndMin)
                {
                    var fingerprint = ComputeFingerprint(
                        EventSheetWarningCodes.TeardownBeforeEventEnd,
                        vendor.Id.ToString("N"),
                        teardownStartMin.ToString(CultureInfo.InvariantCulture),
                        eventEndAnchor.Id.ToString("N"),
                        eventEndMin.ToString(CultureInfo.InvariantCulture),
                        eventDateKey);

                    warnings.Add(BuildWarning(
                        EventSheetWarningCodes.TeardownBeforeEventEnd,
                        fingerprint,
                        $"{vendor.VendorNameSnapshot} teardown starts at {FormatDayTime(vendor.TeardownStartDayOffset, vendor.TeardownStartLocal.Value)}, before {eventEndAnchor.Title} ends at {FormatMinutes(eventEndMin)}.",
                        relatedItemId: eventEndAnchor.Id,
                        relatedVendorEntryId: vendor.Id,
                        ackLookup));
                }
            }

            if (vendor.DepartureLocal.HasValue || vendor.TeardownStartLocal.HasValue)
            {
                var teardownEndOffset = vendor.DepartureLocal.HasValue ? vendor.DepartureDayOffset : vendor.TeardownStartDayOffset;
                var teardownEndTime = vendor.DepartureLocal ?? vendor.TeardownStartLocal!.Value;
                var teardownEndMin = ToMinutes(teardownEndOffset, teardownEndTime);
                if (teardownEndMin > rentalEndMin)
                {
                    var fingerprint = ComputeFingerprint(
                        EventSheetWarningCodes.TeardownPastRentalWindow,
                        vendor.Id.ToString("N"),
                        teardownEndMin.ToString(CultureInfo.InvariantCulture),
                        rentalEndMin.ToString(CultureInfo.InvariantCulture),
                        eventDateKey);

                    warnings.Add(BuildWarning(
                        EventSheetWarningCodes.TeardownPastRentalWindow,
                        fingerprint,
                        $"{vendor.VendorNameSnapshot} teardown/departure ({FormatDayTime(teardownEndOffset, teardownEndTime)}) extends past the rental window end ({sheet.RentalEndLocal:HH:mm}).",
                        relatedItemId: null,
                        relatedVendorEntryId: vendor.Id,
                        ackLookup));
                }
            }
        }

        // 3. Manual/template teardown items before event end
        if (eventEndAnchor is not null)
        {
            var eventEndMin = ToMinutes(eventEndAnchor.DayOffset, eventEndAnchor.StartTimeLocal) + eventEndAnchor.DurationMinutes;
            foreach (var item in activeItems.Where(i =>
                         string.Equals(i.Category, TimelineCategories.Teardown, StringComparison.Ordinal)
                         && !string.Equals(i.Source, TimelineItemSources.VendorTimeGenerated, StringComparison.Ordinal)))
            {
                var itemStartMin = ToMinutes(item.DayOffset, item.StartTimeLocal);
                if (itemStartMin < eventEndMin)
                {
                    var fingerprint = ComputeFingerprint(
                        EventSheetWarningCodes.TeardownBeforeEventEnd,
                        item.Id.ToString("N"),
                        itemStartMin.ToString(CultureInfo.InvariantCulture),
                        eventEndAnchor.Id.ToString("N"),
                        eventEndMin.ToString(CultureInfo.InvariantCulture),
                        eventDateKey);

                    warnings.Add(BuildWarning(
                        EventSheetWarningCodes.TeardownBeforeEventEnd,
                        fingerprint,
                        $"'{item.Title}' starts at {FormatDayTime(item.DayOffset, item.StartTimeLocal)}, before {eventEndAnchor.Title} ends at {FormatMinutes(eventEndMin)}.",
                        relatedItemId: item.Id,
                        relatedVendorEntryId: null,
                        ackLookup));
                }
            }
        }

        // 4. Overlapping exclusive items in same location/space
        var exclusiveItems = activeItems
            .Where(i => i.IsExclusive)
            .OrderBy(i => i.Id)
            .ToList();

        for (var i = 0; i < exclusiveItems.Count; i++)
        {
            var a = exclusiveItems[i];
            var startA = ToMinutes(a.DayOffset, a.StartTimeLocal);
            var endA = startA + a.DurationMinutes;
            var locA = NormalizeLocation(a.Location);

            for (var j = i + 1; j < exclusiveItems.Count; j++)
            {
                var b = exclusiveItems[j];
                if (!string.Equals(locA, NormalizeLocation(b.Location), StringComparison.Ordinal))
                {
                    continue;
                }

                var startB = ToMinutes(b.DayOffset, b.StartTimeLocal);
                var endB = startB + b.DurationMinutes;
                if (startA < endB && startB < endA)
                {
                    var fingerprint = ComputeFingerprint(
                        EventSheetWarningCodes.OverlappingExclusiveItems,
                        a.Id.ToString("N"),
                        b.Id.ToString("N"),
                        startA.ToString(CultureInfo.InvariantCulture),
                        endA.ToString(CultureInfo.InvariantCulture),
                        startB.ToString(CultureInfo.InvariantCulture),
                        endB.ToString(CultureInfo.InvariantCulture),
                        locA,
                        eventDateKey);

                    var locationLabel = string.IsNullOrWhiteSpace(a.Location) ? "Main Venue" : a.Location.Trim();
                    warnings.Add(BuildWarning(
                        EventSheetWarningCodes.OverlappingExclusiveItems,
                        fingerprint,
                        $"Exclusive items '{a.Title}' ({FormatDayTime(a.DayOffset, a.StartTimeLocal)}) and '{b.Title}' ({FormatDayTime(b.DayOffset, b.StartTimeLocal)}) overlap in {locationLabel}.",
                        relatedItemId: a.Id,
                        relatedVendorEntryId: null,
                        ackLookup));
                }
            }
        }

        // 5. Non-vendor-generated timeline items outside the rental window
        foreach (var item in activeItems.Where(i =>
                     !string.Equals(i.Source, TimelineItemSources.VendorTimeGenerated, StringComparison.Ordinal)))
        {
            var itemStartMin = ToMinutes(item.DayOffset, item.StartTimeLocal);
            var itemEndMin = itemStartMin + item.DurationMinutes;
            if (itemStartMin < rentalStartMin || itemEndMin > rentalEndMin)
            {
                var fingerprint = ComputeFingerprint(
                    EventSheetWarningCodes.TimelineItemOutsideRentalWindow,
                    item.Id.ToString("N"),
                    itemStartMin.ToString(CultureInfo.InvariantCulture),
                    itemEndMin.ToString(CultureInfo.InvariantCulture),
                    rentalStartMin.ToString(CultureInfo.InvariantCulture),
                    rentalEndMin.ToString(CultureInfo.InvariantCulture),
                    eventDateKey);

                warnings.Add(BuildWarning(
                    EventSheetWarningCodes.TimelineItemOutsideRentalWindow,
                    fingerprint,
                    $"'{item.Title}' ({FormatDayTime(item.DayOffset, item.StartTimeLocal)}–{FormatMinutes(itemEndMin)}) falls outside the rental window ({sheet.RentalStartLocal:HH:mm}–{sheet.RentalEndLocal:HH:mm}).",
                    relatedItemId: item.Id,
                    relatedVendorEntryId: null,
                    ackLookup));
            }
        }

        return warnings;
    }

    private static EventSheetConflictWarningDto BuildWarning(
        string code,
        string fingerprint,
        string summary,
        Guid? relatedItemId,
        Guid? relatedVendorEntryId,
        Dictionary<(string WarningCode, string WarningFingerprint), EventSheetWarningAck> ackLookup)
    {
        if (ackLookup.TryGetValue((code, fingerprint), out var ack))
        {
            return new EventSheetConflictWarningDto(
                Code: code,
                Fingerprint: fingerprint,
                Severity: EventSheetWarningSeverities.Warning,
                Summary: summary,
                RelatedItemId: relatedItemId,
                RelatedVendorEntryId: relatedVendorEntryId,
                IsAcknowledged: true,
                AcknowledgedReason: ack.Reason,
                AcknowledgedByLabel: ack.AcknowledgedByLabel,
                AcknowledgedAtUtc: ack.AcknowledgedAtUtc);
        }

        return new EventSheetConflictWarningDto(
            Code: code,
            Fingerprint: fingerprint,
            Severity: EventSheetWarningSeverities.Warning,
            Summary: summary,
            RelatedItemId: relatedItemId,
            RelatedVendorEntryId: relatedVendorEntryId,
            IsAcknowledged: false,
            AcknowledgedReason: null,
            AcknowledgedByLabel: null,
            AcknowledgedAtUtc: null);
    }

    private static int ToMinutes(int dayOffset, TimeOnly time) =>
        (dayOffset * 1440) + (time.Hour * 60) + time.Minute;

    private static string NormalizeLocation(string? location) =>
        string.IsNullOrWhiteSpace(location)
            ? "__main__"
            : location.Trim().ToLowerInvariant();

    private static string FormatDayTime(int dayOffset, TimeOnly time) =>
        dayOffset == 0
            ? time.ToString("HH:mm", CultureInfo.InvariantCulture)
            : $"Day {(dayOffset > 0 ? "+" : string.Empty)}{dayOffset} {time.ToString("HH:mm", CultureInfo.InvariantCulture)}";

    private static string FormatMinutes(int totalMinutes)
    {
        var dayOffset = (int)Math.Floor(totalMinutes / 1440.0);
        var minuteOfDay = totalMinutes - (dayOffset * 1440);
        var time = new TimeOnly(minuteOfDay / 60, minuteOfDay % 60);
        return FormatDayTime(dayOffset, time);
    }

    private static string ComputeFingerprint(params string[] parts)
    {
        var canonical = string.Join("|", parts);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
