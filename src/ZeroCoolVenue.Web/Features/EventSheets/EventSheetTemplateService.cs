using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed class EventSheetTemplateService : IEventSheetTemplateService
{
    private const int MaxNameLength = 150;
    private const int MaxLayoutNotesLength = 2000;
    private const int MaxItemTitleLength = 200;
    private const int MaxItemsPerTemplate = 80;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly IEventSheetService _eventSheetService;
    private readonly TimeProvider _timeProvider;

    public EventSheetTemplateService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IEventSheetService eventSheetService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(eventSheetService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _eventSheetService = eventSheetService;
        _timeProvider = timeProvider;
    }

    public async Task<EventSheetResult<IReadOnlyList<EventSheetTemplateSummaryDto>>> GetTemplatesAsync(
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: false, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<IReadOnlyList<EventSheetTemplateSummaryDto>>(auth.StatusCode, auth.ErrorMessage!);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var templates = await dbContext.EventSheetTemplates
            .AsNoTracking()
            .Include(t => t.Items)
            .Where(t => t.IsActive)
            .OrderByDescending(t => t.IsPlatformSeed)
            .ThenBy(t => t.Name)
            .ToListAsync(cancellationToken);

        var summaries = templates
            .Select(t => new EventSheetTemplateSummaryDto(
                Id: t.Id,
                IsPlatformSeed: t.IsPlatformSeed,
                Name: t.Name,
                NameLocalizationKey: t.NameLocalizationKey,
                EventType: t.EventType,
                DefaultPackageId: t.DefaultPackageId,
                DefaultLayoutNotes: t.DefaultLayoutNotes,
                ItemCount: t.Items.Count,
                CanEdit: auth.CanWrite && !t.IsPlatformSeed,
                UpdatedAtUtc: t.UpdatedAtUtc))
            .ToList();

        return EventSheetResult.Ok<IReadOnlyList<EventSheetTemplateSummaryDto>>(summaries);
    }

    public async Task<EventSheetResult<EventSheetTemplateDetailDto>> GetTemplateAsync(
        Guid templateId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: false, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (templateId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status400BadRequest, "TemplateId is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var template = await dbContext.EventSheetTemplates
            .AsNoTracking()
            .Include(t => t.Items)
            .FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, cancellationToken);

        if (template is null)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status404NotFound, "Event template not found.");
        }

        return EventSheetResult.Ok(MapDetail(template, auth.CanWrite));
    }

    public async Task<EventSheetResult<EventSheetTemplateDetailDto>> CreateVenueTemplateAsync(
        UpsertEventSheetTemplateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        var validationError = ValidateUpsertRequest(request);
        if (validationError is not null)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status400BadRequest, validationError);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        if (request.DefaultPackageId.HasValue)
        {
            var pkgExists = await dbContext.EventPackages
                .AsNoTracking()
                .AnyAsync(p => p.Id == request.DefaultPackageId.Value, cancellationToken);
            if (!pkgExists)
            {
                return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status400BadRequest, "DefaultPackageId does not belong to this venue.");
            }
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var template = new EventSheetTemplate
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            IsPlatformSeed = false,
            Name = request.Name.Trim(),
            NameLocalizationKey = null,
            EventType = request.EventType.Trim(),
            DefaultPackageId = request.DefaultPackageId,
            DefaultLayoutNotes = NormalizeOptional(request.DefaultLayoutNotes, MaxLayoutNotesLength),
            DefaultContactPromptsJson = "[]",
            IsActive = true,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        var items = BuildTemplateItems(template.Id, tenantId, request.Items);
        foreach (var item in items)
        {
            template.Items.Add(item);
        }

        dbContext.EventSheetTemplates.Add(template);
        await dbContext.SaveChangesAsync(cancellationToken);

        return EventSheetResult.Ok(MapDetail(template, canWrite: true), StatusCodes.Status201Created);
    }

    public async Task<EventSheetResult<EventSheetTemplateDetailDto>> UpdateVenueTemplateAsync(
        Guid templateId,
        UpsertEventSheetTemplateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (templateId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status400BadRequest, "TemplateId is required.");
        }

        var validationError = ValidateUpsertRequest(request);
        if (validationError is not null)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status400BadRequest, validationError);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var template = await dbContext.EventSheetTemplates
            .Include(t => t.Items)
            .FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, cancellationToken);

        if (template is null)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status404NotFound, "Event template not found.");
        }

        if (template.IsPlatformSeed || template.TenantId is null)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(
                StatusCodes.Status403Forbidden,
                "Platform seed templates cannot be edited directly. Copy the template to your venue first.");
        }

        if (template.TenantId != tenantId)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status404NotFound, "Event template not found.");
        }

        if (request.DefaultPackageId.HasValue)
        {
            var pkgExists = await dbContext.EventPackages
                .AsNoTracking()
                .AnyAsync(p => p.Id == request.DefaultPackageId.Value, cancellationToken);
            if (!pkgExists)
            {
                return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status400BadRequest, "DefaultPackageId does not belong to this venue.");
            }
        }

        template.Name = request.Name.Trim();
        template.NameLocalizationKey = null;
        template.EventType = request.EventType.Trim();
        template.DefaultPackageId = request.DefaultPackageId;
        template.DefaultLayoutNotes = NormalizeOptional(request.DefaultLayoutNotes, MaxLayoutNotesLength);
        template.UpdatedAtUtc = _timeProvider.GetUtcNow();

        dbContext.EventSheetTemplateItems.RemoveRange(template.Items);
        template.Items.Clear();

        var newItems = BuildTemplateItems(template.Id, tenantId, request.Items);
        dbContext.EventSheetTemplateItems.AddRange(newItems);

        await dbContext.SaveChangesAsync(cancellationToken);

        return EventSheetResult.Ok(MapDetail(template, canWrite: true));
    }

    public async Task<EventSheetResult<EventSheetTemplateDetailDto>> CopyTemplateToVenueAsync(
        Guid sourceTemplateId,
        CopyEventSheetTemplateRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (sourceTemplateId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status400BadRequest, "SourceTemplateId is required.");
        }

        var tenantId = _tenantContext.TenantId!.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var source = await dbContext.EventSheetTemplates
            .AsNoTracking()
            .Include(t => t.Items)
            .FirstOrDefaultAsync(t => t.Id == sourceTemplateId && t.IsActive, cancellationToken);

        if (source is null)
        {
            return EventSheetResult.Fail<EventSheetTemplateDetailDto>(StatusCodes.Status404NotFound, "Source event template not found.");
        }

        var customName = string.IsNullOrWhiteSpace(request?.NewName)
            ? $"{source.Name} (Copy)"
            : request!.NewName!.Trim();
        if (customName.Length > MaxNameLength)
        {
            customName = customName[..MaxNameLength];
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var copy = new EventSheetTemplate
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            IsPlatformSeed = false,
            Name = customName,
            NameLocalizationKey = null,
            EventType = source.EventType,
            DefaultPackageId = source.TenantId == tenantId ? source.DefaultPackageId : null,
            DefaultLayoutNotes = source.DefaultLayoutNotes,
            DefaultContactPromptsJson = source.DefaultContactPromptsJson,
            IsActive = true,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        var orderedSourceItems = source.Items.OrderBy(i => i.SortOrder).ToList();
        for (var i = 0; i < orderedSourceItems.Count; i++)
        {
            var srcItem = orderedSourceItems[i];
            copy.Items.Add(new EventSheetTemplateItem
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                TemplateId = copy.Id,
                AnchorType = srcItem.AnchorType,
                OffsetMinutes = srcItem.OffsetMinutes,
                DurationMinutes = srcItem.DurationMinutes,
                Title = srcItem.Title,
                TitleLocalizationKey = srcItem.TitleLocalizationKey,
                Category = srcItem.Category,
                DefaultOwnerType = srcItem.DefaultOwnerType,
                IsExclusive = srcItem.IsExclusive,
                Visibility = srcItem.Visibility,
                SortOrder = i
            });
        }

        dbContext.EventSheetTemplates.Add(copy);
        await dbContext.SaveChangesAsync(cancellationToken);

        return EventSheetResult.Ok(MapDetail(copy, canWrite: true), StatusCodes.Status201Created);
    }

    public async Task<EventSheetResult> DeleteVenueTemplateAsync(
        Guid templateId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        if (templateId == Guid.Empty)
        {
            return EventSheetResult.Fail(StatusCodes.Status400BadRequest, "TemplateId is required.");
        }

        var tenantId = _tenantContext.TenantId!.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var template = await dbContext.EventSheetTemplates
            .FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, cancellationToken);

        if (template is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Event template not found.");
        }

        if (template.IsPlatformSeed || template.TenantId is null)
        {
            return EventSheetResult.Fail(
                StatusCodes.Status403Forbidden,
                "Platform seed templates cannot be deleted.");
        }

        if (template.TenantId != tenantId)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Event template not found.");
        }

        template.IsActive = false;
        template.UpdatedAtUtc = _timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken);

        return EventSheetResult.Ok(StatusCodes.Status204NoContent);
    }

    public async Task<EventSheetResult<EventSheetDetailDto>> ApplyTemplateToSheetAsync(
        Guid reservationId,
        ApplyEventSheetTemplateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty || request.TemplateId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(StatusCodes.Status400BadRequest, "ReservationId and TemplateId are required.");
        }

        var mode = string.IsNullOrWhiteSpace(request.Mode)
            ? EventSheetTemplateApplyModes.Append
            : request.Mode.Trim();
        if (!EventSheetTemplateApplyModes.IsValid(mode))
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(StatusCodes.Status400BadRequest, "Mode must be 'Append' or 'Replace'.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .Include(s => s.TimelineItems)
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(StatusCodes.Status404NotFound, "Event sheet not found for this reservation.");
        }

        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status409Conflict,
                "Archived event sheets are read-only and cannot be edited.");
        }

        var template = await dbContext.EventSheetTemplates
            .AsNoTracking()
            .Include(t => t.Items)
            .FirstOrDefaultAsync(t => t.Id == request.TemplateId && t.IsActive, cancellationToken);

        if (template is null)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(StatusCodes.Status404NotFound, "Event template not found.");
        }

        var activeItems = sheet.TimelineItems.Where(i => !i.IsDeleted).ToList();
        var isReplace = string.Equals(mode, EventSheetTemplateApplyModes.Replace, StringComparison.Ordinal);

        if (isReplace && activeItems.Count > 0 && !request.ConfirmReplaceExistingItems)
        {
            return EventSheetResult.Fail<EventSheetDetailDto>(
                StatusCodes.Status409Conflict,
                "This event sheet already has timeline items. Confirm replacement to overwrite existing items, or choose Append.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var replacedCount = 0;

        if (isReplace)
        {
            foreach (var existing in activeItems.Where(i => !string.Equals(i.Source, TimelineItemSources.VendorTimeGenerated, StringComparison.Ordinal)))
            {
                existing.IsDeleted = true;
                existing.UpdatedAtUtc = nowUtc;
                replacedCount++;
            }
        }

        var eventStartAnchor = request.EventStartLocal ?? ResolveDefaultEventStart(sheet.RentalStartLocal, sheet.RentalEndLocal);
        var nextSortOrder = isReplace
            ? 0
            : (activeItems.Count == 0 ? 0 : activeItems.Max(i => i.SortOrder) + 1);

        var orderedTemplateItems = template.Items.OrderBy(i => i.SortOrder).ToList();
        foreach (var tplItem in orderedTemplateItems)
        {
            var (dayOffset, startLocal) = ResolveAnchorTime(
                tplItem.AnchorType,
                tplItem.OffsetMinutes,
                sheet.RentalStartLocal,
                eventStartAnchor,
                sheet.RentalEndLocal);

            var newItem = new EventSheetTimelineItem
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                DayOffset = dayOffset,
                StartTimeLocal = startLocal,
                DurationMinutes = Math.Clamp(tplItem.DurationMinutes, 1, 1440),
                Title = tplItem.Title,
                TitleLocalizationKey = tplItem.TitleLocalizationKey,
                Category = tplItem.Category,
                OwnerType = tplItem.DefaultOwnerType,
                Visibility = tplItem.Visibility,
                IsExclusive = tplItem.IsExclusive,
                SortOrder = nextSortOrder++,
                Source = TimelineItemSources.Template,
                IsDeleted = false,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };

            dbContext.EventSheetTimelineItems.Add(newItem);
        }

        var previousTemplateName = sheet.AppliedTemplateNameSnapshot;
        sheet.AppliedTemplateId = template.Id;
        sheet.AppliedTemplateNameSnapshot = template.Name;
        if (string.IsNullOrWhiteSpace(sheet.LayoutNotes) && !string.IsNullOrWhiteSpace(template.DefaultLayoutNotes))
        {
            sheet.LayoutNotes = template.DefaultLayoutNotes;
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
            ChangeType = EventSheetChangeTypes.TemplateApplied,
            EntityType = "EventSheet",
            EntityId = sheet.Id,
            Summary = $"Applied template '{template.Name}' ({mode}, {orderedTemplateItems.Count} items added, {replacedCount} replaced).",
            OldValue = JsonSerializer.Serialize(new { AppliedTemplateName = previousTemplateName, ExistingItemCount = activeItems.Count }),
            NewValue = JsonSerializer.Serialize(new { AppliedTemplateId = template.Id, AppliedTemplateName = template.Name, Mode = mode, AddedCount = orderedTemplateItems.Count, ReplacedCount = replacedCount }),
            TargetVisibility = TimelineVisibilities.Shared,
            CreatedAtUtc = nowUtc
        });

        var activeAcks = await dbContext.EventSheetWarningAcks
            .Where(a => a.EventSheetId == sheet.Id && a.IsActive)
            .ToListAsync(cancellationToken);
        foreach (var ack in activeAcks)
        {
            ack.IsActive = false;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return await _eventSheetService.GetVenueSheetByReservationAsync(reservationId, cancellationToken);
    }

    internal static (int DayOffset, TimeOnly StartTimeLocal) ResolveAnchorTime(
        string anchorType,
        int offsetMinutes,
        TimeOnly rentalStart,
        TimeOnly eventStart,
        TimeOnly rentalEnd)
    {
        var anchor = anchorType switch
        {
            TemplateAnchorTypes.RentalStart => rentalStart,
            TemplateAnchorTypes.RentalEnd => rentalEnd,
            _ => eventStart
        };

        var anchorTotalMinutes = (anchor.Hour * 60) + anchor.Minute;
        var shifted = anchorTotalMinutes + offsetMinutes;

        var dayOffset = (int)Math.Floor(shifted / 1440.0);
        dayOffset = Math.Clamp(dayOffset, -1, 1);

        var minuteOfDay = ((shifted % 1440) + 1440) % 1440;
        var startLocal = new TimeOnly(minuteOfDay / 60, minuteOfDay % 60);
        return (dayOffset, startLocal);
    }

    private static TimeOnly ResolveDefaultEventStart(TimeOnly rentalStart, TimeOnly rentalEnd)
    {
        var startMin = (rentalStart.Hour * 60) + rentalStart.Minute;
        var endMin = (rentalEnd.Hour * 60) + rentalEnd.Minute;
        if (endMin > startMin)
        {
            var mid = startMin + Math.Min(360, (endMin - startMin) / 2);
            var clamped = Math.Clamp(mid, 0, 1439);
            return new TimeOnly(clamped / 60, clamped % 60);
        }

        return new TimeOnly(16, 0);
    }

    private static string? ValidateUpsertRequest(UpsertEventSheetTemplateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return "Template name is required.";
        }

        if (request.Name.Trim().Length > MaxNameLength)
        {
            return $"Template name cannot exceed {MaxNameLength} characters.";
        }

        if (!EventTemplateTypes.IsValid(request.EventType))
        {
            return "Invalid event template type.";
        }

        if (request.Items is null)
        {
            return "Template items list is required.";
        }

        if (request.Items.Count > MaxItemsPerTemplate)
        {
            return $"A template cannot exceed {MaxItemsPerTemplate} timeline items.";
        }

        foreach (var item in request.Items)
        {
            if (string.IsNullOrWhiteSpace(item.Title))
            {
                return "Every template timeline item must have a title.";
            }

            if (item.Title.Trim().Length > MaxItemTitleLength)
            {
                return $"Template item title cannot exceed {MaxItemTitleLength} characters.";
            }

            if (!TemplateAnchorTypes.IsValid(item.AnchorType))
            {
                return $"Invalid anchor type '{item.AnchorType}'.";
            }

            if (item.OffsetMinutes < -1440 || item.OffsetMinutes > 1440)
            {
                return "OffsetMinutes must be between -1440 and 1440.";
            }

            if (item.DurationMinutes <= 0 || item.DurationMinutes > 1440)
            {
                return "DurationMinutes must be between 1 and 1440.";
            }

            if (!TimelineCategories.IsValid(item.Category))
            {
                return $"Invalid category '{item.Category}'.";
            }

            if (!TimelineOwnerTypes.IsValid(item.DefaultOwnerType))
            {
                return $"Invalid owner type '{item.DefaultOwnerType}'.";
            }

            if (!TimelineVisibilities.IsValid(item.Visibility))
            {
                return $"Invalid visibility '{item.Visibility}'.";
            }
        }

        return null;
    }

    private static List<EventSheetTemplateItem> BuildTemplateItems(
        Guid templateId,
        Guid tenantId,
        IReadOnlyList<UpsertEventSheetTemplateItemRequest> items)
    {
        var result = new List<EventSheetTemplateItem>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            result.Add(new EventSheetTemplateItem
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                TemplateId = templateId,
                AnchorType = item.AnchorType.Trim(),
                OffsetMinutes = item.OffsetMinutes,
                DurationMinutes = item.DurationMinutes,
                Title = item.Title.Trim(),
                TitleLocalizationKey = null,
                Category = item.Category.Trim(),
                DefaultOwnerType = item.DefaultOwnerType.Trim(),
                IsExclusive = item.IsExclusive,
                Visibility = item.Visibility.Trim(),
                SortOrder = i
            });
        }

        return result;
    }

    private static EventSheetTemplateDetailDto MapDetail(EventSheetTemplate template, bool canWrite) =>
        new(
            Id: template.Id,
            IsPlatformSeed: template.IsPlatformSeed,
            Name: template.Name,
            NameLocalizationKey: template.NameLocalizationKey,
            EventType: template.EventType,
            DefaultPackageId: template.DefaultPackageId,
            DefaultLayoutNotes: template.DefaultLayoutNotes,
            CanEdit: canWrite && !template.IsPlatformSeed,
            CreatedAtUtc: template.CreatedAtUtc,
            UpdatedAtUtc: template.UpdatedAtUtc,
            Items: template.Items
                .OrderBy(i => i.SortOrder)
                .Select(i => new EventSheetTemplateItemDto(
                    Id: i.Id,
                    AnchorType: i.AnchorType,
                    OffsetMinutes: i.OffsetMinutes,
                    DurationMinutes: i.DurationMinutes,
                    Title: i.Title,
                    TitleLocalizationKey: i.TitleLocalizationKey,
                    Category: i.Category,
                    DefaultOwnerType: i.DefaultOwnerType,
                    IsExclusive: i.IsExclusive,
                    Visibility: i.Visibility,
                    SortOrder: i.SortOrder))
                .ToList());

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
        var tenantId = _tenantContext.TenantId.Value;
        var displayName = !string.IsNullOrWhiteSpace(_currentUserService.FullName)
            ? _currentUserService.FullName.Trim()
            : (!string.IsNullOrWhiteSpace(_currentUserService.Email) ? _currentUserService.Email.Trim() : "Venue Staff");

        if (_currentUserService.Roles.Contains(AppRoles.Administrator, StringComparer.Ordinal)
            && !_currentUserService.TenantId.HasValue)
        {
            return VenueActorAuthorization.Ok(userId, EventSheetActorRoles.PlatformAdmin, displayName, canWrite: true);
        }

        var effectiveRole = await _membershipService.GetEffectiveRoleAsync(userId, tenantId, cancellationToken);
        if (!VenueMembershipRoles.CanRead(effectiveRole))
        {
            return VenueActorAuthorization.Fail(StatusCodes.Status403Forbidden, "You do not have access to this venue.");
        }

        var canWrite = VenueMembershipRoles.CanWrite(effectiveRole);
        if (requireWrite && !canWrite)
        {
            return VenueActorAuthorization.Fail(
                StatusCodes.Status403Forbidden,
                "Read-only venue staff cannot modify or apply event templates.");
        }

        var actorRole = VenueMembershipRoles.IsOwner(effectiveRole)
            ? EventSheetActorRoles.VenueOwner
            : (canWrite ? EventSheetActorRoles.VenueManager : EventSheetActorRoles.VenueReadOnly);

        return VenueActorAuthorization.Ok(userId, actorRole, displayName, canWrite);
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
        string DisplayName,
        bool CanWrite)
    {
        public static VenueActorAuthorization Ok(Guid userId, string actorRole, string displayName, bool canWrite) =>
            new(true, StatusCodes.Status200OK, null, userId, actorRole, displayName, canWrite);

        public static VenueActorAuthorization Fail(int statusCode, string errorMessage) =>
            new(false, statusCode, errorMessage, Guid.Empty, string.Empty, string.Empty, false);
    }
}
