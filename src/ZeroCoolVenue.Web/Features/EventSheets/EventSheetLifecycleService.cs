using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed class EventSheetLifecycleService : IEventSheetLifecycleService
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly EventSheetPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;

    public EventSheetLifecycleService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IOptions<EventSheetPolicyOptions> policyOptions,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
    }

    public async Task<EventSheetResult<EventSheetSummaryDto>> EnsureSheetForReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status400BadRequest,
                "ReservationId is required.");
        }

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var reservation = await dbContext.EventReservations
            .AsNoTracking()
            .Include(r => r.Tenant)
            .Include(r => r.Lead)
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

        if (reservation is null)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status404NotFound,
                "Event reservation not found for this venue.");
        }

        var existing = await dbContext.EventSheets
            .AsNoTracking()
            .Include(s => s.VendorEntries)
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (existing is not null)
        {
            return EventSheetResult.Ok(MapSummary(existing, existing.VendorEntries.Count));
        }

        if (!EventSheetBackfiller.ConfirmedReservationStatuses.Contains(reservation.Status))
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status409Conflict,
                $"Event sheet can only be created for confirmed bookings (current status: {reservation.Status}).");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var tenant = reservation.Tenant;
        var timeZoneId = string.IsNullOrWhiteSpace(tenant?.TimeZoneId)
            ? "America/Chicago"
            : tenant.TimeZoneId.Trim();
        var (rentalStart, rentalEnd) = EventSheetBackfiller.ResolveInitialRentalWindow(
            reservation.EventDurationHours,
            _policyOptions);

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
        EventSheetBackfiller.SeedInitialContacts(dbContext, sheet, tenant, reservation.Lead, nowUtc);

        var activeLegs = await dbContext.ReservationVendorLegs
            .AsNoTracking()
            .Include(l => l.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .Include(l => l.AssignedRosterPerson)
            .Where(l => l.ReservationId == reservation.Id
                        && (l.LegStatus == VendorLegStatuses.Confirmed
                            || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation))
            .ToListAsync(cancellationToken);

        foreach (var leg in activeLegs)
        {
            dbContext.EventSheetVendorEntries.Add(
                EventSheetBackfiller.BuildVendorEntryFromLeg(sheet, leg, nowUtc));
        }

        var (actorUserId, actorRole, actorDisplayName) = ResolveActor();
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = actorUserId,
            ActorRole = actorRole,
            ActorDisplayName = actorDisplayName,
            ChangeType = EventSheetChangeTypes.SheetCreated,
            EntityType = nameof(EventSheet),
            EntityId = sheet.Id,
            Summary = $"Event sheet automatically created for booking on {sheet.EventDate:yyyy-MM-dd}.",
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return EventSheetResult.Ok(MapSummary(sheet, activeLegs.Count), StatusCodes.Status201Created);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            await using var retryDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var concurrent = await retryDb.EventSheets
                .AsNoTracking()
                .Include(s => s.VendorEntries)
                .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

            if (concurrent is not null)
            {
                return EventSheetResult.Ok(MapSummary(concurrent, concurrent.VendorEntries.Count));
            }

            throw;
        }
    }

    public async Task<EventSheetResult<EventSheetSummaryDto>> ArchiveSheetForReservationAsync(
        Guid reservationId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status400BadRequest,
                "ReservationId is required.");
        }

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var sheet = await dbContext.EventSheets
            .Include(s => s.VendorEntries)
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status404NotFound,
                "Event sheet not found for this reservation.");
        }

        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return EventSheetResult.Ok(MapSummary(sheet, sheet.VendorEntries.Count));
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var previousState = sheet.State;
        var cleanReason = string.IsNullOrWhiteSpace(reason)
            ? "Booking cancelled"
            : reason.Trim();
        if (cleanReason.Length > 300)
        {
            cleanReason = cleanReason[..300];
        }

        sheet.State = EventSheetStates.Archived;
        sheet.ArchivedAtUtc = nowUtc;
        sheet.ArchivedReason = cleanReason;
        sheet.UpdatedAtUtc = nowUtc;

        var (actorUserId, actorRole, actorDisplayName) = ResolveActor();
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = actorUserId,
            ActorRole = actorRole,
            ActorDisplayName = actorDisplayName,
            ChangeType = EventSheetChangeTypes.SheetArchived,
            EntityType = nameof(EventSheet),
            EntityId = sheet.Id,
            Summary = $"Event sheet archived: {cleanReason}.",
            OldValue = previousState,
            NewValue = EventSheetStates.Archived,
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapSummary(sheet, sheet.VendorEntries.Count));
    }

    public async Task<EventSheetResult<EventSheetSummaryDto>> SyncReservationDetailsToSheetAsync(
        Guid reservationId,
        DateOnly? previousEventDate = null,
        string? previousPackageName = null,
        int? previousGuestCount = null,
        string? changeSource = null,
        CancellationToken cancellationToken = default)
    {
        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status400BadRequest,
                "ReservationId is required.");
        }

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var reservation = await dbContext.EventReservations
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

        if (reservation is null)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status404NotFound,
                "Event reservation not found for this venue.");
        }

        var sheet = await dbContext.EventSheets
            .Include(s => s.VendorEntries)
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status404NotFound,
                "Event sheet not found for this reservation.");
        }

        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail<EventSheetSummaryDto>(
                StatusCodes.Status409Conflict,
                "Archived event sheets are read-only and cannot be modified.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var (actorUserId, actorRole, actorDisplayName) = ResolveActor();
        var sourceLabel = string.IsNullOrWhiteSpace(changeSource) ? "Booking update" : changeSource.Trim();
        var changed = false;

        var oldDate = previousEventDate ?? sheet.EventDate;
        if (sheet.EventDate != reservation.EventDate)
        {
            sheet.EventDate = reservation.EventDate;
            changed = true;

            var activeAcks = await dbContext.EventSheetWarningAcks
                .Where(a => a.EventSheetId == sheet.Id && a.IsActive)
                .ToListAsync(cancellationToken);

            foreach (var ack in activeAcks)
            {
                ack.IsActive = false;
            }

            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorUserId = actorUserId,
                ActorRole = actorRole,
                ActorDisplayName = actorDisplayName,
                ChangeType = EventSheetChangeTypes.BookingDateChanged,
                EntityType = nameof(EventSheet),
                EntityId = sheet.Id,
                Summary = $"{sourceLabel}: event date changed from {oldDate:yyyy-MM-dd} to {reservation.EventDate:yyyy-MM-dd}.",
                OldValue = oldDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                NewValue = reservation.EventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                TargetVisibility = TimelineVisibilities.Shared,
                CreatedAtUtc = nowUtc
            });
        }

        var resolvedPackageName = string.IsNullOrWhiteSpace(reservation.PackageName)
            ? "Custom Event"
            : reservation.PackageName.Trim();
        var oldPackageName = previousPackageName ?? sheet.PackageNameSnapshot;
        if (!string.Equals(sheet.PackageNameSnapshot, resolvedPackageName, StringComparison.Ordinal))
        {
            sheet.PackageNameSnapshot = resolvedPackageName;
            changed = true;

            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorUserId = actorUserId,
                ActorRole = actorRole,
                ActorDisplayName = actorDisplayName,
                ChangeType = EventSheetChangeTypes.BookingPackageChanged,
                EntityType = nameof(EventSheet),
                EntityId = sheet.Id,
                Summary = $"{sourceLabel}: package changed from '{oldPackageName}' to '{resolvedPackageName}'.",
                OldValue = oldPackageName,
                NewValue = resolvedPackageName,
                TargetVisibility = TimelineVisibilities.Shared,
                CreatedAtUtc = nowUtc
            });
        }

        if (reservation.GuestCount.HasValue && sheet.FinalGuestCount != reservation.GuestCount)
        {
            var oldCount = previousGuestCount ?? sheet.FinalGuestCount;
            sheet.FinalGuestCount = reservation.GuestCount;
            sheet.FinalGuestCountUpdatedByUserId = actorUserId;
            sheet.FinalGuestCountUpdatedByLabel = actorDisplayName;
            sheet.FinalGuestCountUpdatedAtUtc = nowUtc;
            changed = true;

            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorUserId = actorUserId,
                ActorRole = actorRole,
                ActorDisplayName = actorDisplayName,
                ChangeType = EventSheetChangeTypes.FinalGuestCountChanged,
                EntityType = nameof(EventSheet),
                EntityId = sheet.Id,
                Summary = $"{sourceLabel}: guest count updated from {oldCount?.ToString(CultureInfo.InvariantCulture) ?? "unset"} to {reservation.GuestCount.Value.ToString(CultureInfo.InvariantCulture)}.",
                OldValue = oldCount?.ToString(CultureInfo.InvariantCulture),
                NewValue = reservation.GuestCount.Value.ToString(CultureInfo.InvariantCulture),
                TargetVisibility = TimelineVisibilities.Shared,
                CreatedAtUtc = nowUtc
            });
        }

        if (changed)
        {
            sheet.UpdatedAtUtc = nowUtc;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return EventSheetResult.Ok(MapSummary(sheet, sheet.VendorEntries.Count));
    }

    public async Task<EventSheetBackfillResult> BackfillConfirmedReservationsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await EventSheetBackfiller.BackfillConfirmedReservationsAsync(
            dbContext,
            _timeProvider,
            _policyOptions,
            cancellationToken);
    }

    private (Guid? ActorUserId, string ActorRole, string ActorDisplayName) ResolveActor()
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return (null, EventSheetActorRoles.System, "System");
        }

        var role = EventSheetActorRoles.System;
        if (_currentUserService.Roles.Contains(AppRoles.Administrator, StringComparer.Ordinal))
        {
            role = EventSheetActorRoles.PlatformAdmin;
        }
        else if (_currentUserService.Roles.Contains(AppRoles.VenueAdmin, StringComparer.Ordinal))
        {
            role = EventSheetActorRoles.VenueManager;
        }
        else if (_currentUserService.Roles.Contains(AppRoles.VenueCustomer, StringComparer.Ordinal))
        {
            role = EventSheetActorRoles.Couple;
        }
        else if (_currentUserService.Roles.Contains(AppRoles.Vendor, StringComparer.Ordinal))
        {
            role = EventSheetActorRoles.Vendor;
        }

        var displayName = !string.IsNullOrWhiteSpace(_currentUserService.FullName)
            ? _currentUserService.FullName.Trim()
            : !string.IsNullOrWhiteSpace(_currentUserService.Email)
                ? _currentUserService.Email.Trim()
                : role;

        return (_currentUserService.UserId, role, displayName);
    }

    private static EventSheetSummaryDto MapSummary(EventSheet sheet, int vendorEntryCount) =>
        new(
            Id: sheet.Id,
            ReservationId: sheet.ReservationId,
            TenantId: sheet.TenantId,
            State: sheet.State,
            EventDate: sheet.EventDate,
            RentalStartLocal: sheet.RentalStartLocal,
            RentalEndLocal: sheet.RentalEndLocal,
            VenueTimeZoneId: sheet.VenueTimeZoneId,
            PackageNameSnapshot: sheet.PackageNameSnapshot,
            BookedGuestCount: sheet.BookedGuestCount,
            FinalGuestCount: sheet.FinalGuestCount,
            VendorEntryCount: vendorEntryCount,
            CreatedAtUtc: sheet.CreatedAtUtc,
            UpdatedAtUtc: sheet.UpdatedAtUtc);

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        if (ex.InnerException is PostgresException pgEx
            && string.Equals(pgEx.SqlState, PostgresErrorCodes.UniqueViolation, StringComparison.Ordinal))
        {
            return true;
        }

        if (ex.InnerException is not null
            && string.Equals(ex.InnerException.GetType().Name, "SqliteException", StringComparison.Ordinal)
            && ex.InnerException.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }
}
