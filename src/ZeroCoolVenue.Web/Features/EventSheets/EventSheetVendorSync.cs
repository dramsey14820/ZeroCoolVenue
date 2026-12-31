using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.EventSheets;

internal static class EventSheetVendorSync
{
    private const int DefaultGeneratedDurationMinutes = 60;
    private const int MinDurationMinutes = 5;
    private const int MaxDurationMinutes = 1440;

    public static async Task SyncGeneratedTimelineItemsAsync(
        AppDbContext dbContext,
        EventSheet sheet,
        EventSheetVendorEntry entry,
        Guid? actorUserId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(entry);

        var existingGenerated = (await dbContext.EventSheetTimelineItems
            .Where(i => i.EventSheetId == sheet.Id
                        && i.LinkedVendorEntryId == entry.Id
                        && i.Source == TimelineItemSources.VendorTimeGenerated
                        && !i.IsDeleted)
            .ToListAsync(cancellationToken))
            .OrderBy(i => i.CreatedAtUtc)
            .ToList();

        SyncSingleRole(
            dbContext,
            sheet,
            entry,
            existingGenerated,
            role: LinkedVendorTimeRoles.LoadIn,
            category: TimelineCategories.LoadIn,
            title: $"{entry.VendorNameSnapshot} — Load-in & Setup",
            startDayOffset: entry.ArrivalDayOffset,
            startLocal: entry.ArrivalLocal,
            endDayOffset: entry.SetupReadyDayOffset,
            endLocal: entry.SetupReadyLocal,
            actorUserId: actorUserId,
            nowUtc: nowUtc);

        SyncSingleRole(
            dbContext,
            sheet,
            entry,
            existingGenerated,
            role: LinkedVendorTimeRoles.Teardown,
            category: TimelineCategories.Teardown,
            title: $"{entry.VendorNameSnapshot} — Teardown & Departure",
            startDayOffset: entry.TeardownStartDayOffset,
            startLocal: entry.TeardownStartLocal,
            endDayOffset: entry.DepartureDayOffset,
            endLocal: entry.DepartureLocal,
            actorUserId: actorUserId,
            nowUtc: nowUtc);
    }

    public static async Task SoftDeleteAllGeneratedItemsForVendorAsync(
        AppDbContext dbContext,
        Guid eventSheetId,
        Guid vendorEntryId,
        Guid? actorUserId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var items = await dbContext.EventSheetTimelineItems
            .Where(i => i.EventSheetId == eventSheetId
                        && i.LinkedVendorEntryId == vendorEntryId
                        && i.Source == TimelineItemSources.VendorTimeGenerated
                        && !i.IsDeleted)
            .ToListAsync(cancellationToken);

        foreach (var item in items)
        {
            item.IsDeleted = true;
            item.DeletedAtUtc = nowUtc;
            item.DeletedByUserId = actorUserId;
            item.UpdatedAtUtc = nowUtc;
        }
    }

    public static async Task SyncReverseFromTimelineItemUpdateAsync(
        AppDbContext dbContext,
        EventSheetTimelineItem item,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(item);

        if (!item.LinkedVendorEntryId.HasValue
            || !string.Equals(item.Source, TimelineItemSources.VendorTimeGenerated, StringComparison.Ordinal))
        {
            return;
        }

        var entry = await dbContext.EventSheetVendorEntries
            .FirstOrDefaultAsync(
                v => v.Id == item.LinkedVendorEntryId.Value && v.EventSheetId == item.EventSheetId,
                cancellationToken);

        if (entry is null)
        {
            return;
        }

        var (endDayOffset, endTime) = ComputeEndTime(item.DayOffset, item.StartTimeLocal, item.DurationMinutes);

        if (string.Equals(item.LinkedVendorTimeRole, LinkedVendorTimeRoles.LoadIn, StringComparison.Ordinal))
        {
            entry.ArrivalDayOffset = item.DayOffset;
            entry.ArrivalLocal = item.StartTimeLocal;
            entry.SetupReadyDayOffset = endDayOffset;
            entry.SetupReadyLocal = endTime;
            entry.UpdatedAtUtc = nowUtc;
        }
        else if (string.Equals(item.LinkedVendorTimeRole, LinkedVendorTimeRoles.Teardown, StringComparison.Ordinal))
        {
            entry.TeardownStartDayOffset = item.DayOffset;
            entry.TeardownStartLocal = item.StartTimeLocal;
            entry.DepartureDayOffset = endDayOffset;
            entry.DepartureLocal = endTime;
            entry.UpdatedAtUtc = nowUtc;
        }
    }

    public static async Task SyncReverseFromTimelineItemDeleteAsync(
        AppDbContext dbContext,
        EventSheetTimelineItem item,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(item);

        if (!item.LinkedVendorEntryId.HasValue
            || !string.Equals(item.Source, TimelineItemSources.VendorTimeGenerated, StringComparison.Ordinal))
        {
            return;
        }

        var entry = await dbContext.EventSheetVendorEntries
            .FirstOrDefaultAsync(
                v => v.Id == item.LinkedVendorEntryId.Value && v.EventSheetId == item.EventSheetId,
                cancellationToken);

        if (entry is null)
        {
            return;
        }

        if (string.Equals(item.LinkedVendorTimeRole, LinkedVendorTimeRoles.LoadIn, StringComparison.Ordinal))
        {
            entry.ArrivalLocal = null;
            entry.SetupReadyLocal = null;
            entry.UpdatedAtUtc = nowUtc;
        }
        else if (string.Equals(item.LinkedVendorTimeRole, LinkedVendorTimeRoles.Teardown, StringComparison.Ordinal))
        {
            entry.TeardownStartLocal = null;
            entry.DepartureLocal = null;
            entry.UpdatedAtUtc = nowUtc;
        }
    }

    public static async Task SyncMarketplaceLegStateAsync(
        AppDbContext dbContext,
        ReservationVendorLeg leg,
        DateTimeOffset nowUtc,
        Guid? actorUserId,
        string actorRole,
        string actorDisplayName,
        string? statusOverride = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(leg);

        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == leg.ReservationId, cancellationToken);

        if (sheet is null || string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return;
        }

        var effectiveStatus = string.IsNullOrWhiteSpace(statusOverride)
            ? leg.LegStatus
            : statusOverride.Trim();
        var isDeparted = !EventSheetBackfiller.ActiveVendorLegStatuses.Contains(effectiveStatus);

        var entry = await dbContext.EventSheetVendorEntries
            .FirstOrDefaultAsync(
                v => v.EventSheetId == sheet.Id && v.ReservationVendorLegId == leg.Id,
                cancellationToken);

        if (entry is null)
        {
            if (isDeparted)
            {
                return;
            }

            // Ensure VenueVendor/VendorAccount/AssignedRosterPerson are loaded for initial contact/notes snapshot
            var hydratedLeg = leg.VenueVendor is not null
                ? leg
                : await dbContext.ReservationVendorLegs
                    .AsNoTracking()
                    .Include(l => l.VenueVendor)
                    .ThenInclude(v => v!.VendorAccount)
                    .Include(l => l.AssignedRosterPerson)
                    .FirstOrDefaultAsync(l => l.Id == leg.Id, cancellationToken) ?? leg;

            entry = EventSheetBackfiller.BuildVendorEntryFromLeg(sheet, hydratedLeg, nowUtc);
            entry.LegStatusSnapshot = effectiveStatus;
            entry.IsDeparted = false;
            dbContext.EventSheetVendorEntries.Add(entry);
            sheet.UpdatedAtUtc = nowUtc;

            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorUserId = actorUserId,
                ActorRole = actorRole,
                ActorDisplayName = actorDisplayName,
                ChangeType = EventSheetChangeTypes.VendorEntryUpdated,
                EntityType = nameof(EventSheetVendorEntry),
                EntityId = entry.Id,
                Summary = $"Added marketplace vendor '{entry.VendorNameSnapshot}' ({effectiveStatus}).",
                NewValue = effectiveStatus,
                TargetVisibility = TimelineVisibilities.Shared,
                AffectedVendorEntryId = entry.Id,
                CreatedAtUtc = nowUtc
            });

            return;
        }

        var previousStatus = entry.LegStatusSnapshot;
        var previousDeparted = entry.IsDeparted;

        entry.LegStatusSnapshot = effectiveStatus;
        entry.IsDeparted = isDeparted;
        entry.UpdatedAtUtc = nowUtc;

        if (!isDeparted
            && string.IsNullOrWhiteSpace(entry.DayOfContactName)
            && !string.IsNullOrWhiteSpace(leg.AssignedRosterPerson?.FullName))
        {
            entry.DayOfContactName = leg.AssignedRosterPerson.FullName.Trim();
        }

        if (isDeparted)
        {
            await SoftDeleteAllGeneratedItemsForVendorAsync(
                dbContext,
                sheet.Id,
                entry.Id,
                actorUserId,
                nowUtc,
                cancellationToken);
        }

        if (previousDeparted != isDeparted)
        {
            var activeAcks = await dbContext.EventSheetWarningAcks
                .Where(a => a.EventSheetId == sheet.Id && a.IsActive)
                .ToListAsync(cancellationToken);

            foreach (var ack in activeAcks)
            {
                ack.IsActive = false;
            }
        }

        if (!string.Equals(previousStatus, effectiveStatus, StringComparison.Ordinal) || previousDeparted != isDeparted)
        {
            sheet.UpdatedAtUtc = nowUtc;
            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorUserId = actorUserId,
                ActorRole = actorRole,
                ActorDisplayName = actorDisplayName,
                ChangeType = EventSheetChangeTypes.VendorEntryUpdated,
                EntityType = nameof(EventSheetVendorEntry),
                EntityId = entry.Id,
                Summary = isDeparted
                    ? $"Marketplace vendor '{entry.VendorNameSnapshot}' marked departed ({effectiveStatus})."
                    : $"Marketplace vendor '{entry.VendorNameSnapshot}' status updated to {effectiveStatus}.",
                OldValue = previousStatus,
                NewValue = effectiveStatus,
                TargetVisibility = TimelineVisibilities.Shared,
                AffectedVendorEntryId = entry.Id,
                CreatedAtUtc = nowUtc
            });
        }
    }

    private static void SyncSingleRole(
        AppDbContext dbContext,
        EventSheet sheet,
        EventSheetVendorEntry entry,
        List<EventSheetTimelineItem> existingGenerated,
        string role,
        string category,
        string title,
        int startDayOffset,
        TimeOnly? startLocal,
        int endDayOffset,
        TimeOnly? endLocal,
        Guid? actorUserId,
        DateTimeOffset nowUtc)
    {
        var matches = existingGenerated
            .Where(i => string.Equals(i.LinkedVendorTimeRole, role, StringComparison.Ordinal))
            .ToList();

        if (entry.IsDeparted || !startLocal.HasValue)
        {
            foreach (var item in matches)
            {
                item.IsDeleted = true;
                item.DeletedAtUtc = nowUtc;
                item.DeletedByUserId = actorUserId;
                item.UpdatedAtUtc = nowUtc;
            }

            return;
        }

        var durationMinutes = ComputeDurationMinutes(startDayOffset, startLocal.Value, endDayOffset, endLocal);

        if (matches.Count > 0)
        {
            var primary = matches[0];
            primary.DayOffset = startDayOffset;
            primary.StartTimeLocal = startLocal.Value;
            primary.DurationMinutes = durationMinutes;
            primary.Title = title;
            primary.Category = category;
            primary.OwnerType = TimelineOwnerTypes.Vendor;
            primary.OwnerVendorEntryId = entry.Id;
            primary.OwnerLabel = entry.VendorNameSnapshot;
            primary.Visibility = TimelineVisibilities.Shared;
            primary.IsExclusive = false;
            primary.UpdatedAtUtc = nowUtc;

            // Soft-delete any accidental duplicates so there is strictly 1 active item per (vendor, role)
            for (var i = 1; i < matches.Count; i++)
            {
                matches[i].IsDeleted = true;
                matches[i].DeletedAtUtc = nowUtc;
                matches[i].DeletedByUserId = actorUserId;
                matches[i].UpdatedAtUtc = nowUtc;
            }
        }
        else
        {
            dbContext.EventSheetTimelineItems.Add(new EventSheetTimelineItem
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                DayOffset = startDayOffset,
                StartTimeLocal = startLocal.Value,
                DurationMinutes = durationMinutes,
                Title = title,
                Category = category,
                OwnerType = TimelineOwnerTypes.Vendor,
                OwnerVendorEntryId = entry.Id,
                OwnerLabel = entry.VendorNameSnapshot,
                Visibility = TimelineVisibilities.Shared,
                IsExclusive = false,
                SortOrder = 0,
                Source = TimelineItemSources.VendorTimeGenerated,
                LinkedVendorEntryId = entry.Id,
                LinkedVendorTimeRole = role,
                CreatedByUserId = actorUserId,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            });
        }
    }

    private static int ComputeDurationMinutes(
        int startDayOffset,
        TimeOnly startLocal,
        int endDayOffset,
        TimeOnly? endLocal)
    {
        if (!endLocal.HasValue)
        {
            return DefaultGeneratedDurationMinutes;
        }

        var totalMinutes = ((endDayOffset - startDayOffset) * 1440)
            + (int)Math.Round((endLocal.Value.ToTimeSpan() - startLocal.ToTimeSpan()).TotalMinutes);

        if (totalMinutes < MinDurationMinutes)
        {
            return DefaultGeneratedDurationMinutes;
        }

        return Math.Min(totalMinutes, MaxDurationMinutes);
    }

    private static (int EndDayOffset, TimeOnly EndTime) ComputeEndTime(
        int startDayOffset,
        TimeOnly startLocal,
        int durationMinutes)
    {
        var startTotalMinutes = (int)Math.Round(startLocal.ToTimeSpan().TotalMinutes);
        var rawEndMinutes = startTotalMinutes + Math.Clamp(durationMinutes, MinDurationMinutes, MaxDurationMinutes);
        var dayOverflow = rawEndMinutes / 1440;
        var minuteOfDay = rawEndMinutes % 1440;
        return (startDayOffset + dayOverflow, TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minuteOfDay)));
    }
}
