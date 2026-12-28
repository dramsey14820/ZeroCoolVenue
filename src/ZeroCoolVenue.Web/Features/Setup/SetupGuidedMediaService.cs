using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupGuidedMediaService : ISetupGuidedMediaService
{
    private const int MaxNameLength = 200;
    private const int MaxShortDescriptionLength = 600;
    private const int MaxEmailLength = 254;
    private const int MaxPhoneLength = 40;
    private const int MaxAddressLength = 200;
    private const int MaxCityStateZipLength = 150;
    private const int MaxTimeZoneLength = 100;
    private const int MaxBusinessHoursLength = 200;
    private const int MaxGuestCapacityValue = 100000;
    private const int MaxTitleLength = 150;
    private const int MaxAltTextLength = 250;

    private static readonly EmailAddressAttribute EmailValidator = new();

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly IGalleryMediaService _galleryMediaService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupGuidedMediaService> _logger;

    public SetupGuidedMediaService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IGalleryMediaService galleryMediaService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<SetupGuidedMediaService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(galleryMediaService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _galleryMediaService = galleryMediaService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SetupVenueBasicsDto>> GetVenueBasicsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupVenueBasicsDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<SetupVenueBasicsDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);

        var (canEdit, _) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        return SetupResult.Ok(MapBasics(tenant, canEdit, progress?.UpdatedAtUtc));
    }

    public async Task<SetupResult<SetupVenueBasicsDto>> SaveVenueBasicsAsync(
        UpdateSetupVenueBasicsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupVenueBasicsDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupVenueBasicsDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update venue basics for this venue.");
        }

        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            return SetupResult.Fail<SetupVenueBasicsDto>(
                StatusCodes.Status400BadRequest,
                "Venue name is required.");
        }

        if (name.Length > MaxNameLength)
        {
            return SetupResult.Fail<SetupVenueBasicsDto>(
                StatusCodes.Status400BadRequest,
                $"Venue name cannot exceed {MaxNameLength} characters.");
        }

        var contactEmail = request.ContactEmail?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(contactEmail))
        {
            if (contactEmail.Length > MaxEmailLength || !EmailValidator.IsValid(contactEmail))
            {
                return SetupResult.Fail<SetupVenueBasicsDto>(
                    StatusCodes.Status400BadRequest,
                    "Please enter a valid contact email address.");
            }
        }

        var timeZoneId = string.IsNullOrWhiteSpace(request.TimeZoneId)
            ? string.Empty
            : request.TimeZoneId.Trim();
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            if (timeZoneId.Length > MaxTimeZoneLength || !IsValidTimeZone(timeZoneId))
            {
                return SetupResult.Fail<SetupVenueBasicsDto>(
                    StatusCodes.Status400BadRequest,
                    "Please select a valid timezone.");
            }
        }

        if (request.MaxGuestCapacity.HasValue
            && (request.MaxGuestCapacity.Value <= 0 || request.MaxGuestCapacity.Value > MaxGuestCapacityValue))
        {
            return SetupResult.Fail<SetupVenueBasicsDto>(
                StatusCodes.Status400BadRequest,
                $"Guest capacity must be between 1 and {MaxGuestCapacityValue:N0}.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<SetupVenueBasicsDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();

        tenant.Name = name;
        tenant.ShortDescription = NormalizeOptional(request.ShortDescription, MaxShortDescriptionLength);
        tenant.ContactEmail = contactEmail;
        tenant.ContactPhone = NormalizeRequiredString(request.ContactPhone, MaxPhoneLength);
        tenant.AddressLine = NormalizeRequiredString(request.AddressLine, MaxAddressLength);
        tenant.CityStateZip = NormalizeRequiredString(request.CityStateZip, MaxCityStateZipLength);
        tenant.TimeZoneId = string.IsNullOrWhiteSpace(timeZoneId) ? tenant.TimeZoneId : timeZoneId;
        tenant.MaxGuestCapacity = request.MaxGuestCapacity;
        tenant.BusinessHoursSummary = NormalizeOptional(request.BusinessHoursSummary, MaxBusinessHoursLength);

        await TouchSetupProgressAsync(dbContext, tenantId, nowUtc, cancellationToken);

        var isComplete = IsBasicsComplete(tenant);
        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "VenueBasicsUpdated",
            TargetType = "Tenant",
            TargetKey = tenant.Slug,
            Summary = "Updated guided venue basics profile.",
            MetadataJson = JsonSerializer.Serialize(new { isComplete }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        LogVenueBasicsSaved(_logger, tenant.Slug, isComplete);

        return SetupResult.Ok(MapBasics(tenant, canEdit: true, nowUtc));
    }

    public async Task<SetupResult<SetupPhotosSummaryDto>> GetPhotosSummaryAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPhotosSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var (canEdit, _) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        var summary = await BuildPhotosSummaryAsync(dbContext, tenantId, canEdit, cancellationToken);
        return summary is null
            ? SetupResult.Fail<SetupPhotosSummaryDto>(StatusCodes.Status404NotFound, "Venue tenant was not found.")
            : SetupResult.Ok(summary);
    }

    public async Task<SetupResult<SetupPhotoSlotItemDto>> UploadSetupPhotoAsync(
        UploadSetupPhotoRequest request,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(content);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to upload setup photos for this venue.");
        }

        if (!TryNormalizeSlot(request.MediaSlot, out var normalizedSlot))
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status400BadRequest,
                "MediaSlot must be Hero, Gallery, or Logo.");
        }

        await using var lookupContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await lookupContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var title = BuildDefaultTitle(request.Title, request.FileName, tenant.Name, normalizedSlot);
        var altText = BuildDefaultAltText(request.AltText, request.Title, tenant.Name, normalizedSlot);

        var nextSortOrder = 0;
        if (string.Equals(normalizedSlot, SetupMediaSlots.Gallery, StringComparison.Ordinal))
        {
            var existingOrders = await lookupContext.GalleryMedia
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(m => m.TenantId == tenantId && m.MediaSlot != SetupMediaSlots.Logo)
                .Select(m => m.SortOrder)
                .ToListAsync(cancellationToken);
            nextSortOrder = existingOrders.Count == 0 ? 1 : existingOrders.Max() + 1;
        }

        var usageScope = string.Equals(normalizedSlot, SetupMediaSlots.Logo, StringComparison.Ordinal)
            ? MediaUsageScopes.CmsAsset
            : MediaUsageScopes.Both;

        var uploadResult = await _galleryMediaService.UploadMediaAsync(
            new UploadGalleryMediaRequest(
                Title: title,
                Category: normalizedSlot,
                AltText: altText,
                FileName: request.FileName,
                ContentType: request.ContentType,
                FileSizeBytes: request.FileSizeBytes,
                SortOrder: nextSortOrder,
                IsPublished: true,
                UsageScope: usageScope),
            content,
            cancellationToken);

        if (!uploadResult.Succeeded || uploadResult.Value is null)
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                uploadResult.StatusCode,
                uploadResult.ErrorMessage ?? "Unable to upload photo.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using var writeContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var uploadedEntity = await writeContext.GalleryMedia
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.Id == uploadResult.Value.Id && m.TenantId == tenantId, cancellationToken);

        if (uploadedEntity is null)
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status500InternalServerError,
                "Uploaded photo could not be finalized.");
        }

        if (string.Equals(normalizedSlot, SetupMediaSlots.Hero, StringComparison.Ordinal)
            || string.Equals(normalizedSlot, SetupMediaSlots.Logo, StringComparison.Ordinal))
        {
            var priorSlotItems = await writeContext.GalleryMedia
                .IgnoreQueryFilters()
                .Where(m => m.TenantId == tenantId && m.Id != uploadedEntity.Id && m.MediaSlot == normalizedSlot)
                .ToListAsync(cancellationToken);

            foreach (var prior in priorSlotItems)
            {
                prior.MediaSlot = string.Equals(normalizedSlot, SetupMediaSlots.Hero, StringComparison.Ordinal)
                    ? SetupMediaSlots.Gallery
                    : null;
            }
        }

        uploadedEntity.MediaSlot = normalizedSlot;
        uploadedEntity.IsSample = request.IsSample;
        uploadedEntity.StockConfirmedAtUtc = null;
        uploadedEntity.StockConfirmedByUserId = null;

        await TouchSetupProgressAsync(writeContext, tenantId, nowUtc, cancellationToken);

        writeContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupPhotoUploaded",
            TargetType = "GalleryMedia",
            TargetKey = uploadedEntity.Id.ToString("N"),
            Summary = $"Uploaded {normalizedSlot} photo '{uploadedEntity.Title}'.",
            MetadataJson = JsonSerializer.Serialize(new { slot = normalizedSlot, isSample = request.IsSample }),
            CreatedAtUtc = nowUtc
        });

        await writeContext.SaveChangesAsync(cancellationToken);
        LogSetupPhotoUploaded(_logger, tenant.Slug, normalizedSlot, uploadedEntity.Id);

        return SetupResult.Ok(MapPhotoItem(uploadedEntity), StatusCodes.Status201Created);
    }

    public async Task<SetupResult<SetupPhotoSlotItemDto>> UpdateSetupPhotoAsync(
        Guid mediaId,
        UpdateSetupPhotoMetadataRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to edit setup photos for this venue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        var entity = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.Id == mediaId && m.TenantId == tenantId, cancellationToken);

        if (tenant is null || entity is null)
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status404NotFound,
                "Photo was not found.");
        }

        var targetSlot = entity.MediaSlot ?? SetupMediaSlots.Gallery;
        if (!string.IsNullOrWhiteSpace(request.MediaSlot))
        {
            if (!TryNormalizeSlot(request.MediaSlot, out var parsedSlot))
            {
                return SetupResult.Fail<SetupPhotoSlotItemDto>(
                    StatusCodes.Status400BadRequest,
                    "MediaSlot must be Hero, Gallery, or Logo.");
            }

            targetSlot = parsedSlot;
            if ((string.Equals(targetSlot, SetupMediaSlots.Hero, StringComparison.Ordinal)
                 || string.Equals(targetSlot, SetupMediaSlots.Logo, StringComparison.Ordinal))
                && !string.Equals(entity.MediaSlot, targetSlot, StringComparison.Ordinal))
            {
                var priorSlotItems = await dbContext.GalleryMedia
                    .IgnoreQueryFilters()
                    .Where(m => m.TenantId == tenantId && m.Id != entity.Id && m.MediaSlot == targetSlot)
                    .ToListAsync(cancellationToken);

                foreach (var prior in priorSlotItems)
                {
                    prior.MediaSlot = string.Equals(targetSlot, SetupMediaSlots.Hero, StringComparison.Ordinal)
                        ? SetupMediaSlots.Gallery
                        : null;
                }
            }

            entity.MediaSlot = targetSlot;
        }

        if (request.Title is not null)
        {
            entity.Title = BuildDefaultTitle(request.Title, entity.Title, tenant.Name, targetSlot);
        }

        if (request.AltText is not null)
        {
            entity.AltText = BuildDefaultAltText(request.AltText, entity.Title, tenant.Name, targetSlot);
        }

        if (request.IsSample.HasValue)
        {
            if (request.IsSample.Value && !entity.IsSample)
            {
                // Marking as sample clears prior stock confirmation until explicitly confirmed.
                entity.StockConfirmedAtUtc = null;
                entity.StockConfirmedByUserId = null;
            }
            else if (!request.IsSample.Value)
            {
                entity.StockConfirmedAtUtc = null;
                entity.StockConfirmedByUserId = null;
            }

            entity.IsSample = request.IsSample.Value;
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await TouchSetupProgressAsync(dbContext, tenantId, nowUtc, cancellationToken);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupPhotoUpdated",
            TargetType = "GalleryMedia",
            TargetKey = entity.Id.ToString("N"),
            Summary = $"Updated setup photo '{entity.Title}'.",
            MetadataJson = JsonSerializer.Serialize(new { slot = entity.MediaSlot, isSample = entity.IsSample }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return SetupResult.Ok(MapPhotoItem(entity));
    }

    public async Task<SetupResult<SetupPhotoSlotItemDto>> ConfirmStockPhotoAsync(
        Guid mediaId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to confirm stock photos for this venue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.Id == mediaId && m.TenantId == tenantId, cancellationToken);

        if (entity is null)
        {
            return SetupResult.Fail<SetupPhotoSlotItemDto>(
                StatusCodes.Status404NotFound,
                "Photo was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        entity.StockConfirmedAtUtc = nowUtc;
        entity.StockConfirmedByUserId = _currentUserService.UserId;

        await TouchSetupProgressAsync(dbContext, tenantId, nowUtc, cancellationToken);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "StockPhotoConfirmed",
            TargetType = "GalleryMedia",
            TargetKey = entity.Id.ToString("N"),
            Summary = $"Consciously confirmed stock photo '{entity.Title}' for go-live.",
            MetadataJson = JsonSerializer.Serialize(new { slot = entity.MediaSlot }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return SetupResult.Ok(MapPhotoItem(entity));
    }

    public async Task<SetupResult<SetupPhotosSummaryDto>> ReorderGalleryPhotosAsync(
        ReorderSetupPhotosRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPhotosSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPhotosSummaryDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to reorder photos for this venue.");
        }

        if (request.OrderedIds is null || request.OrderedIds.Count == 0)
        {
            return SetupResult.Fail<SetupPhotosSummaryDto>(
                StatusCodes.Status400BadRequest,
                "At least one photo ID is required to reorder.");
        }

        var distinctIds = request.OrderedIds.Distinct().ToList();
        if (distinctIds.Count != request.OrderedIds.Count)
        {
            return SetupResult.Fail<SetupPhotosSummaryDto>(
                StatusCodes.Status400BadRequest,
                "OrderedIds must not contain duplicate photo IDs.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var matchingItems = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId && distinctIds.Contains(m.Id))
            .ToListAsync(cancellationToken);

        if (matchingItems.Count != distinctIds.Count)
        {
            return SetupResult.Fail<SetupPhotosSummaryDto>(
                StatusCodes.Status404NotFound,
                "One or more photos were not found for this venue.");
        }

        var byId = matchingItems.ToDictionary(m => m.Id);
        for (var i = 0; i < distinctIds.Count; i++)
        {
            byId[distinctIds[i]].SortOrder = i + 1;
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await TouchSetupProgressAsync(dbContext, tenantId, nowUtc, cancellationToken);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupPhotosReordered",
            TargetType = "GalleryMedia",
            TargetKey = "gallery",
            Summary = $"Reordered {distinctIds.Count} gallery photo(s).",
            MetadataJson = JsonSerializer.Serialize(new { count = distinctIds.Count }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var summary = await BuildPhotosSummaryAsync(dbContext, tenantId, canEdit: true, cancellationToken);
        return summary is null
            ? SetupResult.Fail<SetupPhotosSummaryDto>(StatusCodes.Status404NotFound, "Venue tenant was not found.")
            : SetupResult.Ok(summary);
    }

    public async Task<SetupResult<SetupPhotosSummaryDto>> DeleteSetupPhotoAsync(
        Guid mediaId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPhotosSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPhotosSummaryDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to delete setup photos for this venue.");
        }

        var deleteResult = await _galleryMediaService.DeleteMediaAsync(mediaId, cancellationToken);
        if (!deleteResult.Succeeded)
        {
            return SetupResult.Fail<SetupPhotosSummaryDto>(
                deleteResult.StatusCode,
                deleteResult.ErrorMessage ?? "Unable to delete photo.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        await TouchSetupProgressAsync(dbContext, tenantId, nowUtc, cancellationToken);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupPhotoDeleted",
            TargetType = "GalleryMedia",
            TargetKey = mediaId.ToString("N"),
            Summary = "Deleted setup photo.",
            MetadataJson = "{}",
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var summary = await BuildPhotosSummaryAsync(dbContext, tenantId, canEdit: true, cancellationToken);
        return summary is null
            ? SetupResult.Fail<SetupPhotosSummaryDto>(StatusCodes.Status404NotFound, "Venue tenant was not found.")
            : SetupResult.Ok(summary);
    }

    private async Task<SetupPhotosSummaryDto?> BuildPhotosSummaryAsync(
        AppDbContext dbContext,
        Guid tenantId,
        bool canEdit,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return null;
        }

        var entities = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.IsPublished)
            .ToListAsync(cancellationToken);

        var ordered = entities
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.CreatedAtUtc)
            .ToList();

        var heroEntity = ordered.FirstOrDefault(m =>
            string.Equals(m.MediaSlot, SetupMediaSlots.Hero, StringComparison.Ordinal));
        var logoEntity = ordered.FirstOrDefault(m =>
            string.Equals(m.MediaSlot, SetupMediaSlots.Logo, StringComparison.Ordinal));
        var galleryEntities = ordered
            .Where(m => !string.Equals(m.MediaSlot, SetupMediaSlots.Hero, StringComparison.Ordinal)
                        && !string.Equals(m.MediaSlot, SetupMediaSlots.Logo, StringComparison.Ordinal))
            .ToList();

        var heroDto = heroEntity is null ? null : MapPhotoItem(heroEntity);
        var logoDto = logoEntity is null ? null : MapPhotoItem(logoEntity);
        var galleryDtos = galleryEntities.Select(MapPhotoItem).ToList();

        var recommendedCount = Math.Max(1, _policyOptions.RecommendedGalleryPhotoCount);
        var confirmedGalleryCount = ordered.Count(m =>
            !string.Equals(m.MediaSlot, SetupMediaSlots.Logo, StringComparison.Ordinal)
            && (!m.IsSample || m.StockConfirmedAtUtc.HasValue));

        var isHeroComplete = heroDto is not null && heroDto.IsConfirmedForGoLive;
        var hasUnconfirmedSampleHero = heroDto is not null && heroDto.IsSample && !heroDto.StockConfirmedAtUtc.HasValue;

        return new SetupPhotosSummaryDto(
            VenueName: tenant.Name,
            CanEdit: canEdit,
            RecommendedGalleryCount: recommendedCount,
            HeroPhoto: heroDto,
            LogoPhoto: logoDto,
            GalleryPhotos: galleryDtos,
            HasUnconfirmedSampleHero: hasUnconfirmedSampleHero,
            ConfirmedGalleryCount: confirmedGalleryCount,
            IsHeroComplete: isHeroComplete,
            IsGalleryComplete: confirmedGalleryCount >= recommendedCount,
            IsLogoComplete: logoDto is not null);
    }

    private async Task<(bool CanEdit, string ActorRole)> ResolveWriteCapabilityAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.IsAdministrator)
        {
            return (true, AppRoles.Administrator);
        }

        if (!_currentUserService.UserId.HasValue)
        {
            return (false, "Unknown");
        }

        var membership = await _membershipService.GetMembershipAsync(
            _currentUserService.UserId.Value,
            tenantId,
            cancellationToken);

        if (membership is null || !membership.IsActive)
        {
            return (false, "None");
        }

        return (VenueMembershipRoles.CanWrite(membership.Role), membership.Role);
    }

    private static async Task TouchSetupProgressAsync(
        AppDbContext dbContext,
        Guid tenantId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);

        if (progress is not null)
        {
            progress.LastActivityAtUtc = nowUtc;
            progress.UpdatedAtUtc = nowUtc;
        }
    }

    private bool TryGetTenantId(out Guid tenantId)
    {
        if (!_tenantContext.IsResolved || _tenantContext.IsPlatformRoot || !_tenantContext.TenantId.HasValue)
        {
            tenantId = Guid.Empty;
            return false;
        }

        tenantId = _tenantContext.TenantId.Value;
        return true;
    }

    private static bool IsBasicsComplete(Tenant tenant) =>
        !string.IsNullOrWhiteSpace(tenant.Name)
        && !string.IsNullOrWhiteSpace(tenant.ContactEmail)
        && !string.IsNullOrWhiteSpace(tenant.AddressLine)
        && !string.IsNullOrWhiteSpace(tenant.CityStateZip)
        && !string.IsNullOrWhiteSpace(tenant.TimeZoneId);

    private static SetupVenueBasicsDto MapBasics(Tenant tenant, bool canEdit, DateTimeOffset? updatedAtUtc) =>
        new(
            Name: tenant.Name,
            ShortDescription: tenant.ShortDescription,
            ContactEmail: tenant.ContactEmail,
            ContactPhone: tenant.ContactPhone,
            AddressLine: tenant.AddressLine,
            CityStateZip: tenant.CityStateZip,
            TimeZoneId: tenant.TimeZoneId,
            MaxGuestCapacity: tenant.MaxGuestCapacity,
            BusinessHoursSummary: tenant.BusinessHoursSummary,
            IsComplete: IsBasicsComplete(tenant),
            CanEdit: canEdit,
            UpdatedAtUtc: updatedAtUtc);

    private static SetupPhotoSlotItemDto MapPhotoItem(GalleryMedia entity) =>
        new(
            Id: entity.Id,
            Title: entity.Title,
            AltText: entity.AltText,
            PublicUrl: entity.PublicUrl,
            ThumbnailUrl: entity.ThumbnailUrl,
            MediaSlot: entity.MediaSlot ?? SetupMediaSlots.Gallery,
            SortOrder: entity.SortOrder,
            IsSample: entity.IsSample,
            StockConfirmedAtUtc: entity.StockConfirmedAtUtc,
            IsConfirmedForGoLive: !entity.IsSample || entity.StockConfirmedAtUtc.HasValue,
            CreatedAtUtc: entity.CreatedAtUtc);

    private static bool TryNormalizeSlot(string? rawSlot, out string normalized)
    {
        if (string.Equals(rawSlot?.Trim(), SetupMediaSlots.Hero, StringComparison.OrdinalIgnoreCase))
        {
            normalized = SetupMediaSlots.Hero;
            return true;
        }

        if (string.Equals(rawSlot?.Trim(), SetupMediaSlots.Gallery, StringComparison.OrdinalIgnoreCase))
        {
            normalized = SetupMediaSlots.Gallery;
            return true;
        }

        if (string.Equals(rawSlot?.Trim(), SetupMediaSlots.Logo, StringComparison.OrdinalIgnoreCase))
        {
            normalized = SetupMediaSlots.Logo;
            return true;
        }

        normalized = string.Empty;
        return false;
    }

    private static string BuildDefaultTitle(string? requestedTitle, string? fileName, string venueName, string slot)
    {
        if (!string.IsNullOrWhiteSpace(requestedTitle))
        {
            return Truncate(requestedTitle.Trim(), MaxTitleLength);
        }

        var stem = string.IsNullOrWhiteSpace(fileName)
            ? string.Empty
            : Path.GetFileNameWithoutExtension(fileName).Replace('-', ' ').Replace('_', ' ').Trim();

        if (!string.IsNullOrWhiteSpace(stem))
        {
            return Truncate(stem, MaxTitleLength);
        }

        var safeVenue = string.IsNullOrWhiteSpace(venueName) ? "Venue" : venueName.Trim();
        return Truncate($"{safeVenue} {slot}", MaxTitleLength);
    }

    private static string BuildDefaultAltText(string? requestedAltText, string? title, string venueName, string slot)
    {
        if (!string.IsNullOrWhiteSpace(requestedAltText))
        {
            return Truncate(requestedAltText.Trim(), MaxAltTextLength);
        }

        var safeVenue = string.IsNullOrWhiteSpace(venueName) ? "Venue" : venueName.Trim();
        if (!string.IsNullOrWhiteSpace(title))
        {
            return Truncate($"{safeVenue} — {title.Trim()}", MaxAltTextLength);
        }

        var slotLabel = slot switch
        {
            SetupMediaSlots.Hero => "main hero photo",
            SetupMediaSlots.Logo => "venue logo",
            _ => "gallery photo"
        };

        return Truncate($"{safeVenue} {slotLabel}", MaxAltTextLength);
    }

    private static bool IsValidTimeZone(string timeZoneId)
    {
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Truncate(value.Trim(), maxLength);
    }

    private static string NormalizeRequiredString(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : Truncate(value.Trim(), maxLength);

    private static string Truncate(string value, int maxLength) =>
        value.Length > maxLength ? value[..maxLength] : value;

    [LoggerMessage(Level = LogLevel.Information, Message = "Saved guided venue basics for tenant {TenantSlug} (complete={IsComplete})")]
    private static partial void LogVenueBasicsSaved(ILogger logger, string tenantSlug, bool isComplete);

    [LoggerMessage(Level = LogLevel.Information, Message = "Uploaded guided setup photo {MediaId} to slot {MediaSlot} for tenant {TenantSlug}")]
    private static partial void LogSetupPhotoUploaded(ILogger logger, string tenantSlug, string mediaSlot, Guid mediaId);
}
