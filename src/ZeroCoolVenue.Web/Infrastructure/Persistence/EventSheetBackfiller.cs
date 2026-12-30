using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public static class EventSheetBackfiller
{
    public static readonly IReadOnlySet<string> ConfirmedReservationStatuses = new HashSet<string>(StringComparer.Ordinal)
    {
        ReservationStatuses.DateHeld,
        ReservationStatuses.Contracted,
        ReservationStatuses.Completed
    };

    public static readonly IReadOnlySet<string> ActiveVendorLegStatuses = new HashSet<string>(StringComparer.Ordinal)
    {
        VendorLegStatuses.Confirmed,
        VendorLegStatuses.PendingVendorConfirmation
    };

    public static async Task<EventSheetBackfillResult> BackfillConfirmedReservationsAsync(
        AppDbContext dbContext,
        TimeProvider timeProvider,
        EventSheetPolicyOptions? policyOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var options = policyOptions ?? new EventSheetPolicyOptions();
        var nowUtc = timeProvider.GetUtcNow();

        var confirmedReservations = await dbContext.EventReservations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(r => r.Tenant)
            .Include(r => r.Lead)
            .Where(r => r.Status == ReservationStatuses.DateHeld
                        || r.Status == ReservationStatuses.Contracted
                        || r.Status == ReservationStatuses.Completed)
            .OrderBy(r => r.EventDate)
            .ToListAsync(cancellationToken);

        if (confirmedReservations.Count == 0)
        {
            return new EventSheetBackfillResult(0, 0, 0, 0);
        }

        var reservationIds = confirmedReservations.Select(r => r.Id).ToList();

        var existingReservationIds = (await dbContext.EventSheets
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => reservationIds.Contains(s.ReservationId))
            .Select(s => s.ReservationId)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var missingReservations = confirmedReservations
            .Where(r => !existingReservationIds.Contains(r.Id))
            .ToList();

        if (missingReservations.Count == 0)
        {
            return new EventSheetBackfillResult(
                ReservationsInspected: confirmedReservations.Count,
                SheetsCreated: 0,
                VendorEntriesCreated: 0,
                SheetsAlreadyExisted: existingReservationIds.Count);
        }

        var missingReservationIds = missingReservations.Select(r => r.Id).ToList();
        var activeLegs = await dbContext.ReservationVendorLegs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(l => l.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .Include(l => l.AssignedRosterPerson)
            .Where(l => missingReservationIds.Contains(l.ReservationId)
                        && (l.LegStatus == VendorLegStatuses.Confirmed
                            || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation))
            .ToListAsync(cancellationToken);

        var legsByReservation = activeLegs
            .GroupBy(l => l.ReservationId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var sheetsCreated = 0;
        var vendorEntriesCreated = 0;

        foreach (var reservation in missingReservations)
        {
            var tenant = reservation.Tenant;
            var timeZoneId = string.IsNullOrWhiteSpace(tenant?.TimeZoneId)
                ? "America/Chicago"
                : tenant.TimeZoneId.Trim();

            var (rentalStart, rentalEnd) = ResolveInitialRentalWindow(reservation.EventDurationHours, options);

            var sheet = new EventSheet
            {
                Id = Guid.NewGuid(),
                TenantId = reservation.TenantId,
                ReservationId = reservation.Id,
                State = EventSheetStates.Draft,
                EventDate = reservation.EventDate,
                RentalStartLocal = rentalStart,
                RentalEndLocal = rentalEnd,
                VenueTimeZoneId = timeZoneId,
                PackageNameSnapshot = string.IsNullOrWhiteSpace(reservation.PackageName)
                    ? "Custom Event"
                    : reservation.PackageName.Trim(),
                BookedGuestCount = reservation.GuestCount,
                FinalGuestCount = reservation.GuestCount,
                AdditionalDiagramsJson = "[]",
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };

            dbContext.EventSheets.Add(sheet);
            sheetsCreated++;

            SeedInitialContacts(dbContext, sheet, tenant, reservation.Lead, nowUtc);

            if (legsByReservation.TryGetValue(reservation.Id, out var legs))
            {
                foreach (var leg in legs)
                {
                    dbContext.EventSheetVendorEntries.Add(BuildVendorEntryFromLeg(sheet, leg, nowUtc));
                    vendorEntriesCreated++;
                }
            }

            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorRole = EventSheetActorRoles.System,
                ActorDisplayName = "System",
                ChangeType = EventSheetChangeTypes.SheetCreated,
                EntityType = nameof(EventSheet),
                EntityId = sheet.Id,
                Summary = $"Event sheet created via backfill for {sheet.EventDate:yyyy-MM-dd}.",
                TargetVisibility = TimelineVisibilities.Shared,
                CreatedAtUtc = nowUtc
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return new EventSheetBackfillResult(
            ReservationsInspected: confirmedReservations.Count,
            SheetsCreated: sheetsCreated,
            VendorEntriesCreated: vendorEntriesCreated,
            SheetsAlreadyExisted: existingReservationIds.Count);
    }

    internal static (TimeOnly Start, TimeOnly End) ResolveInitialRentalWindow(
        decimal? eventDurationHours,
        EventSheetPolicyOptions options)
    {
        var defaultStart = options.ResolveDefaultRentalStart();
        var defaultEnd = options.ResolveDefaultRentalEnd();

        if (eventDurationHours is > 0m)
        {
            var startMinutes = (int)Math.Round(defaultStart.ToTimeSpan().TotalMinutes);
            var durationMinutes = (int)Math.Round((double)eventDurationHours.Value * 60d);
            var endMinutes = Math.Clamp(startMinutes + Math.Max(30, durationMinutes), startMinutes + 30, 23 * 60 + 59);
            return (defaultStart, TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(endMinutes)));
        }

        return defaultEnd > defaultStart
            ? (defaultStart, defaultEnd)
            : (defaultStart, new TimeOnly(22, 0));
    }

    internal static EventSheetVendorEntry BuildVendorEntryFromLeg(
        EventSheet sheet,
        ReservationVendorLeg leg,
        DateTimeOffset nowUtc)
    {
        var account = leg.VenueVendor?.VendorAccount;
        var contactName = !string.IsNullOrWhiteSpace(leg.AssignedRosterPerson?.FullName)
            ? leg.AssignedRosterPerson.FullName.Trim()
            : account?.ContactName;

        return new EventSheetVendorEntry
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ReservationVendorLegId = leg.Id,
            VendorNameSnapshot = leg.VendorNameSnapshot,
            CategorySnapshot = leg.CategorySnapshot,
            OfferingNameSnapshot = leg.OfferingNameSnapshot,
            LegStatusSnapshot = leg.LegStatus,
            IsDeparted = !ActiveVendorLegStatuses.Contains(leg.LegStatus),
            DayOfContactName = NormalizeOptional(contactName, 150),
            DayOfContactPhone = NormalizeOptional(account?.Phone, 40),
            DayOfContactEmail = NormalizeOptional(account?.Email, 254),
            ContactVisibility = SheetContactVisibilities.AllParticipants,
            LoadInNotes = NormalizeOptional(leg.VenueVendor?.LoadInNotes, 2000),
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };
    }

    internal static void SeedInitialContacts(
        AppDbContext dbContext,
        EventSheet sheet,
        Tenant? tenant,
        Lead? lead,
        DateTimeOffset nowUtc)
    {
        var sortOrder = 0;

        if (tenant is not null
            && (!string.IsNullOrWhiteSpace(tenant.ContactPhone) || !string.IsNullOrWhiteSpace(tenant.ContactEmail)))
        {
            dbContext.EventSheetContacts.Add(new EventSheetContact
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                OwnerType = TimelineOwnerTypes.Venue,
                RoleLabel = "Venue Day-of Contact",
                Name = string.IsNullOrWhiteSpace(tenant.Name) ? "Venue" : tenant.Name.Trim(),
                Phone = NormalizeOptional(tenant.ContactPhone, 40),
                Email = NormalizeOptional(tenant.ContactEmail, 254),
                Visibility = SheetContactVisibilities.Shareable,
                SortOrder = sortOrder++,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            });
        }

        if (lead is not null && !string.IsNullOrWhiteSpace(lead.FullName))
        {
            dbContext.EventSheetContacts.Add(new EventSheetContact
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                OwnerType = TimelineOwnerTypes.Couple,
                RoleLabel = "Couple / Event Host",
                Name = NormalizeOptional(lead.FullName, 150) ?? "Event Host",
                Phone = NormalizeOptional(lead.Phone, 40),
                Email = NormalizeOptional(lead.Email, 254),
                Visibility = SheetContactVisibilities.VenueAndCouple,
                SortOrder = sortOrder,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            });
        }
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
