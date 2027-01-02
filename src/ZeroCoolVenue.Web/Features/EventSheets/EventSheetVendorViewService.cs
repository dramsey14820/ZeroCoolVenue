using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed class EventSheetVendorViewService : IEventSheetVendorViewService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IEventSheetLifecycleService _lifecycleService;
    private readonly TimeProvider _timeProvider;

    public EventSheetVendorViewService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IEventSheetLifecycleService lifecycleService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(lifecycleService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _lifecycleService = lifecycleService;
        _timeProvider = timeProvider;
    }

    public async Task<EventSheetResult<VendorEventSheetViewDto>> GetVendorSheetAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVendorForReservationAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<VendorEventSheetViewDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .AsNoTracking()
            .Include(s => s.TimelineItems)
            .Include(s => s.Contacts)
            .Include(s => s.VendorEntries)
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<VendorEventSheetViewDto>(StatusCodes.Status404NotFound, "Event sheet not found.");
        }

        var ownActiveEntries = sheet.VendorEntries
            .Where(v => !v.IsDeparted
                        && v.ReservationVendorLegId.HasValue
                        && auth.ActiveLegIds.Contains(v.ReservationVendorLegId.Value))
            .OrderBy(v => v.OfferingNameSnapshot, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.CreatedAtUtc)
            .ToList();

        if (ownActiveEntries.Count == 0)
        {
            return EventSheetResult.Fail<VendorEventSheetViewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have an active vendor entry on this event sheet.");
        }

        var ownEntryIdSet = ownActiveEntries.Select(e => e.Id).ToHashSet();
        var (primaryDiagram, additionalDiagrams) = await LoadDiagramsAsync(dbContext, sheet, cancellationToken);

        // Strictly Shared non-deleted timeline items only — ZERO VenueOnly items.
        var timelineItems = sheet.TimelineItems
            .Where(i => !i.IsDeleted && string.Equals(i.Visibility, TimelineVisibilities.Shared, StringComparison.Ordinal))
            .OrderBy(i => i.DayOffset)
            .ThenBy(i => i.StartTimeLocal)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.CreatedAtUtc)
            .Select(i => new VendorTimelineItemDto(
                Id: i.Id,
                DayOffset: i.DayOffset,
                StartTimeLocal: i.StartTimeLocal,
                EndTimeLocal: i.StartTimeLocal.AddMinutes(i.DurationMinutes),
                DurationMinutes: i.DurationMinutes,
                Title: i.Title,
                TitleLocalizationKey: i.TitleLocalizationKey,
                Category: i.Category,
                OwnerType: i.OwnerType,
                OwnerLabel: i.OwnerLabel,
                Location: i.Location,
                Notes: i.Notes,
                IsExclusive: i.IsExclusive,
                SortOrder: i.SortOrder,
                IsOwnLinkedItem: i.LinkedVendorEntryId.HasValue && ownEntryIdSet.Contains(i.LinkedVendorEntryId.Value),
                UpdatedAtUtc: i.UpdatedAtUtc))
            .ToList();

        // Strictly AllParticipants or Shareable contacts — ZERO VenueOnly, ZERO VenueAndCouple couple private contacts.
        var contacts = sheet.Contacts
            .Where(c => SheetContactVisibilities.IsVisibleToVendor(c.Visibility))
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new VendorContactDto(
                Id: c.Id,
                OwnerType: c.OwnerType,
                RoleLabel: c.RoleLabel,
                Name: c.Name,
                Phone: c.Phone,
                Email: c.Email,
                Visibility: c.Visibility,
                SortOrder: c.SortOrder))
            .ToList();

        var ownDtos = ownActiveEntries.Select(MapOwnEntry).ToList();
        var isArchived = string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal);

        return EventSheetResult.Ok(new VendorEventSheetViewDto(
            SheetId: sheet.Id,
            ReservationId: sheet.ReservationId,
            State: sheet.State,
            EventDate: sheet.EventDate,
            RentalStartLocal: sheet.RentalStartLocal,
            RentalEndLocal: sheet.RentalEndLocal,
            VenueTimeZoneId: sheet.VenueTimeZoneId,
            PackageNameSnapshot: sheet.PackageNameSnapshot,
            FinalGuestCount: sheet.FinalGuestCount,
            AllDayNotes: sheet.AllDayNotes,
            LayoutNotes: sheet.LayoutNotes,
            TablesCount: sheet.TablesCount,
            TablesType: sheet.TablesType,
            ChairsCount: sheet.ChairsCount,
            HeadTableStageNotes: sheet.HeadTableStageNotes,
            PrimaryDiagram: primaryDiagram,
            AdditionalDiagrams: additionalDiagrams,
            CanEditOwnEntries: !isArchived,
            UpdatedAtUtc: sheet.UpdatedAtUtc,
            TimelineItems: timelineItems,
            Contacts: contacts,
            OwnVendorEntries: ownDtos));
    }

    public async Task<EventSheetResult<VendorOwnEntryDto>> UpdateOwnVendorEntryAsync(
        Guid reservationId,
        Guid vendorEntryId,
        VendorUpdateOwnEntryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVendorForReservationAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<VendorOwnEntryDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (vendorEntryId == Guid.Empty)
        {
            return EventSheetResult.Fail<VendorOwnEntryDto>(StatusCodes.Status400BadRequest, "VendorEntryId is required.");
        }

        var contactVisibility = string.IsNullOrWhiteSpace(request.ContactVisibility)
            ? SheetContactVisibilities.AllParticipants
            : request.ContactVisibility.Trim();

        if (!SheetContactVisibilities.IsVisibleToVendor(contactVisibility))
        {
            return EventSheetResult.Fail<VendorOwnEntryDto>(
                StatusCodes.Status400BadRequest,
                "Vendor contact visibility must be AllParticipants or Shareable.");
        }

        var timingError = ValidateTimings(
            request.ArrivalDayOffset, request.ArrivalLocal,
            request.SetupReadyDayOffset, request.SetupReadyLocal,
            request.TeardownStartDayOffset, request.TeardownStartLocal,
            request.DepartureDayOffset, request.DepartureLocal);
        if (timingError is not null)
        {
            return EventSheetResult.Fail<VendorOwnEntryDto>(StatusCodes.Status400BadRequest, timingError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<VendorOwnEntryDto>(StatusCodes.Status404NotFound, "Event sheet not found.");
        }

        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail<VendorOwnEntryDto>(
                StatusCodes.Status409Conflict,
                "Archived event sheets are read-only and cannot be edited.");
        }

        var entry = await dbContext.EventSheetVendorEntries
            .FirstOrDefaultAsync(v => v.Id == vendorEntryId && v.EventSheetId == sheet.Id, cancellationToken);

        if (entry is null
            || entry.IsDeparted
            || !entry.ReservationVendorLegId.HasValue
            || !auth.ActiveLegIds.Contains(entry.ReservationVendorLegId.Value))
        {
            return EventSheetResult.Fail<VendorOwnEntryDto>(
                StatusCodes.Status403Forbidden,
                "You can only edit your own active vendor entry on this event sheet.");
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

        // Per-event overrides only — NEVER mutates VendorAccount or VenueVendor.
        entry.ArrivalDayOffset = request.ArrivalDayOffset;
        entry.ArrivalLocal = request.ArrivalLocal;
        entry.SetupReadyDayOffset = request.SetupReadyDayOffset;
        entry.SetupReadyLocal = request.SetupReadyLocal;
        entry.TeardownStartDayOffset = request.TeardownStartDayOffset;
        entry.TeardownStartLocal = request.TeardownStartLocal;
        entry.DepartureDayOffset = request.DepartureDayOffset;
        entry.DepartureLocal = request.DepartureLocal;
        entry.LoadInNotes = NormalizeOptional(request.LoadInNotes, 2000);
        entry.DayOfContactName = NormalizeOptional(request.DayOfContactName, 150);
        entry.DayOfContactPhone = NormalizeOptional(request.DayOfContactPhone, 40);
        entry.DayOfContactEmail = NormalizeOptional(request.DayOfContactEmail, 254);
        entry.ContactVisibility = contactVisibility;

        var nowUtc = _timeProvider.GetUtcNow();
        entry.UpdatedAtUtc = nowUtc;
        sheet.UpdatedAtUtc = nowUtc;

        await EventSheetVendorSync.SyncGeneratedTimelineItemsAsync(
            dbContext, sheet, entry, auth.UserId, nowUtc, cancellationToken);

        if (timingChanged)
        {
            var activeAcks = await dbContext.EventSheetWarningAcks
                .Where(a => a.EventSheetId == sheet.Id && a.IsActive)
                .ToListAsync(cancellationToken);

            foreach (var ack in activeAcks)
            {
                ack.IsActive = false;
            }
        }

        var newSummary = FormatTimingSummary(entry);
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = EventSheetActorRoles.Vendor,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.VendorEntryUpdated,
            EntityType = nameof(EventSheetVendorEntry),
            EntityId = entry.Id,
            Summary = $"Vendor '{entry.VendorNameSnapshot}' updated own arrival/setup/teardown details.",
            OldValue = oldSummary,
            NewValue = newSummary,
            TargetVisibility = TimelineVisibilities.Shared,
            AffectedVendorEntryId = entry.Id,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapOwnEntry(entry));
    }

    private async Task<VendorActorContext> AuthorizeVendorForReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VendorActorContext.Fail(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VendorActorContext.Fail(StatusCodes.Status401Unauthorized, "Vendor authentication is required.");
        }

        if (_currentUserService.TenantId.HasValue
            || !_currentUserService.Roles.Contains(AppRoles.Vendor, StringComparer.Ordinal))
        {
            return VendorActorContext.Fail(StatusCodes.Status403Forbidden, "Vendor authentication is required.");
        }

        if (reservationId == Guid.Empty)
        {
            return VendorActorContext.Fail(StatusCodes.Status400BadRequest, "ReservationId is required.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var userId = _currentUserService.UserId.Value;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var myVendor = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(
                v => v.TenantId == tenantId
                     && v.VendorAccount != null
                     && v.VendorAccount.UserId == userId
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        if (myVendor is null)
        {
            return VendorActorContext.Fail(
                StatusCodes.Status403Forbidden,
                "Vendor profile not found or inactive for this venue.");
        }

        var reservation = await dbContext.EventReservations
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reservationId && r.TenantId == tenantId, cancellationToken);

        if (reservation is null)
        {
            return VendorActorContext.Fail(StatusCodes.Status404NotFound, "Event reservation not found for this venue.");
        }

        var activeLegIds = await dbContext.ReservationVendorLegs
            .AsNoTracking()
            .Where(l => l.ReservationId == reservationId
                        && l.TenantId == tenantId
                        && l.VenueVendorId == myVendor.Id
                        && (l.LegStatus == VendorLegStatuses.Confirmed
                            || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation))
            .Select(l => l.Id)
            .ToListAsync(cancellationToken);

        if (activeLegIds.Count == 0)
        {
            return VendorActorContext.Fail(
                StatusCodes.Status403Forbidden,
                "You do not have an active booking leg for this event.");
        }

        var sheetId = await dbContext.EventSheets
            .AsNoTracking()
            .Where(s => s.ReservationId == reservationId && s.TenantId == tenantId)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (!sheetId.HasValue)
        {
            if (EventSheetBackfiller.ConfirmedReservationStatuses.Contains(reservation.Status))
            {
                var ensured = await _lifecycleService.EnsureSheetForReservationAsync(reservationId, cancellationToken);
                if (!ensured.Succeeded || ensured.Value is null)
                {
                    return VendorActorContext.Fail(
                        ensured.StatusCode,
                        ensured.ErrorMessage ?? "Unable to initialize event sheet.");
                }

                sheetId = ensured.Value.Id;
            }
            else
            {
                return VendorActorContext.Fail(
                    StatusCodes.Status404NotFound,
                    "No event sheet exists for this reservation.");
            }
        }

        var displayName = !string.IsNullOrWhiteSpace(myVendor.DisplayNameOverride)
            ? myVendor.DisplayNameOverride.Trim()
            : !string.IsNullOrWhiteSpace(myVendor.VendorAccount?.BusinessName)
                ? myVendor.VendorAccount.BusinessName.Trim()
                : !string.IsNullOrWhiteSpace(_currentUserService.FullName)
                    ? _currentUserService.FullName.Trim()
                    : "Vendor";

        return VendorActorContext.Ok(
            tenantId,
            sheetId.Value,
            userId,
            displayName,
            activeLegIds.ToHashSet());
    }

    private static VendorOwnEntryDto MapOwnEntry(EventSheetVendorEntry v) =>
        new(
            Id: v.Id,
            ReservationVendorLegId: v.ReservationVendorLegId ?? Guid.Empty,
            VendorName: v.VendorNameSnapshot,
            Category: v.CategorySnapshot,
            OfferingName: v.OfferingNameSnapshot,
            LegStatus: v.LegStatusSnapshot,
            ArrivalDayOffset: v.ArrivalDayOffset,
            ArrivalLocal: v.ArrivalLocal,
            SetupReadyDayOffset: v.SetupReadyDayOffset,
            SetupReadyLocal: v.SetupReadyLocal,
            TeardownStartDayOffset: v.TeardownStartDayOffset,
            TeardownStartLocal: v.TeardownStartLocal,
            DepartureDayOffset: v.DepartureDayOffset,
            DepartureLocal: v.DepartureLocal,
            LoadInNotes: v.LoadInNotes,
            DayOfContactName: v.DayOfContactName,
            DayOfContactPhone: v.DayOfContactPhone,
            DayOfContactEmail: v.DayOfContactEmail,
            ContactVisibility: v.ContactVisibility);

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

    private static async Task<(EventSheetDiagramDto? Primary, IReadOnlyList<EventSheetDiagramDto> Additional)> LoadDiagramsAsync(
        AppDbContext dbContext,
        EventSheet sheet,
        CancellationToken cancellationToken)
    {
        var storedAdditional = DeserializeAdditionalDiagrams(sheet.AdditionalDiagramsJson);
        var diagramIds = new List<Guid>();
        if (sheet.DiagramMediaId.HasValue)
        {
            diagramIds.Add(sheet.DiagramMediaId.Value);
        }

        diagramIds.AddRange(storedAdditional.Select(d => d.MediaId));

        if (diagramIds.Count == 0)
        {
            return (null, []);
        }

        var mediaUrls = await dbContext.GalleryMedia
            .AsNoTracking()
            .Where(m => diagramIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.PublicUrl, cancellationToken);

        EventSheetDiagramDto? primary = null;
        if (sheet.DiagramMediaId.HasValue && mediaUrls.TryGetValue(sheet.DiagramMediaId.Value, out var primaryUrl))
        {
            primary = new EventSheetDiagramDto(sheet.DiagramMediaId.Value, primaryUrl, sheet.DiagramCaption, IsPrimary: true);
        }

        var additional = storedAdditional
            .Where(d => mediaUrls.ContainsKey(d.MediaId))
            .Select(d => new EventSheetDiagramDto(d.MediaId, mediaUrls[d.MediaId], d.Caption, IsPrimary: false))
            .ToList();

        return (primary, additional);
    }

    private static List<StoredAdditionalDiagram> DeserializeAdditionalDiagrams(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<StoredAdditionalDiagram>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string FormatTimingSummary(EventSheetVendorEntry v) =>
        $"Arrival: {v.ArrivalLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "unset"}, SetupReady: {v.SetupReadyLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "unset"}, Teardown: {v.TeardownStartLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "unset"}, Departure: {v.DepartureLocal?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "unset"}";

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private sealed record StoredAdditionalDiagram(Guid MediaId, string? Caption);

    private sealed record VendorActorContext(
        bool Succeeded,
        int StatusCode,
        string? ErrorMessage,
        Guid TenantId,
        Guid EventSheetId,
        Guid UserId,
        string DisplayName,
        IReadOnlySet<Guid> ActiveLegIds)
    {
        public static VendorActorContext Ok(
            Guid tenantId,
            Guid eventSheetId,
            Guid userId,
            string displayName,
            IReadOnlySet<Guid> activeLegIds) =>
            new(true, StatusCodes.Status200OK, null, tenantId, eventSheetId, userId, displayName, activeLegIds);

        public static VendorActorContext Fail(int statusCode, string errorMessage) =>
            new(false, statusCode, errorMessage, Guid.Empty, Guid.Empty, Guid.Empty, string.Empty, new HashSet<Guid>());
    }
}
