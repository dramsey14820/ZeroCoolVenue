using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed partial class EventSheetShareService
{
    // -------------------------------------------------------------------------
    // Authenticated VenueCustomer Read-Only link management (own links only)
    // -------------------------------------------------------------------------

    public async Task<EventSheetResult<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>> GetCoupleReadOnlyLinksAsCustomerAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await ListCoupleLinksCoreAsync(auth, cancellationToken);
    }

    public async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> CreateCoupleReadOnlyLinkAsCustomerAsync(
        Guid reservationId,
        CreateReadOnlyShareLinkRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await CreateCoupleLinkCoreAsync(auth, request, cancellationToken);
    }

    public async Task<EventSheetResult> RevokeCoupleReadOnlyLinkAsCustomerAsync(
        Guid reservationId,
        Guid linkId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        return await RevokeCoupleLinkCoreAsync(auth, linkId, cancellationToken);
    }

    public async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> RegenerateCoupleReadOnlyLinkAsCustomerAsync(
        Guid reservationId,
        Guid linkId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCustomerAsync(reservationId, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await RegenerateCoupleLinkCoreAsync(auth, linkId, cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Signed CoupleEdit token Read-Only link management (own links only)
    // -------------------------------------------------------------------------

    public async Task<EventSheetResult<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>> GetCoupleReadOnlyLinksByTokenAsync(
        string coupleToken,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCoupleTokenAsync(coupleToken, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await ListCoupleLinksCoreAsync(auth, cancellationToken);
    }

    public async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> CreateCoupleReadOnlyLinkByTokenAsync(
        string coupleToken,
        CreateReadOnlyShareLinkRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = await AuthorizeCoupleTokenAsync(coupleToken, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await CreateCoupleLinkCoreAsync(auth, request, cancellationToken);
    }

    public async Task<EventSheetResult> RevokeCoupleReadOnlyLinkByTokenAsync(
        string coupleToken,
        Guid linkId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCoupleTokenAsync(coupleToken, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail(auth.StatusCode, auth.ErrorMessage!);
        }

        return await RevokeCoupleLinkCoreAsync(auth, linkId, cancellationToken);
    }

    public async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> RegenerateCoupleReadOnlyLinkByTokenAsync(
        string coupleToken,
        Guid linkId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeCoupleTokenAsync(coupleToken, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        return await RegenerateCoupleLinkCoreAsync(auth, linkId, cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Core link operations & couple ownership guards
    // -------------------------------------------------------------------------

    private async Task<EventSheetResult<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>> ListCoupleLinksCoreAsync(
        CoupleShareActorContext auth,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var nowUtc = _timeProvider.GetUtcNow();

        var allLinks = await dbContext.EventSheetShareLinks
            .AsNoTracking()
            .Where(l => l.EventSheetId == auth.EventSheetId
                        && l.TenantId == auth.TenantId
                        && l.Scope == SheetShareLinkScopes.ReadOnly)
            .ToListAsync(cancellationToken);

        var owned = allLinks
            .Where(l => IsOwnedByCoupleActor(l, auth))
            .OrderByDescending(l => l.CreatedAtUtc)
            .Select(l => MapSummary(l, nowUtc, canRevoke: true))
            .ToList();

        return EventSheetResult.Ok<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>(owned);
    }

    private async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> CreateCoupleLinkCoreAsync(
        CoupleShareActorContext auth,
        CreateReadOnlyShareLinkRequest request,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(StatusCodes.Status404NotFound, "Event sheet not found.");
        }

        return await CreateLinkCoreAsync(
            dbContext,
            sheet,
            request.Label,
            auth.UserId,
            EventSheetActorRoles.Couple,
            auth.DisplayName,
            TimelineVisibilities.Shared,
            cancellationToken);
    }

    private async Task<EventSheetResult> RevokeCoupleLinkCoreAsync(
        CoupleShareActorContext auth,
        Guid linkId,
        CancellationToken cancellationToken)
    {
        if (linkId == Guid.Empty)
        {
            return EventSheetResult.Fail(StatusCodes.Status400BadRequest, "LinkId is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail(StatusCodes.Status404NotFound, "Event sheet not found.");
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

        if (!IsOwnedByCoupleActor(link, auth))
        {
            return EventSheetResult.Fail(
                StatusCodes.Status403Forbidden,
                "You can only revoke read-only share links that you created.");
        }

        await RevokeLinkCoreAsync(
            dbContext,
            sheet,
            link,
            auth.UserId,
            EventSheetActorRoles.Couple,
            auth.DisplayName,
            TimelineVisibilities.Shared,
            cancellationToken);

        return EventSheetResult.Ok();
    }

    private async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> RegenerateCoupleLinkCoreAsync(
        CoupleShareActorContext auth,
        Guid linkId,
        CancellationToken cancellationToken)
    {
        if (linkId == Guid.Empty)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(StatusCodes.Status400BadRequest, "LinkId is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .FirstOrDefaultAsync(s => s.Id == auth.EventSheetId && s.TenantId == auth.TenantId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(StatusCodes.Status404NotFound, "Event sheet not found.");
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

        if (!IsOwnedByCoupleActor(existing, auth))
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(
                StatusCodes.Status403Forbidden,
                "You can only regenerate read-only share links that you created.");
        }

        return await RegenerateLinkCoreAsync(
            dbContext,
            sheet,
            existing,
            auth.UserId,
            EventSheetActorRoles.Couple,
            auth.DisplayName,
            TimelineVisibilities.Shared,
            cancellationToken);
    }

    private async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> CreateLinkCoreAsync(
        AppDbContext dbContext,
        EventSheet sheet,
        string? rawLabel,
        Guid? actorUserId,
        string actorRole,
        string actorDisplayName,
        string changeVisibility,
        CancellationToken cancellationToken)
    {
        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail<CreatedReadOnlyShareLinkDto>(
                StatusCodes.Status409Conflict,
                "Cannot create a read-only share link for an archived event sheet.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var expiresAtUtc = ComputeReadOnlyExpiryUtc(sheet, nowUtc);
        var rawToken = EventSheetTokenUtility.GenerateSecureToken();
        var tokenHash = EventSheetTokenUtility.HashToken(rawToken);
        var label = NormalizeOptional(rawLabel, 120);

        var link = new EventSheetShareLink
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            TokenHash = tokenHash,
            Scope = SheetShareLinkScopes.ReadOnly,
            Label = label,
            ExpiresAtUtc = expiresAtUtc,
            CreatedByUserId = actorUserId,
            CreatedByRole = actorRole,
            CreatedAtUtc = nowUtc
        };

        dbContext.EventSheetShareLinks.Add(link);
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = actorUserId,
            ActorRole = actorRole,
            ActorDisplayName = actorDisplayName,
            ChangeType = EventSheetChangeTypes.ReadOnlyLinkCreated,
            EntityType = nameof(EventSheetShareLink),
            EntityId = link.Id,
            Summary = string.IsNullOrWhiteSpace(label)
                ? "Created a Read-Only Share Link."
                : $"Created a Read-Only Share Link ({label}).",
            TargetVisibility = changeVisibility,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return EventSheetResult.Ok(
            new CreatedReadOnlyShareLinkDto(
                Id: link.Id,
                Label: link.Label,
                RawToken: rawToken,
                RelativeUrl: $"/event-sheet/share/{rawToken}",
                ExpiresAtUtc: link.ExpiresAtUtc,
                CreatedAtUtc: link.CreatedAtUtc),
            StatusCodes.Status201Created);
    }

    private async Task RevokeLinkCoreAsync(
        AppDbContext dbContext,
        EventSheet sheet,
        EventSheetShareLink link,
        Guid? actorUserId,
        string actorRole,
        string actorDisplayName,
        string changeVisibility,
        CancellationToken cancellationToken)
    {
        if (link.RevokedAtUtc.HasValue)
        {
            return;
        }

        var nowUtc = _timeProvider.GetUtcNow();
        link.RevokedAtUtc = nowUtc;

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = actorUserId,
            ActorRole = actorRole,
            ActorDisplayName = actorDisplayName,
            ChangeType = EventSheetChangeTypes.ReadOnlyLinkRevoked,
            EntityType = nameof(EventSheetShareLink),
            EntityId = link.Id,
            Summary = string.IsNullOrWhiteSpace(link.Label)
                ? "Revoked a Read-Only Share Link."
                : $"Revoked Read-Only Share Link ({link.Label}).",
            TargetVisibility = changeVisibility,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> RegenerateLinkCoreAsync(
        AppDbContext dbContext,
        EventSheet sheet,
        EventSheetShareLink existing,
        Guid? actorUserId,
        string actorRole,
        string actorDisplayName,
        string changeVisibility,
        CancellationToken cancellationToken)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        if (!existing.RevokedAtUtc.HasValue)
        {
            existing.RevokedAtUtc = nowUtc;
            dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
            {
                Id = Guid.NewGuid(),
                TenantId = sheet.TenantId,
                EventSheetId = sheet.Id,
                ActorUserId = actorUserId,
                ActorRole = actorRole,
                ActorDisplayName = actorDisplayName,
                ChangeType = EventSheetChangeTypes.ReadOnlyLinkRevoked,
                EntityType = nameof(EventSheetShareLink),
                EntityId = existing.Id,
                Summary = string.IsNullOrWhiteSpace(existing.Label)
                    ? "Revoked a Read-Only Share Link during regeneration."
                    : $"Revoked Read-Only Share Link ({existing.Label}) during regeneration.",
                TargetVisibility = changeVisibility,
                CreatedAtUtc = nowUtc
            });
        }

        var expiresAtUtc = ComputeReadOnlyExpiryUtc(sheet, nowUtc);
        var rawToken = EventSheetTokenUtility.GenerateSecureToken();
        var tokenHash = EventSheetTokenUtility.HashToken(rawToken);
        var replacement = new EventSheetShareLink
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            TokenHash = tokenHash,
            Scope = SheetShareLinkScopes.ReadOnly,
            Label = existing.Label,
            ExpiresAtUtc = expiresAtUtc,
            CreatedByUserId = actorUserId,
            CreatedByRole = actorRole,
            CreatedAtUtc = nowUtc
        };

        dbContext.EventSheetShareLinks.Add(replacement);
        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = actorUserId,
            ActorRole = actorRole,
            ActorDisplayName = actorDisplayName,
            ChangeType = EventSheetChangeTypes.ReadOnlyLinkCreated,
            EntityType = nameof(EventSheetShareLink),
            EntityId = replacement.Id,
            Summary = string.IsNullOrWhiteSpace(replacement.Label)
                ? "Regenerated a Read-Only Share Link."
                : $"Regenerated Read-Only Share Link ({replacement.Label}).",
            TargetVisibility = changeVisibility,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return EventSheetResult.Ok(
            new CreatedReadOnlyShareLinkDto(
                Id: replacement.Id,
                Label: replacement.Label,
                RawToken: rawToken,
                RelativeUrl: $"/event-sheet/share/{rawToken}",
                ExpiresAtUtc: replacement.ExpiresAtUtc,
                CreatedAtUtc: replacement.CreatedAtUtc),
            StatusCodes.Status201Created);
    }

    // -------------------------------------------------------------------------
    // Couple authorization helpers
    // -------------------------------------------------------------------------

    private async Task<CoupleShareActorContext> AuthorizeCustomerAsync(
        Guid reservationId,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return CoupleShareActorContext.Fail(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return CoupleShareActorContext.Fail(StatusCodes.Status401Unauthorized, "Customer authentication is required.");
        }

        if (!_currentUserService.Roles.Contains(AppRoles.VenueCustomer, StringComparer.Ordinal)
            || !_currentUserService.TenantId.HasValue
            || _currentUserService.TenantId.Value != _tenantContext.TenantId.Value)
        {
            return CoupleShareActorContext.Fail(
                StatusCodes.Status403Forbidden,
                "You do not have customer access for this venue.");
        }

        if (reservationId == Guid.Empty)
        {
            return CoupleShareActorContext.Fail(StatusCodes.Status400BadRequest, "ReservationId is required.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var userId = _currentUserService.UserId.Value;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var reservation = await dbContext.EventReservations
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reservationId && r.TenantId == tenantId, cancellationToken);

        if (reservation is null)
        {
            return CoupleShareActorContext.Fail(StatusCodes.Status404NotFound, "Event reservation not found for this venue.");
        }

        if (!reservation.CustomerUserId.HasValue || reservation.CustomerUserId.Value != userId)
        {
            return CoupleShareActorContext.Fail(
                StatusCodes.Status403Forbidden,
                "You can only manage share links for your own reservation.");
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
                    return CoupleShareActorContext.Fail(
                        ensured.StatusCode,
                        ensured.ErrorMessage ?? "Unable to initialize event sheet.");
                }

                sheetId = ensured.Value.Id;
            }
            else
            {
                return CoupleShareActorContext.Fail(
                    StatusCodes.Status404NotFound,
                    $"No event sheet exists for reservation in status '{reservation.Status}'.");
            }
        }

        var displayName = !string.IsNullOrWhiteSpace(_currentUserService.FullName)
            ? _currentUserService.FullName.Trim()
            : !string.IsNullOrWhiteSpace(_currentUserService.Email)
                ? _currentUserService.Email.Trim()
                : "Event Host";

        return CoupleShareActorContext.Ok(tenantId, sheetId.Value, userId, displayName, isAuthenticatedCustomer: true);
    }

    private async Task<CoupleShareActorContext> AuthorizeCoupleTokenAsync(
        string? rawToken,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return CoupleShareActorContext.Fail(StatusCodes.Status404NotFound, InvalidCoupleTokenMessage);
        }

        if (string.IsNullOrWhiteSpace(rawToken) || rawToken.Trim().Length > 256)
        {
            return CoupleShareActorContext.Fail(StatusCodes.Status404NotFound, InvalidCoupleTokenMessage);
        }

        var tenantId = _tenantContext.TenantId.Value;
        var tokenHash = EventSheetTokenUtility.HashToken(rawToken);
        var nowUtc = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var link = await dbContext.EventSheetShareLinks
            .AsNoTracking()
            .FirstOrDefaultAsync(
                l => l.TokenHash == tokenHash
                     && l.Scope == SheetShareLinkScopes.CoupleEdit
                     && l.TenantId == tenantId
                     && l.RevokedAtUtc == null,
                cancellationToken);

        if (link is null || link.ExpiresAtUtc <= nowUtc)
        {
            return CoupleShareActorContext.Fail(StatusCodes.Status404NotFound, InvalidCoupleTokenMessage);
        }

        var leadName = await dbContext.EventSheets
            .AsNoTracking()
            .Where(s => s.Id == link.EventSheetId && s.TenantId == tenantId)
            .Select(s => s.Reservation != null && s.Reservation.Lead != null ? s.Reservation.Lead.FullName : null)
            .FirstOrDefaultAsync(cancellationToken);

        var displayName = !string.IsNullOrWhiteSpace(leadName)
            ? $"{leadName.Trim()} (Couple Link)"
            : "Couple (Edit Link)";

        return CoupleShareActorContext.Ok(tenantId, link.EventSheetId, userId: null, displayName, isAuthenticatedCustomer: false);
    }

    private static bool IsOwnedByCoupleActor(EventSheetShareLink link, CoupleShareActorContext auth)
    {
        if (!string.Equals(link.CreatedByRole, EventSheetActorRoles.Couple, StringComparison.Ordinal))
        {
            return false;
        }

        return auth.IsAuthenticatedCustomer
            ? link.CreatedByUserId.HasValue && link.CreatedByUserId.Value == auth.UserId
            : !link.CreatedByUserId.HasValue;
    }

    private sealed record CoupleShareActorContext(
        bool Succeeded,
        int StatusCode,
        string? ErrorMessage,
        Guid TenantId,
        Guid EventSheetId,
        Guid? UserId,
        string DisplayName,
        bool IsAuthenticatedCustomer)
    {
        public static CoupleShareActorContext Ok(
            Guid tenantId,
            Guid eventSheetId,
            Guid? userId,
            string displayName,
            bool isAuthenticatedCustomer) =>
            new(true, StatusCodes.Status200OK, null, tenantId, eventSheetId, userId, displayName, isAuthenticatedCustomer);

        public static CoupleShareActorContext Fail(int statusCode, string errorMessage) =>
            new(false, statusCode, errorMessage, Guid.Empty, Guid.Empty, null, string.Empty, false);
    }
}
