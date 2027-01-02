using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed partial class EventSheetCoupleService
{
    private async Task<EventSheetResult<CoupleEventSheetViewDto>> LoadCoupleViewAsync(
        CoupleActorContext auth,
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
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<CoupleEventSheetViewDto>(StatusCodes.Status404NotFound, "Event sheet not found.");
        }

        var (canEdit, lockedReason) = EvaluateCoupleEditState(sheet, _timeProvider.GetUtcNow());
        var (primaryDiagram, additionalDiagrams) = await LoadDiagramsAsync(dbContext, sheet, cancellationToken);

        // Strictly Shared non-deleted timeline items only — ZERO VenueOnly items ever leave the server.
        var timelineItems = sheet.TimelineItems
            .Where(i => !i.IsDeleted && string.Equals(i.Visibility, TimelineVisibilities.Shared, StringComparison.Ordinal))
            .OrderBy(i => i.DayOffset)
            .ThenBy(i => i.StartTimeLocal)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.CreatedAtUtc)
            .Select(i => MapCoupleTimelineItem(i, canEdit))
            .ToList();

        // Strictly couple-visible contacts only — ZERO VenueOnly contacts.
        var contacts = sheet.Contacts
            .Where(c => SheetContactVisibilities.IsVisibleToCouple(c.Visibility))
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => MapCoupleContact(c, canEdit))
            .ToList();

        // Strictly active non-departed vendors with visibility-filtered day-of contact info — ZERO pricing/settlement fields.
        var vendors = sheet.VendorEntries
            .Where(v => !v.IsDeparted)
            .OrderBy(v => v.CategorySnapshot, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.VendorNameSnapshot, StringComparer.OrdinalIgnoreCase)
            .Select(v =>
            {
                var showContact = SheetContactVisibilities.IsVisibleToCouple(v.ContactVisibility);
                return new CoupleVendorSummaryDto(
                    Id: v.Id,
                    VendorName: v.VendorNameSnapshot,
                    Category: v.CategorySnapshot,
                    OfferingName: v.OfferingNameSnapshot,
                    ArrivalDayOffset: v.ArrivalDayOffset,
                    ArrivalLocal: v.ArrivalLocal,
                    SetupReadyDayOffset: v.SetupReadyDayOffset,
                    SetupReadyLocal: v.SetupReadyLocal,
                    TeardownStartDayOffset: v.TeardownStartDayOffset,
                    TeardownStartLocal: v.TeardownStartLocal,
                    DepartureDayOffset: v.DepartureDayOffset,
                    DepartureLocal: v.DepartureLocal,
                    LoadInNotes: v.LoadInNotes,
                    DayOfContactName: showContact ? v.DayOfContactName : null,
                    DayOfContactPhone: showContact ? v.DayOfContactPhone : null,
                    DayOfContactEmail: showContact ? v.DayOfContactEmail : null);
            })
            .ToList();

        return EventSheetResult.Ok(new CoupleEventSheetViewDto(
            SheetId: sheet.Id,
            ReservationId: sheet.ReservationId,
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
            PrimaryDiagram: primaryDiagram,
            AdditionalDiagrams: additionalDiagrams,
            CanEdit: canEdit,
            EditLockedReason: lockedReason,
            AccessMode: auth.AccessMode,
            UpdatedAtUtc: sheet.UpdatedAtUtc,
            TimelineItems: timelineItems,
            Contacts: contacts,
            Vendors: vendors));
    }

    private async Task<EventSheetResult<CoupleTimelineItemDto>> CreateTimelineItemInternalAsync(
        CoupleActorContext auth,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateCoupleTimelineRequest(request);
        if (validationError is not null)
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        var editGuard = GuardCoupleEditable(sheet);
        if (editGuard is not null)
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(editGuard.StatusCode, editGuard.ErrorMessage!);
        }

        var existingSortOrders = await dbContext.EventSheetTimelineItems
            .AsNoTracking()
            .Where(i => i.EventSheetId == sheet!.Id
                        && !i.IsDeleted
                        && i.DayOffset == request.DayOffset
                        && i.StartTimeLocal == request.StartTimeLocal)
            .Select(i => i.SortOrder)
            .ToListAsync(cancellationToken);

        var nextSortOrder = existingSortOrders.Count == 0 ? 0 : existingSortOrders.Max() + 1;
        var nowUtc = _timeProvider.GetUtcNow();

        var item = new EventSheetTimelineItem
        {
            Id = Guid.NewGuid(),
            TenantId = sheet!.TenantId,
            EventSheetId = sheet.Id,
            DayOffset = request.DayOffset,
            StartTimeLocal = request.StartTimeLocal,
            DurationMinutes = request.DurationMinutes,
            Title = request.Title.Trim(),
            Category = request.Category.Trim(),
            OwnerType = TimelineOwnerTypes.Couple,
            OwnerVendorEntryId = null,
            OwnerLabel = NormalizeOptional(request.OwnerLabel, 150) ?? auth.DisplayName,
            Location = NormalizeOptional(request.Location, 150),
            Notes = NormalizeOptional(request.Notes, 2000),
            Visibility = TimelineVisibilities.Shared,
            IsExclusive = request.IsExclusive,
            SortOrder = nextSortOrder,
            Source = TimelineItemSources.Manual,
            CreatedByUserId = auth.UserId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        sheet.UpdatedAtUtc = nowUtc;
        dbContext.EventSheetTimelineItems.Add(item);
        await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = EventSheetActorRoles.Couple,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.TimelineItemAdded,
            EntityType = nameof(EventSheetTimelineItem),
            EntityId = item.Id,
            Summary = $"Couple added timeline item '{item.Title}' at {item.StartTimeLocal:HH:mm} ({item.DurationMinutes} min).",
            NewValue = $"{item.StartTimeLocal:HH:mm} ({item.DurationMinutes}m) - {item.Title}",
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapCoupleTimelineItem(item, canEditSheet: true), StatusCodes.Status201Created);
    }

    private async Task<EventSheetResult<CoupleTimelineItemDto>> UpdateTimelineItemInternalAsync(
        CoupleActorContext auth,
        Guid itemId,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateCoupleTimelineRequest(request);
        if (validationError is not null)
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        var editGuard = GuardCoupleEditable(sheet);
        if (editGuard is not null)
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(editGuard.StatusCode, editGuard.ErrorMessage!);
        }

        var item = await dbContext.EventSheetTimelineItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.EventSheetId == sheet!.Id && !i.IsDeleted, cancellationToken);

        // Never leak existence of VenueOnly items to couple actors.
        if (item is null || string.Equals(item.Visibility, TimelineVisibilities.VenueOnly, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(StatusCodes.Status404NotFound, "Timeline item not found.");
        }

        if (!IsCoupleEditableItem(item))
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(
                StatusCodes.Status403Forbidden,
                "Couples can only edit couple-owned timeline items.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var oldSummary = $"{item.StartTimeLocal:HH:mm} ({item.DurationMinutes}m) - {item.Title}";
        var timingChanged = item.DayOffset != request.DayOffset
            || item.StartTimeLocal != request.StartTimeLocal
            || item.DurationMinutes != request.DurationMinutes
            || item.IsExclusive != request.IsExclusive
            || !string.Equals(item.Location, NormalizeOptional(request.Location, 150), StringComparison.OrdinalIgnoreCase);

        item.DayOffset = request.DayOffset;
        item.StartTimeLocal = request.StartTimeLocal;
        item.DurationMinutes = request.DurationMinutes;
        item.Title = request.Title.Trim();
        item.TitleLocalizationKey = null;
        item.Category = request.Category.Trim();
        item.OwnerType = TimelineOwnerTypes.Couple;
        item.OwnerVendorEntryId = null;
        item.OwnerLabel = NormalizeOptional(request.OwnerLabel, 150) ?? item.OwnerLabel;
        item.Location = NormalizeOptional(request.Location, 150);
        item.Notes = NormalizeOptional(request.Notes, 2000);
        item.Visibility = TimelineVisibilities.Shared;
        item.IsExclusive = request.IsExclusive;
        item.UpdatedAtUtc = nowUtc;
        sheet!.UpdatedAtUtc = nowUtc;

        if (timingChanged)
        {
            await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);
        }

        var newSummary = $"{item.StartTimeLocal:HH:mm} ({item.DurationMinutes}m) - {item.Title}";
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = EventSheetActorRoles.Couple,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.TimelineItemUpdated,
            EntityType = nameof(EventSheetTimelineItem),
            EntityId = item.Id,
            Summary = $"Couple updated timeline item '{item.Title}' ({oldSummary} -> {newSummary}).",
            OldValue = oldSummary,
            NewValue = newSummary,
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapCoupleTimelineItem(item, canEditSheet: true));
    }

    private async Task<EventSheetResult> DeleteTimelineItemInternalAsync(
        CoupleActorContext auth,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        var editGuard = GuardCoupleEditable(sheet);
        if (editGuard is not null)
        {
            return EventSheetResult.Fail(editGuard.StatusCode, editGuard.ErrorMessage!);
        }

        var item = await dbContext.EventSheetTimelineItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.EventSheetId == sheet!.Id && !i.IsDeleted, cancellationToken);

        if (item is null || string.Equals(item.Visibility, TimelineVisibilities.VenueOnly, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Timeline item not found.");
        }

        if (!IsCoupleEditableItem(item))
        {
            return EventSheetResult.Fail(
                StatusCodes.Status403Forbidden,
                "Couples can only remove couple-owned timeline items.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        item.IsDeleted = true;
        item.DeletedAtUtc = nowUtc;
        item.DeletedByUserId = auth.UserId;
        item.UpdatedAtUtc = nowUtc;
        sheet!.UpdatedAtUtc = nowUtc;

        await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = EventSheetActorRoles.Couple,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.TimelineItemDeleted,
            EntityType = nameof(EventSheetTimelineItem),
            EntityId = item.Id,
            Summary = $"Couple removed timeline item '{item.Title}' ({item.StartTimeLocal:HH:mm}).",
            OldValue = $"{item.StartTimeLocal:HH:mm} ({item.DurationMinutes}m) - {item.Title}",
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok();
    }

    private async Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateLayoutNotesInternalAsync(
        CoupleActorContext auth,
        CoupleUpdateLayoutNotesRequest request,
        CancellationToken cancellationToken)
    {
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var sheet = await dbContext.EventSheets
                .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

            var editGuard = GuardCoupleEditable(sheet);
            if (editGuard is not null)
            {
                return EventSheetResult.Fail<CoupleEventSheetViewDto>(editGuard.StatusCode, editGuard.ErrorMessage!);
            }

            var nowUtc = _timeProvider.GetUtcNow();
            var oldNotes = sheet!.LayoutNotes;
            sheet.LayoutNotes = NormalizeOptional(request.LayoutNotes, 4000);
            sheet.HeadTableStageNotes = NormalizeOptional(request.HeadTableStageNotes, 2000);
            sheet.UpdatedAtUtc = nowUtc;

            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorUserId = auth.UserId,
                ActorRole = EventSheetActorRoles.Couple,
                ActorDisplayName = auth.DisplayName,
                ChangeType = EventSheetChangeTypes.LayoutUpdated,
                EntityType = nameof(EventSheet),
                EntityId = sheet.Id,
                Summary = "Couple updated layout wishes and head-table/stage notes.",
                OldValue = oldNotes,
                NewValue = sheet.LayoutNotes,
                TargetVisibility = TimelineVisibilities.Shared,
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await LoadCoupleViewAsync(auth, cancellationToken);
    }

    private async Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateFinalGuestCountInternalAsync(
        CoupleActorContext auth,
        UpdateEventSheetFinalGuestCountRequest request,
        CancellationToken cancellationToken)
    {
        if (request.FinalGuestCount is < 1 or > 10000)
        {
            return EventSheetResult.Fail<CoupleEventSheetViewDto>(
                StatusCodes.Status400BadRequest,
                "FinalGuestCount must be between 1 and 10,000.");
        }

        bool hasActivePerGuestLegs;
        await using (var checkDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var sheetCheck = await checkDb.EventSheets
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

            var editGuard = GuardCoupleEditable(sheetCheck);
            if (editGuard is not null)
            {
                return EventSheetResult.Fail<CoupleEventSheetViewDto>(editGuard.StatusCode, editGuard.ErrorMessage!);
            }

            var perGuestLegs = await checkDb.ReservationVendorLegs
                .AsNoTracking()
                .Where(l => l.ReservationId == auth.ReservationId
                            && l.PricingModelSnapshot == VendorPricingModels.PerGuest
                            && (l.LegStatus == VendorLegStatuses.Confirmed
                                || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation))
                .ToListAsync(cancellationToken);

            hasActivePerGuestLegs = perGuestLegs.Count > 0;

            if (hasActivePerGuestLegs)
            {
                // Enforce per-guest leg final-count deadline for both authenticated customers and signed CoupleEdit links.
                var tenant = await checkDb.Tenants
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == auth.TenantId, cancellationToken);

                var vendorPolicy = VendorCatalogService.ResolveVenuePolicy(tenant?.VendorPolicyJson, _vendorPolicyDefaults);
                var todayLocal = EventSheetTokenUtility.GetVenueLocalDate(
                    _timeProvider.GetUtcNow(),
                    sheetCheck!.VenueTimeZoneId);

                foreach (var leg in perGuestLegs)
                {
                    var deadline = leg.FinalCountDeadlineDate
                        ?? sheetCheck.EventDate.AddDays(-Math.Max(0, vendorPolicy.DefaultFinalCountDeadlineDaysBeforeEvent));
                    if (todayLocal > deadline)
                    {
                        return EventSheetResult.Fail<CoupleEventSheetViewDto>(
                            StatusCodes.Status409Conflict,
                            $"The final guest count deadline ({deadline:yyyy-MM-dd}) for '{leg.OfferingNameSnapshot}' has passed. Please contact the venue.");
                    }
                }
            }
        }

        var delegatedToSettlement = hasActivePerGuestLegs && _vendorSettlementService is not null;
        if (delegatedToSettlement)
        {
            var settlementResult = string.Equals(auth.AccessMode, CoupleAccessModes.AuthenticatedCustomer, StringComparison.Ordinal)
                ? await _vendorSettlementService!.AdjustFinalGuestCountAsCustomerAsync(
                    auth.ReservationId,
                    new UpdateFinalGuestCountRequest(request.FinalGuestCount, request.Reason),
                    cancellationToken)
                : await _vendorSettlementService!.AdjustFinalGuestCountAsAdminAsync(
                    auth.ReservationId,
                    new UpdateFinalGuestCountRequest(request.FinalGuestCount, request.Reason ?? "Updated via Couple Edit Link"),
                    cancellationToken);

            if (!settlementResult.Succeeded)
            {
                return EventSheetResult.Fail<CoupleEventSheetViewDto>(
                    settlementResult.StatusCode,
                    settlementResult.ErrorMessage ?? "Unable to adjust final guest count on per-guest vendor legs.");
            }
        }

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var sheet = await dbContext.EventSheets
                .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

            var editGuard = GuardCoupleEditable(sheet);
            if (editGuard is not null)
            {
                return EventSheetResult.Fail<CoupleEventSheetViewDto>(editGuard.StatusCode, editGuard.ErrorMessage!);
            }

            if (!delegatedToSettlement)
            {
                var reservation = await dbContext.EventReservations
                    .FirstOrDefaultAsync(r => r.Id == auth.ReservationId, cancellationToken);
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
                ActorRole = EventSheetActorRoles.Couple,
                ActorDisplayName = auth.DisplayName,
                ChangeType = EventSheetChangeTypes.FinalGuestCountChanged,
                EntityType = nameof(EventSheet),
                EntityId = sheet.Id,
                Summary = $"Couple changed final guest count from {oldCount?.ToString(CultureInfo.InvariantCulture) ?? "unset"} to {request.FinalGuestCount.ToString(CultureInfo.InvariantCulture)}.",
                OldValue = oldCount?.ToString(CultureInfo.InvariantCulture),
                NewValue = request.FinalGuestCount.ToString(CultureInfo.InvariantCulture),
                TargetVisibility = TimelineVisibilities.Shared,
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await LoadCoupleViewAsync(auth, cancellationToken);
    }

    private async Task<EventSheetResult<CoupleContactDto>> UpsertContactInternalAsync(
        CoupleActorContext auth,
        Guid? contactId,
        CoupleUpsertContactRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateCoupleContactRequest(request);
        if (validationError is not null)
        {
            return EventSheetResult.Fail<CoupleContactDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        var editGuard = GuardCoupleEditable(sheet);
        if (editGuard is not null)
        {
            return EventSheetResult.Fail<CoupleContactDto>(editGuard.StatusCode, editGuard.ErrorMessage!);
        }

        var nowUtc = _timeProvider.GetUtcNow();
        EventSheetContact contact;
        var isNew = !contactId.HasValue || contactId.Value == Guid.Empty;

        if (isNew)
        {
            contact = new EventSheetContact
            {
                Id = Guid.NewGuid(),
                TenantId = sheet!.TenantId,
                EventSheetId = sheet.Id,
                OwnerType = TimelineOwnerTypes.Couple,
                CreatedAtUtc = nowUtc
            };
            dbContext.EventSheetContacts.Add(contact);
        }
        else
        {
            var existing = await dbContext.EventSheetContacts
                .FirstOrDefaultAsync(c => c.Id == contactId!.Value && c.EventSheetId == sheet!.Id, cancellationToken);

            // Never leak existence of VenueOnly contacts.
            if (existing is null || !SheetContactVisibilities.IsVisibleToCouple(existing.Visibility))
            {
                return EventSheetResult.Fail<CoupleContactDto>(StatusCodes.Status404NotFound, "Contact not found.");
            }

            if (!string.Equals(existing.OwnerType, TimelineOwnerTypes.Couple, StringComparison.Ordinal))
            {
                return EventSheetResult.Fail<CoupleContactDto>(
                    StatusCodes.Status403Forbidden,
                    "Couples can only edit couple-owned contacts.");
            }

            contact = existing;
        }

        contact.OwnerType = TimelineOwnerTypes.Couple;
        contact.RoleLabel = request.RoleLabel.Trim();
        contact.Name = request.Name.Trim();
        contact.Phone = NormalizeOptional(request.Phone, 40);
        contact.Email = NormalizeOptional(request.Email, 254);
        contact.Visibility = request.Visibility.Trim();
        contact.SortOrder = Math.Max(0, request.SortOrder);
        contact.UpdatedAtUtc = nowUtc;
        sheet!.UpdatedAtUtc = nowUtc;

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = EventSheetActorRoles.Couple,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.ContactUpdated,
            EntityType = nameof(EventSheetContact),
            EntityId = contact.Id,
            Summary = isNew
                ? $"Couple added contact '{contact.Name}' ({contact.RoleLabel})."
                : $"Couple updated contact '{contact.Name}' ({contact.RoleLabel}).",
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapCoupleContact(contact, canEditSheet: true), isNew ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }

    private async Task<EventSheetResult> DeleteContactInternalAsync(
        CoupleActorContext auth,
        Guid contactId,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        var editGuard = GuardCoupleEditable(sheet);
        if (editGuard is not null)
        {
            return EventSheetResult.Fail(editGuard.StatusCode, editGuard.ErrorMessage!);
        }

        var contact = await dbContext.EventSheetContacts
            .FirstOrDefaultAsync(c => c.Id == contactId && c.EventSheetId == sheet!.Id, cancellationToken);

        if (contact is null || !SheetContactVisibilities.IsVisibleToCouple(contact.Visibility))
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Contact not found.");
        }

        if (!string.Equals(contact.OwnerType, TimelineOwnerTypes.Couple, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail(
                StatusCodes.Status403Forbidden,
                "Couples can only remove couple-owned contacts.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        dbContext.EventSheetContacts.Remove(contact);
        sheet!.UpdatedAtUtc = nowUtc;

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = EventSheetActorRoles.Couple,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.ContactUpdated,
            EntityType = nameof(EventSheetContact),
            EntityId = contact.Id,
            Summary = $"Couple removed contact '{contact.Name}' ({contact.RoleLabel}).",
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok();
    }
}
