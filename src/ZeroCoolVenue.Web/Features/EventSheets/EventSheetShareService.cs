using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed partial class EventSheetShareService : IEventSheetShareService
{
    public const string InvalidReadOnlyTokenMessage = "This read-only event sheet link is invalid, expired, or has been revoked.";
    private const string InvalidCoupleTokenMessage = "This couple event sheet link is invalid, expired, or has been revoked.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly IEventSheetLifecycleService _lifecycleService;
    private readonly EventSheetPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;

    public EventSheetShareService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IEventSheetLifecycleService lifecycleService,
        IOptions<EventSheetPolicyOptions> policyOptions,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(lifecycleService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _lifecycleService = lifecycleService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
    }

    // -------------------------------------------------------------------------
    // Public anonymous Read-Only share link read
    // -------------------------------------------------------------------------

    public async Task<EventSheetResult<ReadOnlyEventSheetViewDto>> GetReadOnlySheetByTokenAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return EventSheetResult.Fail<ReadOnlyEventSheetViewDto>(StatusCodes.Status404NotFound, InvalidReadOnlyTokenMessage);
        }

        if (string.IsNullOrWhiteSpace(token) || token.Trim().Length > 256)
        {
            return EventSheetResult.Fail<ReadOnlyEventSheetViewDto>(StatusCodes.Status404NotFound, InvalidReadOnlyTokenMessage);
        }

        var tenantId = _tenantContext.TenantId.Value;
        var tokenHash = EventSheetTokenUtility.HashToken(token);
        var nowUtc = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        // Query share link first without child->parent->children Include to avoid AsNoTracking cycles.
        // Evaluate ExpiresAtUtc <= nowUtc in C# for full SQLite + PostgreSQL compatibility.
        var link = await dbContext.EventSheetShareLinks
            .AsNoTracking()
            .FirstOrDefaultAsync(
                l => l.TokenHash == tokenHash
                     && l.Scope == SheetShareLinkScopes.ReadOnly
                     && l.TenantId == tenantId
                     && l.RevokedAtUtc == null,
                cancellationToken);

        if (link is null || link.ExpiresAtUtc <= nowUtc)
        {
            return EventSheetResult.Fail<ReadOnlyEventSheetViewDto>(StatusCodes.Status404NotFound, InvalidReadOnlyTokenMessage);
        }

        var sheet = await dbContext.EventSheets
            .AsNoTracking()
            .Include(s => s.Reservation)
            .ThenInclude(r => r!.Lead)
            .Include(s => s.TimelineItems)
            .Include(s => s.Contacts)
            .Include(s => s.VendorEntries)
            .FirstOrDefaultAsync(s => s.Id == link.EventSheetId && s.TenantId == tenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<ReadOnlyEventSheetViewDto>(StatusCodes.Status404NotFound, InvalidReadOnlyTokenMessage);
        }

        var (primaryDiagram, additionalDiagrams) = await LoadDiagramsAsync(dbContext, sheet, cancellationToken);

        // Strictly Shared non-deleted timeline items only — ZERO VenueOnly items ever leave the server.
        var timelineItems = sheet.TimelineItems
            .Where(i => !i.IsDeleted && string.Equals(i.Visibility, TimelineVisibilities.Shared, StringComparison.Ordinal))
            .OrderBy(i => i.DayOffset)
            .ThenBy(i => i.StartTimeLocal)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.CreatedAtUtc)
            .Select(i => new ReadOnlyTimelineItemDto(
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
                SortOrder: i.SortOrder))
            .ToList();

        // Strictly Shareable contacts ONLY — excludes VenueOnly, VenueAndCouple, and AllParticipants.
        var contacts = sheet.Contacts
            .Where(c => SheetContactVisibilities.IsVisibleToShareLink(c.Visibility))
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new ReadOnlyContactDto(
                Id: c.Id,
                OwnerType: c.OwnerType,
                RoleLabel: c.RoleLabel,
                Name: c.Name,
                Phone: c.Phone,
                Email: c.Email,
                SortOrder: c.SortOrder))
            .ToList();

        // Strictly active non-departed vendors; day-of contact populated ONLY when ContactVisibility == Shareable.
        var vendors = sheet.VendorEntries
            .Where(v => !v.IsDeparted)
            .OrderBy(v => v.CategorySnapshot, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.VendorNameSnapshot, StringComparer.OrdinalIgnoreCase)
            .Select(v =>
            {
                var showContact = SheetContactVisibilities.IsVisibleToShareLink(v.ContactVisibility);
                return new ReadOnlyVendorSummaryDto(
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

        return EventSheetResult.Ok(new ReadOnlyEventSheetViewDto(
            SheetId: sheet.Id,
            State: sheet.State,
            EventDate: sheet.EventDate,
            RentalStartLocal: sheet.RentalStartLocal,
            RentalEndLocal: sheet.RentalEndLocal,
            VenueTimeZoneId: sheet.VenueTimeZoneId,
            PackageNameSnapshot: sheet.PackageNameSnapshot,
            CustomerName: sheet.Reservation?.Lead?.FullName ?? "Event Host",
            FinalGuestCount: sheet.FinalGuestCount,
            AllDayNotes: sheet.AllDayNotes,
            LayoutNotes: sheet.LayoutNotes,
            TablesCount: sheet.TablesCount,
            TablesType: sheet.TablesType,
            ChairsCount: sheet.ChairsCount,
            HeadTableStageNotes: sheet.HeadTableStageNotes,
            PrimaryDiagram: primaryDiagram,
            AdditionalDiagrams: additionalDiagrams,
            UpdatedAtUtc: sheet.UpdatedAtUtc,
            LinkExpiresAtUtc: link.ExpiresAtUtc,
            TimelineItems: timelineItems,
            Contacts: contacts,
            Vendors: vendors));
    }

    // -------------------------------------------------------------------------
    // Venue Read-Only link management
    // -------------------------------------------------------------------------

    public async Task<EventSheetResult<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>> GetVenueReadOnlyLinksAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: false, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>(StatusCodes.Status400BadRequest, "ReservationId is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>(StatusCodes.Status404NotFound, "Event sheet not found for this reservation.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var links = (await dbContext.EventSheetShareLinks
            .AsNoTracking()
            .Where(l => l.EventSheetId == sheet.Id && l.TenantId == auth.TenantId && l.Scope == SheetShareLinkScopes.ReadOnly)
            .ToListAsync(cancellationToken))
            .OrderByDescending(l => l.CreatedAtUtc)
            .Select(l => MapSummary(l, nowUtc, auth.CanWrite))
            .ToList();

        return EventSheetResult.Ok<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>(links);
    }

    public async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> CreateVenueReadOnlyLinkAsync(
        Guid reservationId,
        CreateReadOnlyShareLinkRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(StatusCodes.Status400BadRequest, "ReservationId is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(StatusCodes.Status404NotFound, "Event sheet not found for this reservation.");
        }

        return await CreateLinkCoreAsync(
            dbContext,
            sheet,
            request.Label,
            auth.UserId,
            auth.ActorRole,
            auth.DisplayName,
            TimelineVisibilities.VenueOnly,
            cancellationToken);
    }

    public async Task<EventSheetResult> RevokeVenueReadOnlyLinkAsync(
        Guid reservationId,
        Guid linkId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty || linkId == Guid.Empty)
        {
            return EventSheetResult.Fail(StatusCodes.Status400BadRequest, "ReservationId and LinkId are required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Event sheet not found for this reservation.");
        }

        var link = await dbContext.EventSheetShareLinks
            .FirstOrDefaultAsync(
                l => l.Id == linkId
                     && l.EventSheetId == sheet.Id
                     && l.TenantId == auth.TenantId
                     && l.Scope == SheetShareLinkScopes.ReadOnly,
                cancellationToken);

        if (link is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Read-only share link not found.");
        }

        await RevokeLinkCoreAsync(
            dbContext,
            sheet,
            link,
            auth.UserId,
            auth.ActorRole,
            auth.DisplayName,
            TimelineVisibilities.VenueOnly,
            cancellationToken);

        return EventSheetResult.Ok();
    }

    public async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> RegenerateVenueReadOnlyLinkAsync(
        Guid reservationId,
        Guid linkId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty || linkId == Guid.Empty)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(StatusCodes.Status400BadRequest, "ReservationId and LinkId are required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(StatusCodes.Status404NotFound, "Event sheet not found for this reservation.");
        }

        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(
                StatusCodes.Status409Conflict,
                "Cannot regenerate a read-only share link for an archived event sheet.");
        }

        var existing = await dbContext.EventSheetShareLinks
            .FirstOrDefaultAsync(
                l => l.Id == linkId
                     && l.EventSheetId == sheet.Id
                     && l.TenantId == auth.TenantId
                     && l.Scope == SheetShareLinkScopes.ReadOnly,
                cancellationToken);

        if (existing is null)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(StatusCodes.Status404NotFound, "Read-only share link not found.");
        }

        return await RegenerateLinkCoreAsync(
            dbContext,
            sheet,
            existing,
            auth.UserId,
            auth.ActorRole,
            auth.DisplayName,
            TimelineVisibilities.VenueOnly,
            cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Authorization & projection helpers
    // -------------------------------------------------------------------------

    private async Task<VenueShareActorContext> AuthorizeVenueAsync(
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueShareActorContext.Fail(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VenueShareActorContext.Fail(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var userId = _currentUserService.UserId.Value;
        var displayName = !string.IsNullOrWhiteSpace(_currentUserService.FullName)
            ? _currentUserService.FullName.Trim()
            : !string.IsNullOrWhiteSpace(_currentUserService.Email)
                ? _currentUserService.Email.Trim()
                : "Venue Staff";

        if (_currentUserService.Roles.Contains(AppRoles.Administrator, StringComparer.Ordinal)
            && !_currentUserService.TenantId.HasValue)
        {
            return VenueShareActorContext.Ok(tenantId, userId, EventSheetActorRoles.PlatformAdmin, displayName, canWrite: true);
        }

        var effectiveRole = await _membershipService.GetEffectiveRoleAsync(userId, tenantId, cancellationToken);
        if (!VenueMembershipRoles.CanRead(effectiveRole))
        {
            return VenueShareActorContext.Fail(
                StatusCodes.Status403Forbidden,
                "You do not have venue access to view or manage Read-Only Share Links.");
        }

        var canWrite = VenueMembershipRoles.CanWrite(effectiveRole);
        if (requireWrite && !canWrite)
        {
            return VenueShareActorContext.Fail(
                StatusCodes.Status403Forbidden,
                "Venue Manager or Owner role is required to create, revoke, or regenerate Read-Only Share Links.");
        }

        var actorRole = VenueMembershipRoles.IsOwner(effectiveRole)
            ? EventSheetActorRoles.VenueOwner
            : canWrite
                ? EventSheetActorRoles.VenueManager
                : EventSheetActorRoles.VenueReadOnly;

        return VenueShareActorContext.Ok(tenantId, userId, actorRole, displayName, canWrite);
    }

    private DateTimeOffset ComputeReadOnlyExpiryUtc(EventSheet sheet, DateTimeOffset nowUtc)
    {
        var expiryDays = Math.Max(1, _policyOptions.ReadOnlyLinkExpiryDaysAfterEvent);
        var expiresAtUtc = EventSheetTokenUtility.ComputeEndOfDayUtc(sheet.EventDate, expiryDays, sheet.VenueTimeZoneId);
        return expiresAtUtc <= nowUtc ? nowUtc.AddDays(expiryDays) : expiresAtUtc;
    }

    private static ReadOnlyShareLinkSummaryDto MapSummary(EventSheetShareLink link, DateTimeOffset nowUtc, bool canRevoke)
    {
        var isActive = !link.RevokedAtUtc.HasValue && link.ExpiresAtUtc > nowUtc;
        return new ReadOnlyShareLinkSummaryDto(
            Id: link.Id,
            Label: link.Label,
            CreatedByRole: link.CreatedByRole,
            ExpiresAtUtc: link.ExpiresAtUtc,
            RevokedAtUtc: link.RevokedAtUtc,
            IsActive: isActive,
            CreatedAtUtc: link.CreatedAtUtc,
            CanRevoke: canRevoke && isActive);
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

    private sealed record VenueShareActorContext(
        bool Succeeded,
        int StatusCode,
        string? ErrorMessage,
        Guid TenantId,
        Guid UserId,
        string ActorRole,
        string DisplayName,
        bool CanWrite)
    {
        public static VenueShareActorContext Ok(
            Guid tenantId,
            Guid userId,
            string actorRole,
            string displayName,
            bool canWrite) =>
            new(true, StatusCodes.Status200OK, null, tenantId, userId, actorRole, displayName, canWrite);

        public static VenueShareActorContext Fail(int statusCode, string errorMessage) =>
            new(false, statusCode, errorMessage, Guid.Empty, Guid.Empty, string.Empty, string.Empty, false);
    }
}
