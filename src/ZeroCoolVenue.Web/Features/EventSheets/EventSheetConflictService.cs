using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public sealed class EventSheetConflictService : IEventSheetConflictService
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly EventSheetPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;

    public EventSheetConflictService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IOptions<EventSheetPolicyOptions> policyOptions,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
    }

    public async Task<EventSheetResult<IReadOnlyList<EventSheetConflictWarningDto>>> GetWarningsAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default)
    {
        var auth = await AuthorizeVenueAsync(requireWrite: false, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<IReadOnlyList<EventSheetConflictWarningDto>>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<IReadOnlyList<EventSheetConflictWarningDto>>(
                StatusCodes.Status400BadRequest,
                "ReservationId is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .AsNoTracking()
            .Include(s => s.TimelineItems)
            .Include(s => s.VendorEntries)
            .Include(s => s.WarningAcks)
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<IReadOnlyList<EventSheetConflictWarningDto>>(
                StatusCodes.Status404NotFound,
                "Event sheet not found for this reservation.");
        }

        var warnings = EventSheetConflictEvaluator.Evaluate(sheet, _policyOptions);
        return EventSheetResult.Ok(warnings);
    }

    public async Task<EventSheetResult<EventSheetConflictWarningDto>> AcknowledgeWarningAsync(
        Guid reservationId,
        AcknowledgeWarningRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var auth = await AuthorizeVenueAsync(requireWrite: true, cancellationToken);
        if (!auth.Succeeded)
        {
            return EventSheetResult.Fail<EventSheetConflictWarningDto>(auth.StatusCode, auth.ErrorMessage!);
        }

        if (reservationId == Guid.Empty)
        {
            return EventSheetResult.Fail<EventSheetConflictWarningDto>(
                StatusCodes.Status400BadRequest,
                "ReservationId is required.");
        }

        var code = request.WarningCode?.Trim() ?? string.Empty;
        if (!EventSheetWarningCodes.IsValid(code))
        {
            return EventSheetResult.Fail<EventSheetConflictWarningDto>(
                StatusCodes.Status400BadRequest,
                "WarningCode is invalid.");
        }

        var fingerprint = request.WarningFingerprint?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(fingerprint) || fingerprint.Length > 128)
        {
            return EventSheetResult.Fail<EventSheetConflictWarningDto>(
                StatusCodes.Status400BadRequest,
                "WarningFingerprint is required.");
        }

        var reason = request.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason))
        {
            return EventSheetResult.Fail<EventSheetConflictWarningDto>(
                StatusCodes.Status400BadRequest,
                "A reason is required to acknowledge a conflict warning.");
        }

        if (reason.Length > 500)
        {
            reason = reason[..500];
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sheet = await dbContext.EventSheets
            .Include(s => s.TimelineItems)
            .Include(s => s.VendorEntries)
            .Include(s => s.WarningAcks)
            .FirstOrDefaultAsync(s => s.ReservationId == reservationId, cancellationToken);

        if (sheet is null)
        {
            return EventSheetResult.Fail<EventSheetConflictWarningDto>(
                StatusCodes.Status404NotFound,
                "Event sheet not found for this reservation.");
        }

        if (string.Equals(sheet.State, EventSheetStates.Archived, StringComparison.Ordinal))
        {
            return EventSheetResult.Fail<EventSheetConflictWarningDto>(
                StatusCodes.Status409Conflict,
                "Archived event sheets are read-only and warnings cannot be acknowledged.");
        }

        var evaluated = EventSheetConflictEvaluator.Evaluate(sheet, _policyOptions);
        var matchingWarning = evaluated.FirstOrDefault(w =>
            string.Equals(w.Code, code, StringComparison.Ordinal)
            && string.Equals(w.Fingerprint, fingerprint, StringComparison.Ordinal));

        if (matchingWarning is null)
        {
            return EventSheetResult.Fail<EventSheetConflictWarningDto>(
                StatusCodes.Status404NotFound,
                "Matching active conflict warning was not found on this event sheet.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        foreach (var prior in sheet.WarningAcks.Where(a =>
                     a.IsActive
                     && string.Equals(a.WarningCode, code, StringComparison.Ordinal)
                     && string.Equals(a.WarningFingerprint, fingerprint, StringComparison.Ordinal)))
        {
            prior.IsActive = false;
        }

        var ack = new EventSheetWarningAck
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            WarningCode = code,
            WarningFingerprint = fingerprint,
            Reason = reason,
            AcknowledgedByUserId = auth.UserId,
            AcknowledgedByLabel = auth.DisplayName,
            AcknowledgedAtUtc = nowUtc,
            IsActive = true
        };

        dbContext.EventSheetWarningAcks.Add(ack);
        sheet.UpdatedAtUtc = nowUtc;

        dbContext.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = sheet.TenantId,
            EventSheetId = sheet.Id,
            ActorUserId = auth.UserId,
            ActorRole = auth.ActorRole,
            ActorDisplayName = auth.DisplayName,
            ChangeType = EventSheetChangeTypes.WarningAcknowledged,
            EntityType = nameof(EventSheetWarningAck),
            EntityId = ack.Id,
            Summary = $"Acknowledged warning {code}: {reason}",
            NewValue = reason,
            TargetVisibility = TimelineVisibilities.VenueOnly,
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return EventSheetResult.Ok(matchingWarning with
        {
            IsAcknowledged = true,
            AcknowledgedReason = reason,
            AcknowledgedByLabel = auth.DisplayName,
            AcknowledgedAtUtc = nowUtc
        });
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
                "Venue Manager or Owner role is required to acknowledge conflict warnings.");
        }

        var actorRole = VenueMembershipRoles.IsOwner(effectiveRole)
            ? EventSheetActorRoles.VenueOwner
            : canWrite
                ? EventSheetActorRoles.VenueManager
                : EventSheetActorRoles.VenueReadOnly;

        return VenueActorAuthorization.Ok(userId, actorRole, displayName, canWrite);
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
