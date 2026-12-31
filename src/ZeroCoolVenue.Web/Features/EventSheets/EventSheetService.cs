using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed partial class EventSheetService : IEventSheetService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly IEventSheetLifecycleService _lifecycleService;
    private readonly IGalleryMediaService _galleryMediaService;
    private readonly IVendorSettlementService? _vendorSettlementService;
    private readonly EventSheetPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;

    public EventSheetService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IEventSheetLifecycleService lifecycleService,
        IGalleryMediaService galleryMediaService,
        IOptions<EventSheetPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        IVendorSettlementService? vendorSettlementService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(lifecycleService);
        ArgumentNullException.ThrowIfNull(galleryMediaService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _lifecycleService = lifecycleService;
        _galleryMediaService = galleryMediaService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _vendorSettlementService = vendorSettlementService;
    }

    public async Task<EventSheetResult<EventSheetDetailDto>> GetVenueSheetByReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: false, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(StatusCodes.Status400BadRequest, "ReservationId is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var exists = await dbContext.EventSheets
            .AsNoTracking()
            .AnyAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (!exists)
        {
            var reservation = await dbContext.EventReservations
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

            if (reservation is null)
            {
                return EventSheetResult.Fail<EventSheetDetailDto>(
                    StatusCodes.Status404NotFound,
                    "Event reservation not found for this venue.");
            }

            if (EventSheetBackfiller.ConfirmedReservationStatuses.Contains(reservation.Status))
            {
                var ensured = await _lifecycleService.EnsureSheetForReservationAsync(reservationId, cancellationToken);
                if (!ensured.Succeeded)
                {
                    return EventSheetResult.Fail<EventSheetDetailDto>(
                        ensured.StatusCode,
                        ensured.ErrorMessage ?? "Unable to initialize event sheet.");
                }
            }
            else
            {
                return EventSheetResult.Fail<EventSheetDetailDto>(
                    StatusCodes.Status404NotFound,
                    $"No event sheet exists for reservation in status '{reservation.Status}'.");
            }
        }

        return await LoadDetailDtoAsync(reservationId, auth.CanWrite, cancellationToken);
    }

    public async Task<EventSheetResult<EventSheetDetailDto>> UpdateHeaderAsync(
        Guid reservationId,
        UpdateEventSheetHeaderRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (request.RentalEndLocal <= request.RentalStartLocal)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status400BadRequest,
                "RentalEndLocal must be after RentalStartLocal.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(guardError.StatusCode, guardError.ErrorMessage!);
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var oldWindow = $"{sheet!.RentalStartLocal:HH:mm}–{sheet.RentalEndLocal:HH:mm}";
        var newWindow = $"{request.RentalStartLocal:HH:mm}–{request.RentalEndLocal:HH:mm}";
        var windowChanged = sheet.RentalStartLocal != request.RentalStartLocal || sheet.RentalEndLocal != request.RentalEndLocal;

        sheet.RentalStartLocal = request.RentalStartLocal;
        sheet.RentalEndLocal = request.RentalEndLocal;
        sheet.AllDayNotes = NormalizeOptional(request.AllDayNotes, 4000);
        sheet.UpdatedAtUtc = nowUtc;

        if (windowChanged)
        {
            await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);
        }

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = windowChanged ? EventSheetChangeTypes.RentalWindowChanged : EventSheetChangeTypes.LayoutUpdated,
            EntityType = nameof(EventSheet),
            EntityId = sheet.Id,
            Summary = windowChanged
                ? $"Rental window updated from {oldWindow} to {newWindow} ({sheet.VenueTimeZoneId})."
                : "Updated all-day event sheet notes.",
            OldValue = windowChanged ? oldWindow : null,
            NewValue = windowChanged ? newWindow : null,
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return await LoadDetailDtoAsync(reservationId, auth.CanWrite, cancellationToken);
    }

    public async Task<EventSheetResult<EventSheetDetailDto>> UpdateLayoutAsync(
        Guid reservationId,
        UpdateEventSheetLayoutRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (request.TablesCount is < 0 or > 10000)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status400BadRequest,
                "TablesCount must be between 0 and 10,000.");
        }

        if (request.ChairsCount is < 0 or > 50000)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status400BadRequest,
                "ChairsCount must be between 0 and 50,000.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(guardError.StatusCode, guardError.ErrorMessage!);
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var chairsChanged = sheet!.ChairsCount != request.ChairsCount;
        var oldCounts = $"Tables: {sheet.TablesCount?.ToString(CultureInfo.InvariantCulture) ?? "unset"}, Chairs: {sheet.ChairsCount?.ToString(CultureInfo.InvariantCulture) ?? "unset"}";
        var newCounts = $"Tables: {request.TablesCount?.ToString(CultureInfo.InvariantCulture) ?? "unset"}, Chairs: {request.ChairsCount?.ToString(CultureInfo.InvariantCulture) ?? "unset"}";

        sheet.LayoutNotes = NormalizeOptional(request.LayoutNotes, 4000);
        sheet.TablesCount = request.TablesCount;
        sheet.TablesType = NormalizeOptional(request.TablesType, 120);
        sheet.ChairsCount = request.ChairsCount;
        sheet.HeadTableStageNotes = NormalizeOptional(request.HeadTableStageNotes, 2000);
        if (sheet.DiagramMediaId.HasValue)
        {
            sheet.DiagramCaption = NormalizeOptional(request.PrimaryDiagramCaption, 300);
        }

        sheet.UpdatedAtUtc = nowUtc;

        if (chairsChanged)
        {
            await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);
        }

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.LayoutUpdated,
            EntityType = nameof(EventSheet),
            EntityId = sheet.Id,
            Summary = $"Layout notes and seating counts updated ({newCounts}).",
            OldValue = oldCounts,
            NewValue = newCounts,
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return await LoadDetailDtoAsync(reservationId, auth.CanWrite, cancellationToken);
    }

    public async Task<EventSheetResult<EventSheetDetailDto>> UpdateFinalGuestCountAsync(
        Guid reservationId,
        UpdateEventSheetFinalGuestCountRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (request.FinalGuestCount is < 1 or > 10000)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status400BadRequest,
                "FinalGuestCount must be between 1 and 10,000.");
        }

        bool hasActivePerGuestLegs;
        await using (var checkDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var sheetCheck = await checkDb.EventSheets
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

            var guardError = GuardEditableSheet(sheetCheck);
            if (guardError is not null)
            {
                return EventSheetResult.Fail<EventSheetDetailDto>(guardError.StatusCode, guardError.ErrorMessage!);
            }

            hasActivePerGuestLegs = await checkDb.ReservationVendorLegs
                .AsNoTracking()
                .AnyAsync(
                    l => l.ReservationId == reservationId
                         && l.PricingModelSnapshot == VendorPricingModels.PerGuest
                         && (l.LegStatus == VendorLegStatuses.Confirmed
                             || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation),
                    cancellationToken);
        }

        var delegatedToSettlement = hasActivePerGuestLegs && _vendorSettlementService is not null;
        if (delegatedToSettlement)
        {
            var adjustmentResult = await _vendorSettlementService!.AdjustFinalGuestCountAsAdminAsync(
                reservationId,
                new UpdateFinalGuestCountRequest(request.FinalGuestCount, request.Reason),
                cancellationToken);

            if (!adjustmentResult.Succeeded)
            {
                return EventSheetResult.Fail<EventSheetDetailDto>(
                    adjustmentResult.StatusCode,
                    adjustmentResult.ErrorMessage ?? "Unable to adjust final guest count on per-guest vendor legs.");
            }
        }

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var sheet = await dbContext.EventSheets
                .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

            var guardError = GuardEditableSheet(sheet);
            if (guardError is not null)
            {
                return EventSheetResult.Fail<EventSheetDetailDto>(guardError.StatusCode, guardError.ErrorMessage!);
            }

            if (!delegatedToSettlement)
            {
                var reservation = await dbContext.EventReservations
                    .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);
                if (reservation is not null)
                {
                    reservation.GuestCount = request.FinalGuestCount;
                }
            }

            var nowUtc = _timeProvider.GetUtcNow();
            var oldCount = sheet!.FinalGuestCount;
            sheet.FinalGuestCount = request.FinalGuestCount;
            sheet.FinalGuestCountUpdatedByUserId = auth.UserId;
            sheet.FinalGuestCountUpdatedByLabel = auth.DisplayName;
            sheet.FinalGuestCountUpdatedAtUtc = nowUtc;
            sheet.UpdatedAtUtc = nowUtc;

            if (oldCount != request.FinalGuestCount)
            {
                await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);
            }

            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorUserId = auth.UserId,
                ActorRole = auth.ActorRole,
                ActorDisplayName = auth.DisplayName,
                ChangeType = EventSheetChangeTypes.FinalGuestCountChanged,
                EntityType = nameof(EventSheet),
                EntityId = sheet.Id,
                Summary = $"Final guest count changed from {oldCount?.ToString(CultureInfo.InvariantCulture) ?? "unset"} to {request.FinalGuestCount.ToString(CultureInfo.InvariantCulture)}.",
                OldValue = oldCount?.ToString(CultureInfo.InvariantCulture),
                NewValue = request.FinalGuestCount.ToString(CultureInfo.InvariantCulture),
                TargetVisibility = TimelineVisibilities.Shared,
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await LoadDetailDtoAsync(reservationId, auth.CanWrite, cancellationToken);
    }

    public async Task<EventSheetResult<EventSheetDetailDto>> SetFinalizedStateAsync(
        Guid reservationId,
        bool finalized,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var sheet = await dbContext.EventSheets
                .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

            var guardError = GuardEditableSheet(sheet);
            if (guardError is not null)
            {
                return EventSheetResult.Fail<EventSheetDetailDto>(guardError.StatusCode, guardError.ErrorMessage!);
            }

            var targetState = finalized ? EventSheetStates.Finalized : EventSheetStates.Draft;
            if (!string.Equals(sheet!.State, targetState, StringComparison.Ordinal))
            {
                var nowUtc = _timeProvider.GetUtcNow();
                var previousState = sheet.State;
                sheet.State = targetState;
                sheet.FinalizedAtUtc = finalized ? nowUtc : null;
                sheet.FinalizedByUserId = finalized ? auth.UserId : null;
                sheet.UpdatedAtUtc = nowUtc;

                dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
                {
                    Id = Guid.NewGuid(),
                    TenantId = sheet.TenantId,
                    EventSheetId = sheet.Id,
                    ActorUserId = auth.UserId,
                    ActorRole = auth.ActorRole,
                    ActorDisplayName = auth.DisplayName,
                    ChangeType = finalized ? EventSheetChangeTypes.SheetFinalized : EventSheetChangeTypes.SheetUnfinalized,
                    EntityType = nameof(EventSheet),
                    EntityId = sheet.Id,
                    Summary = finalized
                        ? "Event sheet marked Finalized (ready for event day)."
                        : "Event sheet returned to Draft.",
                    OldValue = previousState,
                    NewValue = targetState,
                    TargetVisibility = TimelineVisibilities.Shared,
                    ForceImmediateNotification = finalized,
                    CreatedAtUtc = nowUtc
                });

                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        return await LoadDetailDtoAsync(reservationId, auth.CanWrite, cancellationToken);
    }

    private async Task<EventSheetResult<EventSheetDetailDto>> LoadDetailDtoAsync(
        Guid reservationId,
        bool canWrite,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var sheet = await dbContext.EventSheets
            .AsNoTracking()
            .Include(s => s.Reservation)
            .ThenInclude(r => r!.Lead)
            .Include(s => s.TimelineItems)
            .Include(s => s.Contacts)
            .Include(s => s.VendorEntries)
            .Include(s => s.WarningAcks)
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status404NotFound,
                "Event sheet not found for this reservation.");
        }

        var storedAdditional = DeserializeAdditionalDiagrams(sheet.AdditionalDiagramsJson);
        var diagramIds = new List<Guid>();
        if (sheet.DiagramMediaId.HasValue)
        {
            diagramIds.Add(sheet.DiagramMediaId.Value);
        }

        diagramIds.AddRange(storedAdditional.Select(d => d.MediaId));

        var mediaUrls = diagramIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await dbContext.GalleryMedia
                .AsNoTracking()
                .Where(m => diagramIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, m => m.PublicUrl, cancellationToken);

        EventSheetDiagramDto? primaryDiagram = null;
        if (sheet.DiagramMediaId.HasValue
            && mediaUrls.TryGetValue(sheet.DiagramMediaId.Value, out var primaryUrl))
        {
            primaryDiagram = new EventSheetDiagramDto(
                sheet.DiagramMediaId.Value,
                primaryUrl,
                sheet.DiagramCaption,
                IsPrimary: true);
        }

        var additionalDiagrams = storedAdditional
            .Where(d => mediaUrls.ContainsKey(d.MediaId))
            .Select(d => new EventSheetDiagramDto(d.MediaId, mediaUrls[d.MediaId], d.Caption, IsPrimary: false))
            .ToList();

        var timelineItems = sheet.TimelineItems
            .Where(i => !i.IsDeleted)
            .OrderBy(i => i.DayOffset)
            .ThenBy(i => i.StartTimeLocal)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.CreatedAtUtc)
            .Select(MapTimelineItem)
            .ToList();

        var contacts = sheet.Contacts
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(MapContact)
            .ToList();

        var vendorEntries = sheet.VendorEntries
            .OrderBy(v => v.IsDeparted)
            .ThenBy(v => v.CategorySnapshot, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.VendorNameSnapshot, StringComparer.OrdinalIgnoreCase)
            .Select(v => new EventSheetVendorEntrySummaryDto(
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
                DepartureDayOffset: v.DepartureDayOffset))
            .ToList();

        var chairsBelowGuests = sheet.ChairsCount.HasValue
            && sheet.FinalGuestCount.HasValue
            && sheet.ChairsCount.Value < sheet.FinalGuestCount.Value;

        var isArchived = string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal);
        var warnings = EventSheetConflictEvaluator.Evaluate(sheet, _policyOptions);

        return EventSheetResult.Ok(new EventSheetDetailDto(
            Id: sheet.Id,
            ReservationId: sheet.ReservationId,
            TenantId: sheet.TenantId,
            State: sheet.State,
            EventDate: sheet.EventDate,
            RentalStartLocal: sheet.RentalStartLocal,
            RentalEndLocal: sheet.RentalEndLocal,
            VenueTimeZoneId: sheet.VenueTimeZoneId,
            PackageNameSnapshot: sheet.PackageNameSnapshot,
            CustomerName: sheet.Reservation?.Lead?.FullName ?? "Event Host",
            BookedGuestCount: sheet.BookedGuestCount,
            FinalGuestCount: sheet.FinalGuestCount,
            FinalGuestCountUpdatedByLabel: sheet.FinalGuestCountUpdatedByLabel,
            FinalGuestCountUpdatedAtUtc: sheet.FinalGuestCountUpdatedAtUtc,
            AllDayNotes: sheet.AllDayNotes,
            LayoutNotes: sheet.LayoutNotes,
            TablesCount: sheet.TablesCount,
            TablesType: sheet.TablesType,
            ChairsCount: sheet.ChairsCount,
            HeadTableStageNotes: sheet.HeadTableStageNotes,
            ChairsBelowFinalGuestCount: chairsBelowGuests,
            PrimaryDiagram: primaryDiagram,
            AdditionalDiagrams: additionalDiagrams,
            AppliedTemplateId: sheet.AppliedTemplateId,
            AppliedTemplateNameSnapshot: sheet.AppliedTemplateNameSnapshot,
            CanEdit: canWrite && !isArchived,
            FinalizedAtUtc: sheet.FinalizedAtUtc,
            ArchivedAtUtc: sheet.ArchivedAtUtc,
            ArchivedReason: sheet.ArchivedReason,
            CreatedAtUtc: sheet.CreatedAtUtc,
            UpdatedAtUtc: sheet.UpdatedAtUtc,
            TimelineItems: timelineItems,
            Contacts: contacts,
            VendorEntries: vendorEntries,
            Warnings: warnings));
    }

    private async Task<VenueActorAuthorization> AuthorizeVenueAsync(
        bool requireWrite,
        CancellationToken cancellationToken)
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
            return VenueActorAuthorization.Ok(userId, EventSheetActorRoles.PlatformAdmin, displayName, canWrite: true);
        }

        var effectiveRole = await _membershipService.GetEffectiveRoleAsync(
            userId,
            _tenantContext.TenantId.Value,
            cancellationToken);

        if (!VenueMembershipRoles.CanRead(effectiveRole))
        {
            return VenueActorAuthorization.Fail(
                StatusCodes.Status403Forbidden,
                "You do not have venue access to view or manage this event sheet.");
        }

        var canWrite = VenueMembershipRoles.CanWrite(effectiveRole);
        if (requireWrite && !canWrite)
        {
            return VenueActorAuthorization.Fail(
                StatusCodes.Status403Forbidden,
                "Venue Manager or Owner role is required to edit event sheets.");
        }

        var actorRole = VenueMembershipRoles.IsOwner(effectiveRole)
            ? EventSheetActorRoles.VenueOwner
            : canWrite
                ? EventSheetActorRoles.VenueManager
                : EventSheetActorRoles.VenueReadOnly;

        return VenueActorAuthorization.Ok(userId, actorRole, displayName, canWrite);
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

    private static EventSheetTimelineItemDto MapTimelineItem(EventSheetTimelineItem item) =>
        new(
            Id: item.Id,
            DayOffset: item.DayOffset,
            StartTimeLocal: item.StartTimeLocal,
            EndTimeLocal: item.StartTimeLocal.AddMinutes(item.DurationMinutes),
            DurationMinutes: item.DurationMinutes,
            Title: item.Title,
            TitleLocalizationKey: item.TitleLocalizationKey,
            Category: item.Category,
            OwnerType: item.OwnerType,
            OwnerVendorEntryId: item.OwnerVendorEntryId,
            OwnerLabel: item.OwnerLabel,
            Location: item.Location,
            Notes: item.Notes,
            Visibility: item.Visibility,
            IsExclusive: item.IsExclusive,
            SortOrder: item.SortOrder,
            Source: item.Source,
            LinkedVendorEntryId: item.LinkedVendorEntryId,
            LinkedVendorTimeRole: item.LinkedVendorTimeRole,
            UpdatedAtUtc: item.UpdatedAtUtc);

    private static EventSheetContactDto MapContact(EventSheetContact contact) =>
        new(
            Id: contact.Id,
            OwnerType: contact.OwnerType,
            RoleLabel: contact.RoleLabel,
            Name: contact.Name,
            Phone: contact.Phone,
            Email: contact.Email,
            Visibility: contact.Visibility,
            SortOrder: contact.SortOrder);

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

    private sealed record VenueActorAuthorization(
        bool Succeeded,
        int StatusCode,
        string? ErrorMessage,
        Guid UserId,
        string ActorRole,
        string DisplayName,
        bool CanWrite)
    {
        public static VenueActorAuthorization Ok(Guid userId, string actorRole, string displayName, bool canWrite) =>
            new(true, StatusCodes.Status200OK, null, userId, actorRole, displayName, canWrite);

        public static VenueActorAuthorization Fail(int statusCode, string errorMessage) =>
            new(false, statusCode, errorMessage, Guid.Empty, string.Empty, string.Empty, false);
    }
}
