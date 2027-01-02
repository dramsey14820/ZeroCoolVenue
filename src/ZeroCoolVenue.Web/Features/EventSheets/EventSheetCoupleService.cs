using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed partial class EventSheetCoupleService : IEventSheetCoupleService
{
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
    private readonly VendorMarketplacePolicyOptions _vendorPolicyDefaults;
    private readonly TimeProvider _timeProvider;
    private readonly IVendorSettlementService? _vendorSettlementService;

    public EventSheetCoupleService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IEventSheetLifecycleService lifecycleService,
        IOptions<EventSheetPolicyOptions> policyOptions,
        IOptions<VendorMarketplacePolicyOptions> vendorPolicyDefaults,
        TimeProvider timeProvider,
        IVendorSettlementService? vendorSettlementService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(lifecycleService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(vendorPolicyDefaults);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _lifecycleService = lifecycleService;
        _policyOptions = policyOptions.Value;
        _vendorPolicyDefaults = vendorPolicyDefaults.Value;
        _timeProvider = timeProvider;
        _vendorSettlementService = vendorSettlementService;
    }

    // -------------------------------------------------------------------------
    // Authenticated VenueCustomer operations
    // -------------------------------------------------------------------------

    public async Task<EventSheetResult<CoupleEventSheetViewDto>> GetAsCustomerAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleEventSheetViewDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await LoadCoupleViewAsync(auth, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleTimelineItemDto>> CreateTimelineItemAsCustomerAsync(
        Guid reservationId,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await CreateTimelineItemInternalAsync(auth, request, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleTimelineItemDto>> UpdateTimelineItemAsCustomerAsync(
        Guid reservationId,
        Guid itemId,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await UpdateTimelineItemInternalAsync(auth, itemId, request, cancellationToken);
    }

    public async Task<EventSheetResult> DeleteTimelineItemAsCustomerAsync(
        Guid reservationId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        return await DeleteTimelineItemInternalAsync(auth, itemId, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateLayoutNotesAsCustomerAsync(
        Guid reservationId,
        CoupleUpdateLayoutNotesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleEventSheetViewDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await UpdateLayoutNotesInternalAsync(auth, request, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateFinalGuestCountAsCustomerAsync(
        Guid reservationId,
        UpdateEventSheetFinalGuestCountRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleEventSheetViewDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await UpdateFinalGuestCountInternalAsync(auth, request, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleContactDto>> UpsertContactAsCustomerAsync(
        Guid reservationId,
        Guid? contactId,
        CoupleUpsertContactRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleContactDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await UpsertContactInternalAsync(auth, contactId, request, cancellationToken);
    }

    public async Task<EventSheetResult> DeleteContactAsCustomerAsync(
        Guid reservationId,
        Guid contactId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        return await DeleteContactInternalAsync(auth, contactId, cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Signed CoupleEdit token operations
    // -------------------------------------------------------------------------

    public async Task<EventSheetResult<CoupleEventSheetViewDto>> GetByTokenAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCoupleTokenAsync(token, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleEventSheetViewDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await LoadCoupleViewAsync(auth, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleTimelineItemDto>> CreateTimelineItemByTokenAsync(
        string token,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCoupleTokenAsync(token, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await CreateTimelineItemInternalAsync(auth, request, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleTimelineItemDto>> UpdateTimelineItemByTokenAsync(
        string token,
        Guid itemId,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCoupleTokenAsync(token, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleTimelineItemDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await UpdateTimelineItemInternalAsync(auth, itemId, request, cancellationToken);
    }

    public async Task<EventSheetResult> DeleteTimelineItemByTokenAsync(
        string token,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCoupleTokenAsync(token, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        return await DeleteTimelineItemInternalAsync(auth, itemId, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateLayoutNotesByTokenAsync(
        string token,
        CoupleUpdateLayoutNotesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCoupleTokenAsync(token, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleEventSheetViewDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await UpdateLayoutNotesInternalAsync(auth, request, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateFinalGuestCountByTokenAsync(
        string token,
        UpdateEventSheetFinalGuestCountRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCoupleTokenAsync(token, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleEventSheetViewDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await UpdateFinalGuestCountInternalAsync(auth, request, cancellationToken);
    }

    public async Task<EventSheetResult<CoupleContactDto>> UpsertContactByTokenAsync(
        string token,
        Guid? contactId,
        CoupleUpsertContactRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCoupleTokenAsync(token, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CoupleContactDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await UpsertContactInternalAsync(auth, contactId, request, cancellationToken);
    }

    public async Task<EventSheetResult> DeleteContactByTokenAsync(
        string token,
        Guid contactId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCoupleTokenAsync(token, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        return await DeleteContactInternalAsync(auth, contactId, cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Venue Admin CoupleEdit link management
    // -------------------------------------------------------------------------

    public async Task<EventSheetResult<IReadOnlyList<CoupleEditLinkSummaryDto>>> GetCoupleEditLinksAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: false, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<IReadOnlyList<CoupleEditLinkSummaryDto>>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<IReadOnlyList<CoupleEditLinkSummaryDto>>(StatusCodes.Status400BadRequest, "ReservationId is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<IReadOnlyList<CoupleEditLinkSummaryDto>>(StatusCodes.Status404NotFound, "Event sheet not found for this reservation.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var links = (await dbContext.EventSheetShareLinks
            .AsNoTracking()
            .Where(l => l.EventSheetId == sheet.Id && l.Scope == SheetShareLinkScopes.CoupleEdit)
            .ToListAsync(cancellationToken))
            .OrderByDescending(l => l.CreatedAtUtc)
            .Select(l => new CoupleEditLinkSummaryDto(
                Id: l.Id,
                Label: l.Label,
                ExpiresAtUtc: l.ExpiresAtUtc,
                RevokedAtUtc: l.RevokedAtUtc,
                IsActive: !l.RevokedAtUtc.HasValue && l.ExpiresAtUtc > nowUtc,
                CreatedAtUtc: l.CreatedAtUtc))
            .ToList();

        return EventSheetResult.Ok<IReadOnlyList<CoupleEditLinkSummaryDto>>(links);
    }

    public async Task<EventSheetResult<CreatedCoupleEditLinkDto>> CreateCoupleEditLinkAsync(
        Guid reservationId,
        CreateCoupleEditLinkRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CreatedCoupleEditLinkDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<CreatedCoupleEditLinkDto>(StatusCodes.Status400BadRequest, "ReservationId is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<CreatedCoupleEditLinkDto>(StatusCodes.Status404NotFound, "Event sheet not found for this reservation.");
        }

        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail<CreatedCoupleEditLinkDto>(
                StatusCodes.Status409Conflict,
                "Cannot create a Couple Edit Link for an archived event sheet.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var expiryDays = Math.Max(1, _policyOptions.CoupleEditLinkExpiryDaysAfterEvent);
        var expiresAtUtc = EventSheetTokenUtility.ComputeEndOfDayUtc(sheet.EventDate, expiryDays, sheet.VenueTimeZoneId);
        if (expiresAtUtc <= nowUtc)
        {
            expiresAtUtc = nowUtc.AddDays(expiryDays);
        }

        var rawToken = EventSheetTokenUtility.GenerateSecureToken();
        var tokenHash = EventSheetTokenUtility.HashToken(rawToken);
        var label = NormalizeOptional(request.Label, 120);

        var link = new EventSheetShareLink
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            TokenHash = tokenHash,
            Scope = SheetShareLinkScopes.CoupleEdit,
            Label = label,
            ExpiresAtUtc = expiresAtUtc,
            CreatedByUserId = auth.UserId,
            CreatedByRole = auth.ActorRole,
            CreatedAtUtc = nowUtc
        };

        dbContext.EventSheetShareLinks.Add(link);
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.CoupleEditLinkCreated,
            EntityType = nameof(EventSheetShareLink),
            EntityId = link.Id,
            Summary = string.IsNullOrWhiteSpace(label)
                ? "Created a signed Couple Edit Link."
                : $"Created a signed Couple Edit Link ({label}).",
            TargetVisibility = TimelineVisibilities.VenueOnly,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return EventSheetResult.Ok(
            new CreatedCoupleEditLinkDto(
                Id: link.Id,
                Label: link.Label,
                RawToken: rawToken,
                RelativeUrl: $"/event-sheet/couple/{rawToken}",
                ExpiresAtUtc: link.ExpiresAtUtc,
                CreatedAtUtc: link.CreatedAtUtc),
            StatusCodes.Status201Created);
    }

    public async Task<EventSheetResult> RevokeCoupleEditLinkAsync(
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
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Event sheet not found for this reservation.");
        }

        var link = await dbContext.EventSheetShareLinks
            .FirstOrDefaultAsync(
                l => l.Id == linkId && l.EventSheetId == sheet.Id && l.Scope == SheetShareLinkScopes.CoupleEdit,
                cancellationToken);

        if (link is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Couple Edit Link not found.");
        }

        if (!link.RevokedAtUtc.HasValue)
        {
            var nowUtc = _timeProvider.GetUtcNow();
            link.RevokedAtUtc = nowUtc;

            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorUserId = auth.UserId,
                ActorRole = auth.ActorRole,
                ActorDisplayName = auth.DisplayName,
                ChangeType = EventSheetChangeTypes.CoupleEditLinkRevoked,
                EntityType = nameof(EventSheetShareLink),
                EntityId = link.Id,
                Summary = string.IsNullOrWhiteSpace(link.Label)
                    ? "Revoked a signed Couple Edit Link."
                    : $"Revoked signed Couple Edit Link ({link.Label}).",
                TargetVisibility = TimelineVisibilities.VenueOnly,
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return EventSheetResult.Ok();
    }

    // -------------------------------------------------------------------------
    // Authorization helpers
    // -------------------------------------------------------------------------

    private async Task<CoupleActorContext> AuthorizeCustomerAsync(
        Guid reservationId,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return CoupleActorContext.Fail(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return CoupleActorContext.Fail(StatusCodes.Status401Unauthorized, "Customer authentication is required.");
        }

        if (!_currentUserService.Roles.Contains(AppRoles.VenueCustomer, StringComparer.Ordinal)
            || !_currentUserService.TenantId.HasValue
            || _currentUserService.TenantId.Value != _tenantContext.TenantId.Value)
        {
            return CoupleActorContext.Fail(
                StatusCodes.Status403Forbidden,
                "You do not have customer access for this venue.");
        }

        if (reservationId == Guid.Empty)
        {
            return CoupleActorContext.Fail(StatusCodes.Status400BadRequest, "ReservationId is required.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var userId = _currentUserService.UserId.Value;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var reservation = await dbContext.EventReservations
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reservationId && r.TenantId == tenantId, cancellationToken);

        if (reservation is null)
        {
            return CoupleActorContext.Fail(StatusCodes.Status404NotFound, "Event reservation not found for this venue.");
        }

        if (!reservation.CustomerUserId.HasValue || reservation.CustomerUserId.Value != userId)
        {
            return CoupleActorContext.Fail(
                StatusCodes.Status403Forbidden,
                "You can only access the event sheet for your own reservation.");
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
                    return CoupleActorContext.Fail(
                        ensured.StatusCode,
                        ensured.ErrorMessage ?? "Unable to initialize event sheet.");
                }

                sheetId = ensured.Value.Id;
            }
            else
            {
                return CoupleActorContext.Fail(
                    StatusCodes.Status404NotFound,
                    $"No event sheet exists for reservation in status '{reservation.Status}'.");
            }
        }

        var displayName = !string.IsNullOrWhiteSpace(_currentUserService.FullName)
            ? _currentUserService.FullName.Trim()
            : !string.IsNullOrWhiteSpace(_currentUserService.Email)
                ? _currentUserService.Email.Trim()
                : "Event Host";

        return CoupleActorContext.Ok(
            tenantId,
            reservationId,
            sheetId.Value,
            userId,
            displayName,
            CoupleAccessModes.AuthenticatedCustomer);
    }

    private async Task<CoupleActorContext> AuthorizeCoupleTokenAsync(
        string? rawToken,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return CoupleActorContext.Fail(StatusCodes.Status404NotFound, InvalidCoupleTokenMessage);
        }

        if (string.IsNullOrWhiteSpace(rawToken) || rawToken.Trim().Length > 256)
        {
            return CoupleActorContext.Fail(StatusCodes.Status404NotFound, InvalidCoupleTokenMessage);
        }

        var tenantId = _tenantContext.TenantId.Value;
        var tokenHash = EventSheetTokenUtility.HashToken(rawToken);
        var nowUtc = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var link = await dbContext.EventSheetShareLinks
            .AsNoTracking()
            .Include(l => l.EventSheet)
            .ThenInclude(s => s!.Reservation)
            .ThenInclude(r => r!.Lead)
            .FirstOrDefaultAsync(
                l => l.TokenHash == tokenHash
                     && l.Scope == SheetShareLinkScopes.CoupleEdit
                     && l.TenantId == tenantId
                     && l.RevokedAtUtc == null,
                cancellationToken);

        if (link?.EventSheet is null || link.ExpiresAtUtc <= nowUtc)
        {
            return CoupleActorContext.Fail(StatusCodes.Status404NotFound, InvalidCoupleTokenMessage);
        }

        var customerLabel = !string.IsNullOrWhiteSpace(link.EventSheet.Reservation?.Lead?.FullName)
            ? $"{link.EventSheet.Reservation!.Lead!.FullName.Trim()} (Couple Link)"
            : "Couple (Edit Link)";

        return CoupleActorContext.Ok(
            tenantId,
            link.EventSheet.ReservationId,
            link.EventSheetId,
            userId: null,
            displayName: customerLabel,
            accessMode: CoupleAccessModes.CoupleEditLink);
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
            return VenueActorAuthorization.Ok(userId, EventSheetActorRoles.PlatformAdmin, displayName);
        }

        var effectiveRole = await _membershipService.GetEffectiveRoleAsync(
            userId,
            _tenantContext.TenantId.Value,
            cancellationToken);

        if (!VenueMembershipRoles.CanRead(effectiveRole))
        {
            return VenueActorAuthorization.Fail(
                StatusCodes.Status403Forbidden,
                "You do not have venue access to view or manage Couple Edit Links.");
        }

        var canWrite = VenueMembershipRoles.CanWrite(effectiveRole);
        if (requireWrite && !canWrite)
        {
            return VenueActorAuthorization.Fail(
                StatusCodes.Status403Forbidden,
                "Venue Manager or Owner role is required to create or revoke Couple Edit Links.");
        }

        var actorRole = VenueMembershipRoles.IsOwner(effectiveRole)
            ? EventSheetActorRoles.VenueOwner
            : canWrite
                ? EventSheetActorRoles.VenueManager
                : EventSheetActorRoles.VenueReadOnly;

        return VenueActorAuthorization.Ok(userId, actorRole, displayName);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private (bool CanEdit, string? LockedReason) EvaluateCoupleEditState(EventSheet sheet, DateTimeOffset nowUtc)
    {
        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return (false, "Archived event sheets are read-only and cannot be edited.");
        }

        var freezeHours = Math.Max(0, _policyOptions.CoupleEditFreezeHoursBeforeEvent);
        if (freezeHours > 0)
        {
            var eventStartUtc = EventSheetTokenUtility.ComputeVenueLocalToUtc(
                sheet.EventDate,
                sheet.RentalStartLocal,
                sheet.VenueTimeZoneId);

            if (nowUtc >= eventStartUtc.AddHours(-freezeHours))
            {
                return (false, $"Couple edits are closed within {freezeHours} hours of the event. Please contact the venue.");
            }
        }

        return (true, null);
    }

    private EventSheetResult? GuardCoupleEditable(EventSheet? sheet)
    {
        if (sheet is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Event sheet not found.");
        }

        var (canEdit, lockedReason) = EvaluateCoupleEditState(sheet, _timeProvider.GetUtcNow());
        return canEdit
            ? null
            : EventSheetResult.Fail(StatusCodes.Status409Conflict, lockedReason ?? "Event sheet cannot be edited.");
    }

    private static bool IsCoupleEditableItem(EventSheetTimelineItem item) =>
        string.Equals(item.OwnerType, TimelineOwnerTypes.Couple, StringComparison.Ordinal)
        && string.Equals(item.Visibility, TimelineVisibilities.Shared, StringComparison.Ordinal)
        && !string.Equals(item.Source, TimelineItemSources.VendorTimeGenerated, StringComparison.Ordinal);

    private static CoupleTimelineItemDto MapCoupleTimelineItem(EventSheetTimelineItem item, bool canEditSheet) =>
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
            OwnerLabel: item.OwnerLabel,
            Location: item.Location,
            Notes: item.Notes,
            IsExclusive: item.IsExclusive,
            SortOrder: item.SortOrder,
            CanEdit: canEditSheet && IsCoupleEditableItem(item),
            UpdatedAtUtc: item.UpdatedAtUtc);

    private static CoupleContactDto MapCoupleContact(EventSheetContact contact, bool canEditSheet) =>
        new(
            Id: contact.Id,
            OwnerType: contact.OwnerType,
            RoleLabel: contact.RoleLabel,
            Name: contact.Name,
            Phone: contact.Phone,
            Email: contact.Email,
            Visibility: contact.Visibility,
            SortOrder: contact.SortOrder,
            CanEdit: canEditSheet && string.Equals(contact.OwnerType, TimelineOwnerTypes.Couple, StringComparison.Ordinal));

    private static string? ValidateCoupleTimelineRequest(CoupleUpsertTimelineItemRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 200)
        {
            return "Timeline item Title is required and must be 200 characters or fewer.";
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
            return "Category is invalid.";
        }

        return null;
    }

    private static string? ValidateCoupleContactRequest(CoupleUpsertContactRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150)
        {
            return "Contact Name is required and must be 150 characters or fewer.";
        }

        if (string.IsNullOrWhiteSpace(request.RoleLabel) || request.RoleLabel.Trim().Length > 100)
        {
            return "Contact RoleLabel is required and must be 100 characters or fewer.";
        }

        if (!SheetContactVisibilities.IsVisibleToCouple(request.Visibility))
        {
            return "Couple contacts must use VenueAndCouple, AllParticipants, or Shareable visibility.";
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

    private sealed record CoupleActorContext(
        bool Succeeded,
        int StatusCode,
        string? ErrorMessage,
        Guid TenantId,
        Guid ReservationId,
        Guid EventSheetId,
        Guid? UserId,
        string DisplayName,
        string AccessMode)
    {
        public static CoupleActorContext Ok(
            Guid tenantId,
            Guid reservationId,
            Guid eventSheetId,
            Guid? userId,
            string displayName,
            string accessMode) =>
            new(true, StatusCodes.Status200OK, null, tenantId, reservationId, eventSheetId, userId, displayName, accessMode);

        public static CoupleActorContext Fail(int statusCode, string errorMessage) =>
            new(false, statusCode, errorMessage, Guid.Empty, Guid.Empty, Guid.Empty, null, string.Empty, string.Empty);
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
