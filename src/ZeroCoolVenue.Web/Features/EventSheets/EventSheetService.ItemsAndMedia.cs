using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed partial class EventSheetService
{
    public async Task<EventSheetResult<EventSheetTimelineItemDto>> CreateTimelineItemAsync(
        Guid reservationId,
        UpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        var validationError = ValidateTimelineItemRequest(request);
        if (validationError is not null)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(guardError.StatusCode, guardError.ErrorMessage!);
        }

        if (request.OwnerVendorEntryId.HasValue)
        {
            var validVendor = await dbContext.EventSheetVendorEntries
                .AsNoTracking()
                .AnyAsync(v => v.Id == request.OwnerVendorEntryId.Value && v.EventSheetId == sheet!.Id, cancellationToken);
            if (!validVendor)
            {
                return EventSheetResult.Fail<EventSheetTimelineItemDto>(
                    StatusCodes.Status400BadRequest,
                    "OwnerVendorEntryId does not belong to this event sheet.");
            }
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
            OwnerType = request.OwnerType.Trim(),
            OwnerVendorEntryId = request.OwnerVendorEntryId,
            OwnerLabel = NormalizeOptional(request.OwnerLabel, 150),
            Location = NormalizeOptional(request.Location, 150),
            Notes = NormalizeOptional(request.Notes, 2000),
            Visibility = request.Visibility.Trim(),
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
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.TimelineItemAdded,
            EntityType = nameof(EventSheetTimelineItem),
            EntityId = item.Id,
            Summary = $"Added timeline item '{item.Title}' at {item.StartTimeLocal:HH:mm} ({item.DurationMinutes} min).",
            NewValue = $"{item.StartTimeLocal:HH:mm} ({item.DurationMinutes}m) - {item.Title}",
            TargetVisibility = item.Visibility,
            AffectedVendorEntryId = item.OwnerVendorEntryId,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapTimelineItem(item), StatusCodes.Status201Created);
    }

    public async Task<EventSheetResult<EventSheetTimelineItemDto>> UpdateTimelineItemAsync(
        Guid reservationId,
        Guid itemId,
        UpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        var validationError = ValidateTimelineItemRequest(request);
        if (validationError is not null)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(guardError.StatusCode, guardError.ErrorMessage!);
        }

        var item = await dbContext.EventSheetTimelineItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.EventSheetId == sheet!.Id && !i.IsDeleted, cancellationToken);

        if (item is null)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(StatusCodes.Status404NotFound, "Timeline item not found.");
        }

        if (request.OwnerVendorEntryId.HasValue)
        {
            var validVendor = await dbContext.EventSheetVendorEntries
                .AsNoTracking()
                .AnyAsync(v => v.Id == request.OwnerVendorEntryId.Value && v.EventSheetId == sheet!.Id, cancellationToken);
            if (!validVendor)
            {
                return EventSheetResult.Fail<EventSheetTimelineItemDto>(
                    StatusCodes.Status400BadRequest,
                    "OwnerVendorEntryId does not belong to this event sheet.");
            }
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var oldSummary = $"{item.StartTimeLocal:HH:mm} ({item.DurationMinutes}m) - {item.Title}";
        var previousVisibility = item.Visibility;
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
        item.OwnerType = request.OwnerType.Trim();
        item.OwnerVendorEntryId = request.OwnerVendorEntryId;
        item.OwnerLabel = NormalizeOptional(request.OwnerLabel, 150);
        item.Location = NormalizeOptional(request.Location, 150);
        item.Notes = NormalizeOptional(request.Notes, 2000);
        item.Visibility = request.Visibility.Trim();
        item.IsExclusive = request.IsExclusive;
        item.UpdatedAtUtc = nowUtc;
        sheet!.UpdatedAtUtc = nowUtc;

        await EventSheetVendorSync.SyncReverseFromTimelineItemUpdateAsync(
            dbContext, item, nowUtc, cancellationToken);

        if (timingChanged)
        {
            await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);
        }

        var newSummary = $"{item.StartTimeLocal:HH:mm} ({item.DurationMinutes}m) - {item.Title}";
        var logVisibility = string.Equals(item.Visibility, TimelineVisibilities.VenueOnly, StringComparison.Ordinal)
            && string.Equals(previousVisibility, TimelineVisibilities.VenueOnly, StringComparison.Ordinal)
            ? TimelineVisibilities.VenueOnly
            : TimelineVisibilities.Shared;

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.TimelineItemUpdated,
            EntityType = nameof(EventSheetTimelineItem),
            EntityId = item.Id,
            Summary = $"Updated timeline item '{item.Title}' ({oldSummary} -> {newSummary}).",
            OldValue = oldSummary,
            NewValue = newSummary,
            TargetVisibility = logVisibility,
            AffectedVendorEntryId = item.OwnerVendorEntryId ?? item.LinkedVendorEntryId,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapTimelineItem(item));
    }

    public async Task<EventSheetResult<EventSheetTimelineItemDto>> DuplicateTimelineItemAsync(
        Guid reservationId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(guardError.StatusCode, guardError.ErrorMessage!);
        }

        var source = await dbContext.EventSheetTimelineItems
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == itemId && i.EventSheetId == sheet!.Id && !i.IsDeleted, cancellationToken);

        if (source is null)
        {
            return EventSheetResult.Fail<EventSheetTimelineItemDto>(StatusCodes.Status404NotFound, "Timeline item not found.");
        }

        var existingSortOrders = await dbContext.EventSheetTimelineItems
            .AsNoTracking()
            .Where(i => i.EventSheetId == sheet!.Id
                        && !i.IsDeleted
                        && i.DayOffset == source.DayOffset
                        && i.StartTimeLocal == source.StartTimeLocal)
            .Select(i => i.SortOrder)
            .ToListAsync(cancellationToken);

        var nextSortOrder = existingSortOrders.Count == 0 ? 0 : existingSortOrders.Max() + 1;
        var nowUtc = _timeProvider.GetUtcNow();

        var clone = new EventSheetTimelineItem
        {
            Id = Guid.NewGuid(),
            TenantId = sheet!.TenantId,
            EventSheetId = sheet.Id,
            DayOffset = source.DayOffset,
            StartTimeLocal = source.StartTimeLocal,
            DurationMinutes = source.DurationMinutes,
            Title = source.Title,
            TitleLocalizationKey = source.TitleLocalizationKey,
            Category = source.Category,
            OwnerType = source.OwnerType,
            OwnerVendorEntryId = source.OwnerVendorEntryId,
            OwnerLabel = source.OwnerLabel,
            Location = source.Location,
            Notes = source.Notes,
            Visibility = source.Visibility,
            IsExclusive = source.IsExclusive,
            SortOrder = nextSortOrder,
            Source = TimelineItemSources.Manual,
            LinkedVendorEntryId = null,
            LinkedVendorTimeRole = null,
            CreatedByUserId = auth.UserId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        sheet.UpdatedAtUtc = nowUtc;
        dbContext.EventSheetTimelineItems.Add(clone);
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.TimelineItemAdded,
            EntityType = nameof(EventSheetTimelineItem),
            EntityId = clone.Id,
            Summary = $"Duplicated timeline item '{clone.Title}' at {clone.StartTimeLocal:HH:mm}.",
            NewValue = $"{clone.StartTimeLocal:HH:mm} ({clone.DurationMinutes}m) - {clone.Title}",
            TargetVisibility = clone.Visibility,
            AffectedVendorEntryId = clone.OwnerVendorEntryId,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapTimelineItem(clone), StatusCodes.Status201Created);
    }

    public async Task<EventSheetResult<EventSheetDetailDto>> ReorderTimelineItemAsync(
        Guid reservationId,
        Guid itemId,
        ReorderTimelineItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        var dir = request.Direction?.Trim();
        var moveUp = string.Equals(dir, "Up", StringComparison.OrdinalIgnoreCase);
        var moveDown = string.Equals(dir, "Down", StringComparison.OrdinalIgnoreCase);
        if (!moveUp && !moveDown)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status400BadRequest,
                "Direction must be 'Up' or 'Down'.");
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

            var target = await dbContext.EventSheetTimelineItems
                .FirstOrDefaultAsync(i => i.Id == itemId && i.EventSheetId == sheet!.Id && !i.IsDeleted, cancellationToken);

            if (target is null)
            {
                return EventSheetResult.Fail<EventSheetDetailDto>(StatusCodes.Status404NotFound, "Timeline item not found.");
            }

            var siblings = await dbContext.EventSheetTimelineItems
                .Where(i => i.EventSheetId == sheet!.Id
                            && !i.IsDeleted
                            && i.DayOffset == target.DayOffset
                            && i.StartTimeLocal == target.StartTimeLocal)
                .ToListAsync(cancellationToken);

            var ordered = siblings
                .OrderBy(i => i.SortOrder)
                .ThenBy(i => i.CreatedAtUtc)
                .ThenBy(i => i.Id)
                .ToList();

            for (var idx = 0; idx < ordered.Count; idx++)
            {
                ordered[idx].SortOrder = idx;
            }

            var currentIndex = ordered.FindIndex(i => i.Id == target.Id);
            var swapIndex = moveUp ? currentIndex - 1 : currentIndex + 1;
            if (currentIndex >= 0 && swapIndex >= 0 && swapIndex < ordered.Count)
            {
                var nowUtc = _timeProvider.GetUtcNow();
                (ordered[currentIndex].SortOrder, ordered[swapIndex].SortOrder) =
                    (ordered[swapIndex].SortOrder, ordered[currentIndex].SortOrder);
                ordered[currentIndex].UpdatedAtUtc = nowUtc;
                ordered[swapIndex].UpdatedAtUtc = nowUtc;
                sheet!.UpdatedAtUtc = nowUtc;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        return await LoadDetailDtoAsync(reservationId, auth.CanWrite, cancellationToken);
    }

    public async Task<EventSheetResult> DeleteTimelineItemAsync(
        Guid reservationId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail(guardError.StatusCode, guardError.ErrorMessage!);
        }

        var item = await dbContext.EventSheetTimelineItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.EventSheetId == sheet!.Id && !i.IsDeleted, cancellationToken);

        if (item is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Timeline item not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        item.IsDeleted = true;
        item.DeletedAtUtc = nowUtc;
        item.DeletedByUserId = auth.UserId;
        item.UpdatedAtUtc = nowUtc;
        sheet!.UpdatedAtUtc = nowUtc;

        await EventSheetVendorSync.SyncReverseFromTimelineItemDeleteAsync(
            dbContext, item, nowUtc, cancellationToken);

        await InvalidateWarningAcksAsync(dbContext, sheet.Id, cancellationToken);

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.TimelineItemDeleted,
            EntityType = nameof(EventSheetTimelineItem),
            EntityId = item.Id,
            Summary = $"Removed timeline item '{item.Title}' ({item.StartTimeLocal:HH:mm}).",
            OldValue = $"{item.StartTimeLocal:HH:mm} ({item.DurationMinutes}m) - {item.Title}",
            TargetVisibility = item.Visibility,
            AffectedVendorEntryId = item.OwnerVendorEntryId ?? item.LinkedVendorEntryId,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok();
    }

    public async Task<EventSheetResult<EventSheetContactDto>> UpsertContactAsync(
        Guid reservationId,
        Guid? contactId,
        UpsertSheetContactRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetContactDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        var validationError = ValidateContactRequest(request);
        if (validationError is not null)
        {
            return EventSheetResult.Fail<EventSheetContactDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail<EventSheetContactDto>(guardError.StatusCode, guardError.ErrorMessage!);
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
                CreatedAtUtc = nowUtc
            };
            dbContext.EventSheetContacts.Add(contact);
        }
        else
        {
            var existing = await dbContext.EventSheetContacts
                .FirstOrDefaultAsync(c => c.Id == contactId!.Value && c.EventSheetId == sheet!.Id, cancellationToken);
            if (existing is null)
            {
                return EventSheetResult.Fail<EventSheetContactDto>(StatusCodes.Status404NotFound, "Contact not found.");
            }

            contact = existing;
        }

        contact.OwnerType = request.OwnerType.Trim();
        contact.RoleLabel = request.RoleLabel.Trim();
        contact.Name = request.Name.Trim();
        contact.Phone = NormalizeOptional(request.Phone, 40);
        contact.Email = NormalizeOptional(request.Email, 254);
        contact.Visibility = request.Visibility.Trim();
        contact.SortOrder = Math.Max(0, request.SortOrder);
        contact.UpdatedAtUtc = nowUtc;
        sheet!.UpdatedAtUtc = nowUtc;

        var logVisibility = string.Equals(contact.Visibility, SheetContactVisibilities.VenueOnly, StringComparison.Ordinal)
            ? TimelineVisibilities.VenueOnly
            : TimelineVisibilities.Shared;

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.ContactUpdated,
            EntityType = nameof(EventSheetContact),
            EntityId = contact.Id,
            Summary = isNew
                ? $"Added contact '{contact.Name}' ({contact.RoleLabel})."
                : $"Updated contact '{contact.Name}' ({contact.RoleLabel}).",
            TargetVisibility = logVisibility,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok(MapContact(contact), isNew ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }

    public async Task<EventSheetResult> DeleteContactAsync(
        Guid reservationId,
        Guid contactId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        var guardError = GuardEditableSheet(sheet);
        if (guardError is not null)
        {
            return EventSheetResult.Fail(guardError.StatusCode, guardError.ErrorMessage!);
        }

        var contact = await dbContext.EventSheetContacts
            .FirstOrDefaultAsync(c => c.Id == contactId && c.EventSheetId == sheet!.Id, cancellationToken);

        if (contact is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Contact not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var logVisibility = string.Equals(contact.Visibility, SheetContactVisibilities.VenueOnly, StringComparison.Ordinal)
            ? TimelineVisibilities.VenueOnly
            : TimelineVisibilities.Shared;

        dbContext.EventSheetContacts.Remove(contact);
        sheet!.UpdatedAtUtc = nowUtc;

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.ContactUpdated,
            EntityType = nameof(EventSheetContact),
            EntityId = contact.Id,
            Summary = $"Removed contact '{contact.Name}' ({contact.RoleLabel}).",
            TargetVisibility = logVisibility,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return EventSheetResult.Ok();
    }

    public async Task<EventSheetResult<EventSheetDetailDto>> UploadDiagramAsync(
        Guid reservationId,
        UploadSheetDiagramRequest request,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(content);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (string.IsNullOrWhiteSpace(request.FileName) || request.FileSizeBytes <= 0)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status400BadRequest,
                "A non-empty diagram image file is required.");
        }

        if (!request.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status400BadRequest,
                "Layout diagrams must be image files (JPEG, PNG, WebP, or AVIF).");
        }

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

            if (!request.IsPrimary)
            {
                var currentAdditional = DeserializeAdditionalDiagrams(sheetCheck!.AdditionalDiagramsJson);
                var maxAdditional = Math.Max(0, _policyOptions.MaxAdditionalDiagrams);
                if (currentAdditional.Count >= maxAdditional)
                {
                    return EventSheetResult.Fail<EventSheetDetailDto>(
                        StatusCodes.Status400BadRequest,
                        $"At most {maxAdditional} supplemental layout images can be attached in addition to the primary diagram.");
                }
            }
        }

        var caption = NormalizeOptional(request.Caption, 300);
        var uploadResult = await _galleryMediaService.UploadMediaAsync(
            new UploadGalleryMediaRequest(
                Title: caption ?? Path.GetFileNameWithoutExtension(request.FileName),
                Category: "EventSheet",
                AltText: caption ?? "Event layout diagram",
                FileName: request.FileName,
                ContentType: request.ContentType,
                FileSizeBytes: request.FileSizeBytes,
                SortOrder: 0,
                IsPublished: false,
                UsageScope: MediaUsageScopes.EventSheet),
            content,
            cancellationToken);

        if (!uploadResult.Succeeded || uploadResult.Value is null)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                uploadResult.StatusCode,
                uploadResult.ErrorMessage ?? "Failed to upload layout diagram.");
        }

        Guid? replacedPrimaryMediaId = null;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var sheet = await dbContext.EventSheets
                .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

            var guardError = GuardEditableSheet(sheet);
            if (guardError is not null)
            {
                await _galleryMediaService.DeleteMediaAsync(uploadResult.Value.Id, cancellationToken);
                return EventSheetResult.Fail<EventSheetDetailDto>(guardError.StatusCode, guardError.ErrorMessage!);
            }

            var nowUtc = _timeProvider.GetUtcNow();
            if (request.IsPrimary)
            {
                replacedPrimaryMediaId = sheet!.DiagramMediaId;
                sheet.DiagramMediaId = uploadResult.Value.Id;
                sheet.DiagramCaption = caption;
            }
            else
            {
                var additional = DeserializeAdditionalDiagrams(sheet!.AdditionalDiagramsJson);
                var maxAdditional = Math.Max(0, _policyOptions.MaxAdditionalDiagrams);
                if (additional.Count >= maxAdditional)
                {
                    await _galleryMediaService.DeleteMediaAsync(uploadResult.Value.Id, cancellationToken);
                    return EventSheetResult.Fail<EventSheetDetailDto>(
                        StatusCodes.Status400BadRequest,
                        $"At most {maxAdditional} supplemental layout images can be attached in addition to the primary diagram.");
                }

                additional.Add(new StoredAdditionalDiagram(uploadResult.Value.Id, caption));
                sheet.AdditionalDiagramsJson = JsonSerializer.Serialize(additional);
            }

            sheet.UpdatedAtUtc = nowUtc;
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
                Summary = request.IsPrimary
                    ? "Uploaded primary layout diagram."
                    : "Uploaded supplemental layout diagram.",
                TargetVisibility = TimelineVisibilities.Shared,
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (replacedPrimaryMediaId.HasValue && replacedPrimaryMediaId.Value != uploadResult.Value.Id)
        {
            await _galleryMediaService.DeleteMediaAsync(replacedPrimaryMediaId.Value, cancellationToken);
        }

        return await LoadDetailDtoAsync(reservationId, auth.CanWrite, cancellationToken);
    }

    public async Task<EventSheetResult<EventSheetDetailDto>> RemoveDiagramAsync(
        Guid reservationId,
        Guid mediaId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (mediaId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(StatusCodes.Status400BadRequest, "MediaId is required.");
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

            var removed = false;
            if (sheet!.DiagramMediaId == mediaId)
            {
                sheet.DiagramMediaId = null;
                sheet.DiagramCaption = null;
                removed = true;
            }
            else
            {
                var additional = DeserializeAdditionalDiagrams(sheet.AdditionalDiagramsJson);
                var countBefore = additional.Count;
                additional.RemoveAll(d => d.MediaId == mediaId);
                if (additional.Count != countBefore)
                {
                    sheet.AdditionalDiagramsJson = JsonSerializer.Serialize(additional);
                    removed = true;
                }
            }

            if (!removed)
            {
                return EventSheetResult.Fail<EventSheetDetailDto>(
                    StatusCodes.Status404NotFound,
                    "Layout diagram not found on this event sheet.");
            }

            var nowUtc = _timeProvider.GetUtcNow();
            sheet.UpdatedAtUtc = nowUtc;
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
                Summary = "Removed layout diagram image.",
                TargetVisibility = TimelineVisibilities.Shared,
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await _galleryMediaService.DeleteMediaAsync(mediaId, cancellationToken);
        return await LoadDetailDtoAsync(reservationId, auth.CanWrite, cancellationToken);
    }

    private static string? ValidateTimelineItemRequest(UpsertTimelineItemRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 200)
        {
            return "Timeline item title must be between 1 and 200 characters.";
        }

        if (request.DurationMinutes is < 5 or > 1440)
        {
            return "DurationMinutes must be between 5 and 1440.";
        }

        if (request.DayOffset is < -7 or > 7)
        {
            return "DayOffset must be between -7 and 7.";
        }

        if (!TimelineCategories.IsValid(request.Category))
        {
            return $"Invalid timeline category '{request.Category}'.";
        }

        if (!TimelineOwnerTypes.IsValid(request.OwnerType))
        {
            return $"Invalid owner type '{request.OwnerType}'.";
        }

        if (!TimelineVisibilities.IsValid(request.Visibility))
        {
            return $"Invalid visibility '{request.Visibility}'.";
        }

        return null;
    }

    private static string? ValidateContactRequest(UpsertSheetContactRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150)
        {
            return "Contact name must be between 1 and 150 characters.";
        }

        if (string.IsNullOrWhiteSpace(request.RoleLabel) || request.RoleLabel.Trim().Length > 100)
        {
            return "Contact role label must be between 1 and 100 characters.";
        }

        if (!TimelineOwnerTypes.IsValid(request.OwnerType))
        {
            return $"Invalid contact owner type '{request.OwnerType}'.";
        }

        if (!SheetContactVisibilities.IsValid(request.Visibility))
        {
            return $"Invalid contact visibility '{request.Visibility}'.";
        }

        return null;
    }
}
