using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed class EventSheetVendorService : IEventSheetVendorService
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly TimeProvider _timeProvider;

    public EventSheetVendorService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _timeProvider = timeProvider;
    }

    public async Task<EventSheetResult<EventSheetVendorEntrySummaryDto>> CreateManualVendorEntryAsync(
        Guid reservationId,
        CreateManualVendorEntryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueWriteAsync(cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                StatusCodes.Status400BadRequest,
                "ReservationId is required.");
        }

        if (string.IsNullOrWhiteSpace(request.VendorName))
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                StatusCodes.Status400BadRequest,
                "VendorName is required.");
        }

        var category = string.IsNullOrWhiteSpace(request.Category)
            ? VendorCategories.Other
            : request.Category.Trim();
        if (!VendorCategories.All.Contains(category, StringComparer.Ordinal))
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                StatusCodes.Status400BadRequest,
                "Category is invalid.");
        }

        var contactVisibility = string.IsNullOrWhiteSpace(request.ContactVisibility)
            ? SheetContactVisibilities.AllParticipants
            : request.ContactVisibility.Trim();
        if (!SheetContactVisibilities.IsValid(contactVisibility))
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                StatusCodes.Status400BadRequest,
                "ContactVisibility is invalid.");
        }

        var timingError = ValidateTimings(
            request.ArrivalDayOffset, request.ArrivalLocal,
            request.SetupReadyDayOffset, request.SetupReadyLocal,
            request.TeardownStartDayOffset, request.TeardownStartLocal,
            request.DepartureDayOffset, request.DepartureLocal);
        if (timingError is not null)
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                StatusCodes.Status400BadRequest,
                timingError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(guardError.StatusCode, guardError.ErrorMessage!);
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var entry = new EventSheetVendorEntry
        {
            Id = Guid.NewGuid(),
            TenantId = sheet!.TenantId,
            EventSheetId = sheet.Id,
            ReservationVendorLegId = null,
            VendorNameSnapshot = NormalizeRequired(request.VendorName, 160),
            CategorySnapshot = category,
            OfferingNameSnapshot = NormalizeOptional(request.OfferingName, 200),
            LegStatusSnapshot = null,
            IsDeparted = false,
            DayOfContactName = NormalizeOptional(request.DayOfContactName, 150),
            DayOfContactPhone = NormalizeOptional(request.DayOfContactPhone, 40),
            DayOfContactEmail = NormalizeOptional(request.DayOfContactEmail, 254),
            ContactVisibility = contactVisibility,
            ArrivalDayOffset = request.ArrivalDayOffset,
            ArrivalLocal = request.ArrivalLocal,
            SetupReadyDayOffset = request.SetupReadyDayOffset,
            SetupReadyLocal = request.SetupReadyLocal,
            TeardownStartDayOffset = request.TeardownStartDayOffset,
            TeardownStartLocal = request.TeardownStartLocal,
            DepartureDayOffset = request.DepartureDayOffset,
            DepartureLocal = request.DepartureLocal,
            LoadInNotes = NormalizeOptional(request.LoadInNotes, 2000),
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        dbContext.EventSheetVendorEntries.Add(entry);
        await EventSheetVendorSync.SyncGeneratedTimelineItemsAsync(
            dbContext, sheet, entry, auth.UserId, nowUtc, cancellationToken);
        await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);

        sheet.UpdatedAtUtc = nowUtc;
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.VendorEntryUpdated,
            EntityType = nameof(EventSheetVendorEntry),
            EntityId = entry.Id,
            Summary = $"Added manual vendor '{entry.VendorNameSnapshot}' ({entry.CategorySnapshot}).",
            NewValue = FormatTimingSummary(entry),
            TargetVisibility = TimelineVisibilities.Shared,
            AffectedVendorEntryId = entry.Id,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapDto(entry), StatusCodes.Status201Created);
    }

    public async Task<EventSheetResult<EventSheetVendorEntrySummaryDto>> UpdateVendorEntryAsync(
        Guid reservationId,
        Guid vendorEntryId,
        UpdateVendorEntryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueWriteAsync(cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty || vendorEntryId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                StatusCodes.Status400BadRequest,
                "ReservationId and VendorEntryId are required.");
        }

        var contactVisibility = string.IsNullOrWhiteSpace(request.ContactVisibility)
            ? SheetContactVisibilities.AllParticipants
            : request.ContactVisibility.Trim();
        if (!SheetContactVisibilities.IsValid(contactVisibility))
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                StatusCodes.Status400BadRequest,
                "ContactVisibility is invalid.");
        }

        var timingError = ValidateTimings(
            request.ArrivalDayOffset, request.ArrivalLocal,
            request.SetupReadyDayOffset, request.SetupReadyLocal,
            request.TeardownStartDayOffset, request.TeardownStartLocal,
            request.DepartureDayOffset, request.DepartureLocal);
        if (timingError is not null)
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                StatusCodes.Status400BadRequest,
                timingError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(guardError.StatusCode, guardError.ErrorMessage!);
        }

        var entry = await dbContext.EventSheetVendorEntries
            .FirstOrDefaultAsync(v => v.Id == vendorEntryId && v.EventSheetId == sheet!.Id, cancellationToken);

        if (entry is null)
        {
            return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                StatusCodes.Status404NotFound,
                "Vendor entry not found on this event sheet.");
        }

        var oldSummary = FormatTimingSummary(entry);
        var timingChanged = entry.ArrivalDayOffset != request.ArrivalDayOffset
            || entry.ArrivalLocal != request.ArrivalLocal
            || entry.SetupReadyDayOffset != request.SetupReadyDayOffset
            || entry.SetupReadyLocal != request.SetupReadyLocal
            || entry.TeardownStartDayOffset != request.TeardownStartDayOffset
            || entry.TeardownStartLocal != request.TeardownStartLocal
            || entry.DepartureDayOffset != request.DepartureDayOffset
            || entry.DepartureLocal != request.DepartureLocal;

        // Only manual entries allow editing name/category/offering; marketplace legs keep their leg snapshots.
        if (!entry.ReservationVendorLegId.HasValue)
        {
            if (!string.IsNullOrWhiteSpace(request.VendorName))
            {
                entry.VendorNameSnapshot = NormalizeRequired(request.VendorName, 160);
            }

            if (!string.IsNullOrWhiteSpace(request.Category))
            {
                var cat = request.Category.Trim();
                if (!VendorCategories.All.Contains(cat, StringComparer.Ordinal))
                {
                    return EventSheetResult.Fail<EventSheetVendorEntrySummaryDto>(
                        StatusCodes.Status400BadRequest,
                        "Category is invalid.");
                }

                entry.CategorySnapshot = cat;
            }

            entry.OfferingNameSnapshot = NormalizeOptional(request.OfferingName, 200);
        }

        // Per-event overrides only — never mutates VendorAccount or VenueVendor.
        entry.DayOfContactName = NormalizeOptional(request.DayOfContactName, 150);
        entry.DayOfContactPhone = NormalizeOptional(request.DayOfContactPhone, 40);
        entry.DayOfContactEmail = NormalizeOptional(request.DayOfContactEmail, 254);
        entry.ContactVisibility = contactVisibility;
        entry.ArrivalDayOffset = request.ArrivalDayOffset;
        entry.ArrivalLocal = request.ArrivalLocal;
        entry.SetupReadyDayOffset = request.SetupReadyDayOffset;
        entry.SetupReadyLocal = request.SetupReadyLocal;
        entry.TeardownStartDayOffset = request.TeardownStartDayOffset;
        entry.TeardownStartLocal = request.TeardownStartLocal;
        entry.DepartureDayOffset = request.DepartureDayOffset;
        entry.DepartureLocal = request.DepartureLocal;
        entry.LoadInNotes = NormalizeOptional(request.LoadInNotes, 2000);

        var nowUtc = _timeProvider.GetUtcNow();
        entry.UpdatedAtUtc = nowUtc;
        sheet!.UpdatedAtUtc = nowUtc;

        await EventSheetVendorSync.SyncGeneratedTimelineItemsAsync(
            dbContext, sheet, entry, auth.UserId, nowUtc, cancellationToken);

        if (timingChanged)
        {
            await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);
        }

        var newSummary = FormatTimingSummary(entry);
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.VendorEntryUpdated,
            EntityType = nameof(EventSheetVendorEntry),
            EntityId = entry.Id,
            Summary = $"Updated vendor '{entry.VendorNameSnapshot}' timing/notes.",
            OldValue = oldSummary,
            NewValue = newSummary,
            TargetVisibility = TimelineVisibilities.Shared,
            AffectedVendorEntryId = entry.Id,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapDto(entry));
    }

    public async Task<EventSheetResult> DeleteManualVendorEntryAsync(
        Guid reservationId,
        Guid vendorEntryId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueWriteAsync(cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty || vendorEntryId == Guid.Empty)
        {
            return EventSheetResult.Fail(
                StatusCodes.Status400BadRequest,
                "ReservationId and VendorEntryId are required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail(guardError.StatusCode, guardError.ErrorMessage!);
        }

        var entry = await dbContext.EventSheetVendorEntries
            .FirstOrDefaultAsync(v => v.Id == vendorEntryId && v.EventSheetId == sheet!.Id, cancellationToken);

        if (entry is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Vendor entry not found on this event sheet.");
        }

        if (entry.ReservationVendorLegId.HasValue)
        {
            return EventSheetResult.Fail(
                StatusCodes.Status409Conflict,
                "Marketplace vendor entries are linked to a booking leg and cannot be deleted directly.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await EventSheetVendorSync.SoftDeleteAllGeneratedItemsForVendorAsync(
            dbContext, sheet!.Id, entry.Id, auth.UserId, nowUtc, cancellationToken);
        await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);

        dbContext.EventSheetVendorEntries.Remove(entry);
        sheet.UpdatedAtUtc = nowUtc;

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.VendorEntryUpdated,
            EntityType = nameof(EventSheetVendorEntry),
            EntityId = entry.Id,
            Summary = $"Removed manual vendor '{entry.VendorNameSnapshot}'.",
            OldValue = FormatTimingSummary(entry),
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok();
    }

    private async Task<VenueActorAuthorization> AuthorizeVenueWriteAsync(CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueActorAuthorization.Fail(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VenueActorAuthorization.Fail(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        var userId = _currentUserService.UserId.Value;
        var displayName = !string.IsNullOrWhiteSpace(_currentUserService.FullName)
            ? _currentUserService.FullName.Trim()
            : !string.IsNullOrWhiteSpace(_currentUserService.Email)
                ? _currentUserService.Email.Trim()
                : "Venue Staff";

        if (_currentUserService.Roles.Contains(AppRoles.Administrator, StringComparer.Ordinal)
            && !_currentUserService.TenantId.HasValue)
        {
            return VenueActorAuthorization.Ok(userId, EventSheetActorRoles.PlatformAdmin, displayName);
        }

        var effectiveRole = await _membershipService.GetEffectiveRoleAsync(
            userId,
            _tenantContext.TenantId.Value,
            cancellationToken);

        if (!VenueMembershipRoles.CanWrite(effectiveRole))
        {
            return VenueActorAuthorization.Fail(
                StatusCodes.Status403Forbidden,
                "Venue Manager or Owner role is required to edit event sheet vendors.");
        }

        var actorRole = VenueMembershipRoles.IsOwner(effectiveRole)
            ? EventSheetActorRoles.VenueOwner
            : EventSheetActorRoles.VenueManager;

        return VenueActorAuthorization.Ok(userId, actorRole, displayName);
    }

    private static string? ValidateTimings(
        int arrivalDayOffset, TimeOnly? arrivalLocal,
        int setupReadyDayOffset, TimeOnly? setupReadyLocal,
        int teardownStartDayOffset, TimeOnly? teardownStartLocal,
        int departureDayOffset, TimeOnly? departureLocal)
    {
        if (arrivalDayOffset is < -7 or > 7
            || setupReadyDayOffset is < -7 or > 7
            || teardownStartDayOffset is < -7 or > 7
            || departureDayOffset is < -7 or > 7)
        {
            return "Day offsets must be between -7 and 7.";
        }

        if (arrivalLocal.HasValue && setupReadyLocal.HasValue)
        {
            var diff = ((setupReadyDayOffset - arrivalDayOffset) * 1440)
                + (setupReadyLocal.Value.ToTimeSpan() - arrivalLocal.Value.ToTimeSpan()).TotalMinutes;
            if (diff < 0)
            {
                return "SetupReadyLocal cannot be earlier than ArrivalLocal.";
            }
        }

        if (teardownStartLocal.HasValue && departureLocal.HasValue)
        {
            var diff = ((departureDayOffset - teardownStartDayOffset) * 1440)
                + (departureLocal.Value.ToTimeSpan() - teardownStartLocal.Value.ToTimeSpan()).TotalMinutes;
            if (diff < 0)
            {
                return "DepartureLocal cannot be earlier than TeardownStartLocal.";
            }
        }

        return null;
    }

    private static EventSheetResult? GuardEditableSheet(EventSheet? sheet)
    {
        if (sheet is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Event sheet not found for this reservation.");
        }

        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail(
                StatusCodes.Status409Conflict,
                "Archived event sheets are read-only and cannot be edited.");
        }

        return null;
    }

    private static async Task InvalidateWarningAcksAsync(
        AppDbContext dbContext,
        Guid eventSheetId,
        CancellationToken cancellationToken)
    {
        var activeAcks = await dbContext.EventSheetWarningAcks
            .Where(a => a.EventSheetId == eventSheetId && a.IsActive)
            .ToListAsync(cancellationToken);

        foreach (var ack in activeAcks)
        {
            ack.IsActive = false;
        }
    }

    private static EventSheetVendorEntrySummaryDto MapDto(EventSheetVendorEntry v) =>
        new(
            Id: v.Id,
            ReservationVendorLegId: v.ReservationVendorLegId,
            VendorNameSnapshot: v.VendorNameSnapshot,
            CategorySnapshot: v.CategorySnapshot,
            OfferingNameSnapshot: v.OfferingNameSnapshot,
            LegStatusSnapshot: v.LegStatusSnapshot,
            IsDeparted: v.IsDeparted,
            ArrivalLocal: v.ArrivalLocal,
            SetupReadyLocal: v.SetupReadyLocal,
            TeardownStartLocal: v.TeardownStartLocal,
            DepartureLocal: v.DepartureLocal,
            LoadInNotes: v.LoadInNotes,
            DayOfContactName: v.DayOfContactName,
            DayOfContactPhone: v.DayOfContactPhone,
            DayOfContactEmail: v.DayOfContactEmail,
            ContactVisibility: v.ContactVisibility,
            ArrivalDayOffset: v.ArrivalDayOffset,
            SetupReadyDayOffset: v.SetupReadyDayOffset,
            TeardownStartDayOffset: v.TeardownStartDayOffset,
            DepartureDayOffset: v.DepartureDayOffset);

    private static string FormatTimingSummary(EventSheetVendorEntry v) =>
        $"Arrival: {v.ArrivalLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "unset"}, SetupReady: {v.SetupReadyLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "unset"}, Teardown: {v.TeardownStartLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "unset"}, Departure: {v.DepartureLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "unset"}";

    private static string NormalizeRequired(string value, int maxLength)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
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

    private sealed record VenueActorAuthorization(
        bool Succeeded,
        int StatusCode,
        string? ErrorMessage,
        Guid UserId,
        string ActorRole,
        string DisplayName)
    {
        public static VenueActorAuthorization Ok(Guid userId, string actorRole, string displayName) =>
            new(true, StatusCodes.Status200OK, null, userId, actorRole, displayName);

        public static VenueActorAuthorization Fail(int statusCode, string errorMessage) =>
            new(false, statusCode, errorMessage, Guid.Empty, string.Empty, string.Empty);
    }
}
