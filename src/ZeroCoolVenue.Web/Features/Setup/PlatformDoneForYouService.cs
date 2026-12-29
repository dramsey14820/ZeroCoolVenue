using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class PlatformDoneForYouService : IPlatformDoneForYouService
{
    private const int MaxClosedRequests = 50;
    private const int MaxQuoteNoteLength = 1000;
    private const int MaxPlatformNotesLength = 2000;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ICurrentUserService _currentUserService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PlatformDoneForYouService> _logger;

    public PlatformDoneForYouService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ICurrentUserService currentUserService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<PlatformDoneForYouService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _currentUserService = currentUserService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<PlatformDoneForYouQueueResponse>> GetQueueAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAdministrator)
        {
            return SetupResult.Fail<PlatformDoneForYouQueueResponse>(
                StatusCodes.Status403Forbidden,
                "Platform Administrator access is required to view the Done-For-You queue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var requests = await dbContext.DoneForYouRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(r => r.Tenant)
            .ToListAsync(cancellationToken);

        var tenantIds = requests.Select(r => r.TenantId).Distinct().ToList();
        var progressByTenant = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => tenantIds.Contains(p.TenantId))
            .ToDictionaryAsync(p => p.TenantId, cancellationToken);

        var activeSessions = await AdminAssistService.ResolveActiveSessionsAsync(
            dbContext,
            tenantIdFilter: null,
            adminUserIdFilter: _currentUserService.UserId,
            cancellationToken);
        var activeAssistTenantIds = activeSessions.Select(s => s.TenantId).ToHashSet();

        var activeRequests = requests
            .Where(r => DoneForYouStatusHelper.IsActive(r.Status))
            .OrderBy(r => r.RequestedAtUtc)
            .Select(r => MapQueueItem(r, progressByTenant.GetValueOrDefault(r.TenantId), activeAssistTenantIds.Contains(r.TenantId)))
            .ToList();

        var closedRequests = requests
            .Where(r => !DoneForYouStatusHelper.IsActive(r.Status))
            .OrderByDescending(r => r.UpdatedAtUtc)
            .Take(MaxClosedRequests)
            .Select(r => MapQueueItem(r, progressByTenant.GetValueOrDefault(r.TenantId), activeAssistTenantIds.Contains(r.TenantId)))
            .ToList();

        var quotedCount = requests.Count(r => string.Equals(r.Status, DoneForYouStatuses.Quoted, StringComparison.Ordinal));
        var inProgressCount = requests.Count(r => string.Equals(r.Status, DoneForYouStatuses.InProgress, StringComparison.Ordinal));
        var completedCount = requests.Count(r => string.Equals(r.Status, DoneForYouStatuses.Done, StringComparison.Ordinal));

        return SetupResult.Ok(new PlatformDoneForYouQueueResponse(
            DoneForYouEnabled: _policyOptions.DoneForYouEnabled,
            DisplayPriceCents: _policyOptions.DoneForYouDisplayPriceCents,
            ActiveCount: activeRequests.Count,
            QuotedCount: quotedCount,
            InProgressCount: inProgressCount,
            CompletedCount: completedCount,
            ActiveRequests: activeRequests,
            ClosedRequests: closedRequests,
            ActiveAssistSessions: activeSessions));
    }

    public async Task<SetupResult<PlatformDoneForYouQueueItemDto>> UpdateRequestAsync(
        Guid requestId,
        UpdateDoneForYouRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_currentUserService.IsAdministrator)
        {
            return SetupResult.Fail<PlatformDoneForYouQueueItemDto>(
                StatusCodes.Status403Forbidden,
                "Platform Administrator access is required to update Done-For-You requests.");
        }

        var normalizedStatus = request.Status?.Trim() ?? string.Empty;
        if (!DoneForYouStatuses.IsValid(normalizedStatus))
        {
            return SetupResult.Fail<PlatformDoneForYouQueueItemDto>(
                StatusCodes.Status400BadRequest,
                "Status must be one of Requested, Quoted, AcceptedPaid, InProgress, Done, or Declined.");
        }

        if (request.QuoteAmountCents.HasValue && request.QuoteAmountCents.Value < 0)
        {
            return SetupResult.Fail<PlatformDoneForYouQueueItemDto>(
                StatusCodes.Status400BadRequest,
                "QuoteAmountCents cannot be negative.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var entity = await dbContext.DoneForYouRequests
            .IgnoreQueryFilters()
            .Include(r => r.Tenant)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (entity is null)
        {
            return SetupResult.Fail<PlatformDoneForYouQueueItemDto>(
                StatusCodes.Status404NotFound,
                "Done-For-You request was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var previousStatus = entity.Status;

        entity.Status = normalizedStatus;
        entity.QuoteAmountCents = request.QuoteAmountCents;
        entity.QuoteNote = SetupGoLivePublishingHelper.NormalizeOptional(request.QuoteNote, MaxQuoteNoteLength);
        entity.PlatformNotes = SetupGoLivePublishingHelper.NormalizeOptional(request.PlatformNotes, MaxPlatformNotesLength);
        entity.UpdatedAtUtc = nowUtc;

        var otherStatuses = await dbContext.DoneForYouRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == entity.TenantId && r.Id != entity.Id)
            .Select(r => r.Status)
            .ToListAsync(cancellationToken);

        var hasActiveDfy = DoneForYouStatusHelper.IsActive(normalizedStatus)
            || otherStatuses.Any(DoneForYouStatusHelper.IsActive);

        var progress = await SetupGoLivePublishingHelper.EnsureProgressRowAsync(
            dbContext,
            entity.Tenant,
            nowUtc,
            cancellationToken);
        progress.HasActiveDoneForYou = hasActiveDfy;
        progress.LastActivityAtUtc = nowUtc;
        progress.UpdatedAtUtc = nowUtc;

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = entity.TenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = AppRoles.Administrator,
            IsAdminAssist = true,
            Action = "DoneForYouStatusUpdated",
            TargetType = "DoneForYouRequest",
            TargetKey = entity.Id.ToString("N"),
            Summary = $"Updated Done-For-You request status from '{previousStatus}' to '{normalizedStatus}'.",
            MetadataJson = JsonSerializer.Serialize(new
            {
                requestId = entity.Id,
                previousStatus,
                newStatus = normalizedStatus,
                quoteAmountCents = entity.QuoteAmountCents
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var activeSessions = await AdminAssistService.ResolveActiveSessionsAsync(
            dbContext,
            tenantIdFilter: entity.TenantId,
            adminUserIdFilter: _currentUserService.UserId,
            cancellationToken);

        var slugLog = entity.Tenant.Slug;
        LogDoneForYouUpdated(_logger, entity.Id, slugLog, previousStatus, normalizedStatus);

        return SetupResult.Ok(MapQueueItem(entity, progress, activeSessions.Count > 0));
    }

    private static PlatformDoneForYouQueueItemDto MapQueueItem(
        DoneForYouRequest entity,
        VenueSetupProgress? progress,
        bool hasActiveAssistSession)
    {
        var tenant = entity.Tenant;
        var setupState = progress?.State
            ?? (tenant.IsSitePublished ? SetupProgressStates.Live : SetupProgressStates.InSetup);

        return new PlatformDoneForYouQueueItemDto(
            Id: entity.Id,
            TenantId: entity.TenantId,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            SetupState: setupState,
            Scope: entity.Scope,
            StepKeys: SetupDoneForYouService.ParseStepKeys(entity.StepKeysJson),
            ContactPreference: entity.ContactPreference,
            ContactValue: entity.ContactValue,
            Status: entity.Status,
            IsActive: DoneForYouStatusHelper.IsActive(entity.Status),
            QuoteAmountCents: entity.QuoteAmountCents,
            QuoteNote: entity.QuoteNote,
            PlatformNotes: entity.PlatformNotes,
            RequestedAtUtc: entity.RequestedAtUtc,
            UpdatedAtUtc: entity.UpdatedAtUtc,
            AdminSetupUrl: $"/admin/setup?venue={tenant.Slug}",
            HasActiveAssistSession: hasActiveAssistSession);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Updated Done-For-You request {RequestId} for venue '{Slug}' from '{PreviousStatus}' to '{NewStatus}'.")]
    private static partial void LogDoneForYouUpdated(ILogger logger, Guid requestId, string slug, string previousStatus, string newStatus);
}
