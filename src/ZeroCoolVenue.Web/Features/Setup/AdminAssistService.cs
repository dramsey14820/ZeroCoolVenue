using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class AdminAssistService : IAdminAssistService
{
    private const int MaxReasonLength = 500;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AdminAssistService> _logger;

    public AdminAssistService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        TimeProvider timeProvider,
        ILogger<AdminAssistService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<AdminAssistBannerStateDto>> GetCurrentVenueAssistStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var isAdmin = _currentUserService.IsAdministrator;
        if (!_tenantContext.IsResolved || _tenantContext.IsPlatformRoot || !_tenantContext.TenantId.HasValue)
        {
            return SetupResult.Ok(new AdminAssistBannerStateDto(
                IsPlatformAdministrator: isAdmin,
                HasActiveSession: false,
                ActiveSession: null,
                CurrentTenantId: null,
                CurrentVenueName: null,
                CurrentVenueSlug: null));
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        var activeSessions = await ResolveActiveSessionsAsync(
            dbContext,
            tenantIdFilter: tenantId,
            adminUserIdFilter: isAdmin ? _currentUserService.UserId : null,
            cancellationToken);

        var activeSession = activeSessions.Count > 0 ? activeSessions[0] : null;

        return SetupResult.Ok(new AdminAssistBannerStateDto(
            IsPlatformAdministrator: isAdmin,
            HasActiveSession: activeSession is not null,
            ActiveSession: activeSession,
            CurrentTenantId: tenant?.Id ?? tenantId,
            CurrentVenueName: tenant?.Name ?? _tenantContext.Name,
            CurrentVenueSlug: tenant?.Slug ?? _tenantContext.Slug));
    }

    public async Task<SetupResult<AdminAssistSessionDto>> StartAssistSessionAsync(
        Guid tenantId,
        StartAdminAssistRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAdministrator || !_currentUserService.UserId.HasValue)
        {
            return SetupResult.Fail<AdminAssistSessionDto>(
                StatusCodes.Status403Forbidden,
                "Platform Administrator access is required to start Audited Admin Assist Mode.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<AdminAssistSessionDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        if (request?.DoneForYouRequestId.HasValue == true)
        {
            var dfyExists = await dbContext.DoneForYouRequests
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(
                    r => r.Id == request.DoneForYouRequestId.Value && r.TenantId == tenantId,
                    cancellationToken);

            if (!dfyExists)
            {
                return SetupResult.Fail<AdminAssistSessionDto>(
                    StatusCodes.Status400BadRequest,
                    "The referenced Done-For-You request does not belong to this venue.");
            }
        }

        var adminUserId = _currentUserService.UserId.Value;
        var existingSessions = await ResolveActiveSessionsAsync(
            dbContext,
            tenantIdFilter: tenantId,
            adminUserIdFilter: adminUserId,
            cancellationToken);

        if (existingSessions.Count > 0)
        {
            return SetupResult.Ok(existingSessions[0]);
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var sessionId = Guid.NewGuid().ToString("N");
        var reason = SetupGoLivePublishingHelper.NormalizeOptional(request?.Reason, MaxReasonLength);
        var adminName = string.IsNullOrWhiteSpace(_currentUserService.FullName)
            ? (_currentUserService.Email ?? "Platform Administrator")
            : _currentUserService.FullName.Trim();
        var adminEmail = _currentUserService.Email;

        var metadata = new AdminAssistMetadata(
            SessionId: sessionId,
            AdminName: adminName,
            AdminEmail: adminEmail,
            Reason: reason,
            DoneForYouRequestId: request?.DoneForYouRequestId);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = adminUserId,
            ActorRole = AppRoles.Administrator,
            IsAdminAssist = true,
            Action = AdminAssistAuditActions.Started,
            TargetType = "AdminAssistSession",
            TargetKey = sessionId,
            Summary = string.IsNullOrWhiteSpace(reason)
                ? $"{adminName} started Audited Admin Assist Mode."
                : $"{adminName} started Audited Admin Assist Mode: {reason}",
            MetadataJson = JsonSerializer.Serialize(metadata, JsonOptions),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var slugLog = tenant.Slug;
        LogAssistStarted(_logger, adminUserId, slugLog, sessionId);

        return SetupResult.Ok(new AdminAssistSessionDto(
            SessionId: sessionId,
            TenantId: tenant.Id,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            AdminUserId: adminUserId,
            AdminName: adminName,
            AdminEmail: adminEmail,
            Reason: reason,
            DoneForYouRequestId: request?.DoneForYouRequestId,
            StartedAtUtc: nowUtc,
            AdminSetupUrl: $"/admin/setup?venue={tenant.Slug}"));
    }

    public async Task<SetupResult<bool>> EndAssistSessionAsync(
        Guid tenantId,
        EndAdminAssistRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAdministrator || !_currentUserService.UserId.HasValue)
        {
            return SetupResult.Fail<bool>(
                StatusCodes.Status403Forbidden,
                "Platform Administrator access is required to end Audited Admin Assist Mode.");
        }

        var adminUserId = _currentUserService.UserId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var activeSessions = await ResolveActiveSessionsAsync(
            dbContext,
            tenantIdFilter: tenantId,
            adminUserIdFilter: adminUserId,
            cancellationToken);

        if (activeSessions.Count == 0)
        {
            return SetupResult.Fail<bool>(
                StatusCodes.Status404NotFound,
                "No active Audited Admin Assist session was found for this venue.");
        }

        var active = activeSessions[0];
        var nowUtc = _timeProvider.GetUtcNow();
        var summaryNote = SetupGoLivePublishingHelper.NormalizeOptional(request?.SummaryNote, MaxReasonLength);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = adminUserId,
            ActorRole = AppRoles.Administrator,
            IsAdminAssist = true,
            Action = AdminAssistAuditActions.Ended,
            TargetType = "AdminAssistSession",
            TargetKey = active.SessionId,
            Summary = string.IsNullOrWhiteSpace(summaryNote)
                ? $"{active.AdminName} exited Audited Admin Assist Mode."
                : $"{active.AdminName} exited Audited Admin Assist Mode: {summaryNote}",
            MetadataJson = JsonSerializer.Serialize(new { sessionId = active.SessionId, summaryNote }, JsonOptions),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var slugLog = active.VenueSlug;
        LogAssistEnded(_logger, adminUserId, slugLog, active.SessionId);

        return SetupResult.Ok(true);
    }

    public async Task<SetupResult<IReadOnlyList<AdminAssistSessionDto>>> GetActiveAdminSessionsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAdministrator || !_currentUserService.UserId.HasValue)
        {
            return SetupResult.Fail<IReadOnlyList<AdminAssistSessionDto>>(
                StatusCodes.Status403Forbidden,
                "Platform Administrator access is required to view active Admin Assist sessions.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var sessions = await ResolveActiveSessionsAsync(
            dbContext,
            tenantIdFilter: null,
            adminUserIdFilter: _currentUserService.UserId,
            cancellationToken);

        return SetupResult.Ok(sessions);
    }

    internal static async Task<IReadOnlyList<AdminAssistSessionDto>> ResolveActiveSessionsAsync(
        AppDbContext dbContext,
        Guid? tenantIdFilter,
        Guid? adminUserIdFilter,
        CancellationToken cancellationToken)
    {
        var query = dbContext.SetupAuditEntries
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.Action == AdminAssistAuditActions.Started || a.Action == AdminAssistAuditActions.Ended);

        if (tenantIdFilter.HasValue)
        {
            query = query.Where(a => a.TenantId == tenantIdFilter.Value);
        }

        if (adminUserIdFilter.HasValue)
        {
            query = query.Where(a => a.ActorUserId == adminUserIdFilter.Value);
        }

        var entries = await query.ToListAsync(cancellationToken);
        if (entries.Count == 0)
        {
            return [];
        }

        var latestStarted = entries
            .Where(e => e.ActorUserId.HasValue)
            .GroupBy(e => (e.TenantId, ActorUserId: e.ActorUserId!.Value))
            .Select(g => g
                .OrderByDescending(e => e.CreatedAtUtc)
                .ThenByDescending(e => string.Equals(e.Action, AdminAssistAuditActions.Ended, StringComparison.Ordinal))
                .First())
            .Where(e => string.Equals(e.Action, AdminAssistAuditActions.Started, StringComparison.Ordinal))
            .OrderByDescending(e => e.CreatedAtUtc)
            .ToList();

        if (latestStarted.Count == 0)
        {
            return [];
        }

        var tenantIds = latestStarted.Select(e => e.TenantId).Distinct().ToList();
        var tenantsById = await dbContext.Tenants
            .AsNoTracking()
            .Where(t => tenantIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, cancellationToken);

        var result = new List<AdminAssistSessionDto>(latestStarted.Count);
        foreach (var entry in latestStarted)
        {
            if (!tenantsById.TryGetValue(entry.TenantId, out var tenant))
            {
                continue;
            }

            var meta = TryDeserializeMetadata(entry.MetadataJson);
            var sessionId = !string.IsNullOrWhiteSpace(entry.TargetKey)
                ? entry.TargetKey
                : (meta?.SessionId ?? entry.Id.ToString("N"));

            result.Add(new AdminAssistSessionDto(
                SessionId: sessionId,
                TenantId: tenant.Id,
                VenueName: tenant.Name,
                VenueSlug: tenant.Slug,
                AdminUserId: entry.ActorUserId!.Value,
                AdminName: string.IsNullOrWhiteSpace(meta?.AdminName) ? "Platform Administrator" : meta.AdminName,
                AdminEmail: meta?.AdminEmail,
                Reason: meta?.Reason,
                DoneForYouRequestId: meta?.DoneForYouRequestId,
                StartedAtUtc: entry.CreatedAtUtc,
                AdminSetupUrl: $"/admin/setup?venue={tenant.Slug}"));
        }

        return result;
    }

    private static AdminAssistMetadata? TryDeserializeMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AdminAssistMetadata>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record AdminAssistMetadata(
        string SessionId,
        string AdminName,
        string? AdminEmail,
        string? Reason,
        Guid? DoneForYouRequestId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminUserId} started Audited Admin Assist Mode on venue '{Slug}' (session {SessionId}).")]
    private static partial void LogAssistStarted(ILogger logger, Guid adminUserId, string slug, string sessionId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin {AdminUserId} exited Audited Admin Assist Mode on venue '{Slug}' (session {SessionId}).")]
    private static partial void LogAssistEnded(ILogger logger, Guid adminUserId, string slug, string sessionId);
}
