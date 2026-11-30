using System.Globalization;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Tours;

public interface ITourSlotEngine
{
    TourDaySlotsResponse GenerateDaySlots(
        DateOnly date,
        string timeZoneId,
        TenantBookingRules rules,
        DateTimeOffset utcNow,
        IReadOnlySet<DateTimeOffset> confirmedStartTimesUtc,
        IReadOnlyList<CalendarBusySlot>? externalBusySlots = null);

    bool IsValidSlotStart(
        DateTimeOffset candidateStartUtc,
        string timeZoneId,
        TenantBookingRules rules,
        DateTimeOffset utcNow,
        out DateTimeOffset slotEndUtc,
        out string? validationError);

    string FormatLocalTourLabel(DateTimeOffset startUtc, DateTimeOffset endUtc, string timeZoneId);
}

public sealed class TourSlotEngine : ITourSlotEngine
{
    public TourDaySlotsResponse GenerateDaySlots(
        DateOnly date,
        string timeZoneId,
        TenantBookingRules rules,
        DateTimeOffset utcNow,
        IReadOnlySet<DateTimeOffset> confirmedStartTimesUtc,
        IReadOnlyList<CalendarBusySlot>? externalBusySlots = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(confirmedStartTimesUtc);

        var tz = ResolveTimeZone(timeZoneId);
        var durationMinutes = Math.Clamp(rules.SlotDurationMinutes, 15, 240);
        var minLeadHours = Math.Max(0, rules.MinLeadHours);
        var dayOfWeek = (int)date.DayOfWeek;

        if (!rules.AllowedDaysOfWeek.Contains(dayOfWeek))
        {
            return new TourDaySlotsResponse(
                Date: date,
                TimeZoneId: tz.Id,
                SlotDurationMinutes: durationMinutes,
                MinLeadHours: minLeadHours,
                IsClosedDay: true,
                Slots: []);
        }

        var minAllowedStartUtc = utcNow.ToUniversalTime().AddHours(minLeadHours);
        var startMinutes = Math.Clamp(rules.StartHourLocal, 0, 23) * 60;
        var endMinutes = Math.Clamp(rules.EndHourLocal, 0, 23) * 60;

        if (endMinutes < startMinutes)
        {
            return new TourDaySlotsResponse(
                Date: date,
                TimeZoneId: tz.Id,
                SlotDurationMinutes: durationMinutes,
                MinLeadHours: minLeadHours,
                IsClosedDay: true,
                Slots: []);
        }

        var slots = new List<TourSlotResponse>();

        for (var minuteOfDay = startMinutes; minuteOfDay <= endMinutes; minuteOfDay += durationMinutes)
        {
            var localTime = new TimeOnly(minuteOfDay / 60, minuteOfDay % 60);
            var localDateTime = date.ToDateTime(localTime, DateTimeKind.Unspecified);

            if (tz.IsInvalidTime(localDateTime))
            {
                continue;
            }

            var offset = tz.GetUtcOffset(localDateTime);
            var localStart = new DateTimeOffset(localDateTime, offset);
            var startUtc = localStart.ToUniversalTime();
            var endUtc = startUtc.AddMinutes(durationMinutes);
            var localEnd = TimeZoneInfo.ConvertTime(endUtc, tz);

            string? unavailableReason = null;
            if (startUtc < minAllowedStartUtc)
            {
                unavailableReason = TourSlotUnavailableReasons.NoticeRequired;
            }
            else if (confirmedStartTimesUtc.Contains(startUtc))
            {
                unavailableReason = TourSlotUnavailableReasons.AlreadyBooked;
            }
            else if (externalBusySlots is { Count: > 0 }
                     && externalBusySlots.Any(b => startUtc < b.EndUtc && endUtc > b.StartUtc))
            {
                unavailableReason = TourSlotUnavailableReasons.ExternalCalendarBusy;
            }

            slots.Add(new TourSlotResponse(
                StartUtc: startUtc,
                EndUtc: endUtc,
                LocalStartLabel: localStart.ToString("h:mm tt", CultureInfo.InvariantCulture),
                LocalEndLabel: localEnd.ToString("h:mm tt", CultureInfo.InvariantCulture),
                IsAvailable: unavailableReason is null,
                UnavailableReason: unavailableReason));
        }

        return new TourDaySlotsResponse(
            Date: date,
            TimeZoneId: tz.Id,
            SlotDurationMinutes: durationMinutes,
            MinLeadHours: minLeadHours,
            IsClosedDay: false,
            Slots: slots);
    }

    public bool IsValidSlotStart(
        DateTimeOffset candidateStartUtc,
        string timeZoneId,
        TenantBookingRules rules,
        DateTimeOffset utcNow,
        out DateTimeOffset slotEndUtc,
        out string? validationError)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var normalizedStartUtc = candidateStartUtc.ToUniversalTime();
        var tz = ResolveTimeZone(timeZoneId);
        var durationMinutes = Math.Clamp(rules.SlotDurationMinutes, 15, 240);
        var minLeadHours = Math.Max(0, rules.MinLeadHours);

        var localStart = TimeZoneInfo.ConvertTime(normalizedStartUtc, tz);
        var localDate = DateOnly.FromDateTime(localStart.DateTime);

        if (!rules.AllowedDaysOfWeek.Contains((int)localDate.DayOfWeek))
        {
            slotEndUtc = default;
            validationError = "Private tours are not offered on the selected day of the week.";
            return false;
        }

        if (normalizedStartUtc < utcNow.ToUniversalTime().AddHours(minLeadHours))
        {
            slotEndUtc = default;
            validationError = $"Private tours require at least {minLeadHours} hours advance notice.";
            return false;
        }

        var daySlots = GenerateDaySlots(
            localDate,
            timeZoneId,
            rules,
            utcNow,
            new HashSet<DateTimeOffset>());

        var matched = daySlots.Slots.FirstOrDefault(s => s.StartUtc == normalizedStartUtc);
        if (matched is null)
        {
            slotEndUtc = default;
            validationError = "Selected time does not match a valid tour slot for this venue.";
            return false;
        }

        slotEndUtc = normalizedStartUtc.AddMinutes(durationMinutes);
        validationError = null;
        return true;
    }

    public string FormatLocalTourLabel(DateTimeOffset startUtc, DateTimeOffset endUtc, string timeZoneId)
    {
        var tz = ResolveTimeZone(timeZoneId);
        var localStart = TimeZoneInfo.ConvertTime(startUtc.ToUniversalTime(), tz);
        var localEnd = TimeZoneInfo.ConvertTime(endUtc.ToUniversalTime(), tz);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{localStart:dddd, MMMM d, yyyy} • {localStart:h:mm tt} – {localEnd:h:mm tt} ({tz.Id})");
    }

    internal static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }
}
