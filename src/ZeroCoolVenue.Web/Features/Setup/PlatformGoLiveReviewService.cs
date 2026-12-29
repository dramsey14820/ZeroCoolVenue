using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class PlatformGoLiveReviewService : IPlatformGoLiveReviewService
{
    private const int MaxReviewerNoteLength = 2000;
    private const int MaxRecentDecisions = 50;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ICurrentUserService _currentUserService;
    private readonly ITenantResolver _tenantResolver;
    private readonly INotificationService _notificationService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TenancyOptions _tenancyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PlatformGoLiveReviewService> _logger;

    public PlatformGoLiveReviewService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ICurrentUserService currentUserService,
        ITenantResolver tenantResolver,
        INotificationService notificationService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        IOptions<TenancyOptions> tenancyOptions,
        TimeProvider timeProvider,
        ILogger<PlatformGoLiveReviewService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(tenancyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _currentUserService = currentUserService;
        _tenantResolver = tenantResolver;
        _notificationService = notificationService;
        _policyOptions = policyOptions.Value;
        _tenancyOptions = tenancyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<PlatformGoLiveQueueResponse>> GetReviewQueueAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAdministrator)
        {
            return SetupResult.Fail<PlatformGoLiveQueueResponse>(
                StatusCodes.Status403Forbidden,
                "Platform Administrator access is required to view the Go-Live Review Queue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var reviews = await dbContext.GoLiveReviews
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(r => r.Tenant)
            .ThenInclude(t => t.Domains)
            .ToListAsync(cancellationToken);

        var tenantIds = reviews.Select(r => r.TenantId).Distinct().ToList();
        var progressByTenant = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => tenantIds.Contains(p.TenantId))
            .ToDictionaryAsync(p => p.TenantId, cancellationToken);

        var pending = reviews
            .Where(r => string.Equals(r.Decision, GoLiveReviewDecisions.Pending, StringComparison.Ordinal))
            .OrderBy(r => r.RequestedAtUtc)
            .Select(r => MapQueueItem(r, progressByTenant.GetValueOrDefault(r.TenantId)))
            .ToList();

        var recentDecisions = reviews
            .Where(r => !string.Equals(r.Decision, GoLiveReviewDecisions.Pending, StringComparison.Ordinal))
            .OrderByDescending(r => r.DecidedAtUtc ?? r.RequestedAtUtc)
            .Take(MaxRecentDecisions)
            .Select(r => MapQueueItem(r, progressByTenant.GetValueOrDefault(r.TenantId)))
            .ToList();

        var approvedCount = reviews.Count(r => string.Equals(r.Decision, GoLiveReviewDecisions.Approved, StringComparison.Ordinal));
        var changesCount = reviews.Count(r => string.Equals(r.Decision, GoLiveReviewDecisions.ChangesRequested, StringComparison.Ordinal));

        var defaultGate = GoLiveGateModes.IsValid(_policyOptions.DefaultGoLiveGateMode)
            ? _policyOptions.DefaultGoLiveGateMode.Trim()
            : GoLiveGateModes.FirstGoLiveOnly;

        return SetupResult.Ok(new PlatformGoLiveQueueResponse(
            PlatformDefaultGateMode: defaultGate,
            PendingCount: pending.Count,
            ChangesRequestedCount: changesCount,
            ApprovedCount: approvedCount,
            PendingReviews: pending,
            RecentDecisions: recentDecisions));
    }

    public async Task<SetupResult<PlatformGoLiveQueueItemDto>> ApproveReviewAsync(
        Guid reviewId,
        DecideGoLiveReviewRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAdministrator)
        {
            return SetupResult.Fail<PlatformGoLiveQueueItemDto>(
                StatusCodes.Status403Forbidden,
                "Platform Administrator access is required to approve a go-live review.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var review = await dbContext.GoLiveReviews
            .IgnoreQueryFilters()
            .Include(r => r.Tenant)
            .ThenInclude(t => t.Domains)
            .FirstOrDefaultAsync(r => r.Id == reviewId, cancellationToken);

        if (review is null)
        {
            return SetupResult.Fail<PlatformGoLiveQueueItemDto>(
                StatusCodes.Status404NotFound,
                "Go-live review record was not found.");
        }

        if (!string.Equals(review.Decision, GoLiveReviewDecisions.Pending, StringComparison.Ordinal))
        {
            return SetupResult.Fail<PlatformGoLiveQueueItemDto>(
                StatusCodes.Status409Conflict,
                "This go-live review has already been decided and cannot be modified.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var note = SetupGoLivePublishingHelper.NormalizeOptional(request?.Note, MaxReviewerNoteLength);
        var tenant = review.Tenant;
        var progress = await SetupGoLivePublishingHelper.EnsureProgressRowAsync(dbContext, tenant, nowUtc, cancellationToken);

        review.Decision = GoLiveReviewDecisions.Approved;
        review.DecidedByUserId = _currentUserService.UserId;
        review.DecidedAtUtc = nowUtc;
        if (note is not null)
        {
            review.Note = note;
        }

        await SetupGoLivePublishingHelper.PublishTenantForGoLiveAsync(
            dbContext,
            tenant,
            progress,
            review.GateModeApplied,
            _currentUserService.UserId,
            _currentUserService.FullName,
            AppRoles.Administrator,
            nowUtc,
            cancellationToken);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            ActorUserId = _currentUserService.UserId,
            ActorRole = AppRoles.Administrator,
            IsAdminAssist = true,
            Action = "GoLiveApproved",
            TargetType = "GoLiveReview",
            TargetKey = review.Id.ToString("N"),
            Summary = "Platform Administrator approved go-live review and published venue website.",
            MetadataJson = JsonSerializer.Serialize(new { reviewId = review.Id, note }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        SetupGoLivePublishingHelper.EvictTenantCaches(_tenantResolver, tenant);

        var ownerEmail = await SetupGoLivePublishingHelper.ResolveOwnerNotificationEmailAsync(dbContext, tenant, cancellationToken);
        if (!string.IsNullOrWhiteSpace(ownerEmail))
        {
            var siteUrl = SetupGoLivePublishingHelper.BuildVenueHostUrl(tenant, _tenancyOptions, preview: false);
            await DispatchDecisionEmailAsync(
                tenant,
                ownerEmail,
                NotificationTemplates.SetupGoLiveApproved,
                new Dictionary<string, string>
                {
                    ["VenueName"] = tenant.Name,
                    ["ReviewerNote"] = note ?? string.Empty,
                    ["SiteUrl"] = siteUrl
                },
                cancellationToken);
        }

        var slugLog = tenant.Slug;
        LogReviewApproved(_logger, review.Id, slugLog);
        return SetupResult.Ok(MapQueueItem(review, progress));
    }

    public async Task<SetupResult<PlatformGoLiveQueueItemDto>> RequestChangesAsync(
        Guid reviewId,
        DecideGoLiveReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_currentUserService.IsAdministrator)
        {
            return SetupResult.Fail<PlatformGoLiveQueueItemDto>(
                StatusCodes.Status403Forbidden,
                "Platform Administrator access is required to request changes on a go-live review.");
        }

        var note = SetupGoLivePublishingHelper.NormalizeOptional(request.Note, MaxReviewerNoteLength);
        if (string.IsNullOrWhiteSpace(note))
        {
            return SetupResult.Fail<PlatformGoLiveQueueItemDto>(
                StatusCodes.Status400BadRequest,
                "Clear reviewer feedback notes are required when requesting changes.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var review = await dbContext.GoLiveReviews
            .IgnoreQueryFilters()
            .Include(r => r.Tenant)
            .ThenInclude(t => t.Domains)
            .FirstOrDefaultAsync(r => r.Id == reviewId, cancellationToken);

        if (review is null)
        {
            return SetupResult.Fail<PlatformGoLiveQueueItemDto>(
                StatusCodes.Status404NotFound,
                "Go-live review record was not found.");
        }

        if (!string.Equals(review.Decision, GoLiveReviewDecisions.Pending, StringComparison.Ordinal))
        {
            return SetupResult.Fail<PlatformGoLiveQueueItemDto>(
                StatusCodes.Status409Conflict,
                "This go-live review has already been decided and cannot be modified.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var tenant = review.Tenant;
        var progress = await SetupGoLivePublishingHelper.EnsureProgressRowAsync(dbContext, tenant, nowUtc, cancellationToken);

        review.Decision = GoLiveReviewDecisions.ChangesRequested;
        review.DecidedByUserId = _currentUserService.UserId;
        review.DecidedAtUtc = nowUtc;
        review.Note = note;

        if (!tenant.IsSitePublished)
        {
            progress.State = SetupProgressStates.ChangesRequested;
        }

        progress.LastActivityAtUtc = nowUtc;
        progress.UpdatedAtUtc = nowUtc;

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            ActorUserId = _currentUserService.UserId,
            ActorRole = AppRoles.Administrator,
            IsAdminAssist = true,
            Action = "GoLiveChangesRequested",
            TargetType = "GoLiveReview",
            TargetKey = review.Id.ToString("N"),
            Summary = "Platform Administrator requested changes prior to go-live.",
            MetadataJson = JsonSerializer.Serialize(new { reviewId = review.Id, note }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var ownerEmail = await SetupGoLivePublishingHelper.ResolveOwnerNotificationEmailAsync(dbContext, tenant, cancellationToken);
        if (!string.IsNullOrWhiteSpace(ownerEmail))
        {
            await DispatchDecisionEmailAsync(
                tenant,
                ownerEmail,
                NotificationTemplates.SetupGoLiveChangesRequested,
                new Dictionary<string, string>
                {
                    ["VenueName"] = tenant.Name,
                    ["ReviewerNote"] = note,
                    ["SetupUrl"] = "/admin/setup/go-live"
                },
                cancellationToken);
        }

        var slugLog = tenant.Slug;
        LogReviewChangesRequested(_logger, review.Id, slugLog);
        return SetupResult.Ok(MapQueueItem(review, progress));
    }

    public async Task<SetupResult<string>> UpdateTenantGateModeOverrideAsync(
        Guid tenantId,
        UpdateVenueGoLiveGateModeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_currentUserService.IsAdministrator)
        {
            return SetupResult.Fail<string>(
                StatusCodes.Status403Forbidden,
                "Platform Administrator access is required to change a venue's go-live gate mode.");
        }

        var normalizedOverride = string.IsNullOrWhiteSpace(request.GateModeOverride)
            ? null
            : request.GateModeOverride.Trim();

        if (normalizedOverride is not null && !GoLiveGateModes.IsValid(normalizedOverride))
        {
            return SetupResult.Fail<string>(
                StatusCodes.Status400BadRequest,
                "GateModeOverride must be empty (platform default), ReviewRequired, FirstGoLiveOnly, or AutoApprove.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<string>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        tenant.GoLiveGateModeOverride = normalizedOverride;

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            ActorUserId = _currentUserService.UserId,
            ActorRole = AppRoles.Administrator,
            IsAdminAssist = true,
            Action = "GoLiveGateModeUpdated",
            TargetType = "Tenant",
            TargetKey = tenant.Slug,
            Summary = normalizedOverride is null
                ? "Reset venue go-live gate mode to platform default."
                : $"Updated venue go-live gate mode override to '{normalizedOverride}'.",
            MetadataJson = JsonSerializer.Serialize(new { gateModeOverride = normalizedOverride }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        SetupGoLivePublishingHelper.EvictTenantCaches(_tenantResolver, tenant);

        var effectiveMode = SetupChecklistService.ResolveEffectiveGoLiveGateMode(tenant, _policyOptions);
        var slugLog = tenant.Slug;
        LogGateModeUpdated(_logger, slugLog, effectiveMode);
        return SetupResult.Ok(effectiveMode);
    }

    private PlatformGoLiveQueueItemDto MapQueueItem(GoLiveReview review, VenueSetupProgress? progress)
    {
        var snapshot = SetupGoLivePublishingHelper.DeserializeSnapshot(review.ChecklistSnapshotJson);
        var tenant = review.Tenant;
        var primaryHost = SetupGoLivePublishingHelper.ResolvePrimaryHostName(tenant);
        var previewUrl = SetupGoLivePublishingHelper.BuildVenueHostUrl(tenant, _tenancyOptions, preview: true);
        var state = progress?.State ?? (tenant.IsSitePublished ? SetupProgressStates.Live : SetupProgressStates.InSetup);

        return new PlatformGoLiveQueueItemDto(
            ReviewId: review.Id,
            TenantId: review.TenantId,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            PrimaryHostName: primaryHost,
            PreviewUrl: previewUrl,
            SetupState: state,
            IsSitePublished: tenant.IsSitePublished,
            Decision: review.Decision,
            GateModeApplied: review.GateModeApplied,
            TenantGateModeOverride: tenant.GoLiveGateModeOverride,
            RequestedAtUtc: review.RequestedAtUtc,
            DecidedAtUtc: review.DecidedAtUtc,
            Note: review.Note,
            ProgressPercent: snapshot.ProgressPercent,
            WarningCount: snapshot.Warnings.Count,
            ContractDeferred: snapshot.ContractDeferred,
            PendingVendorCount: snapshot.PendingVendorCount,
            TranslationNeededCount: snapshot.TranslationNeededCount,
            PlaceholderWarningCount: snapshot.PlaceholderWarningCount,
            WarningsSnapshot: snapshot.Warnings);
    }

    private async Task DispatchDecisionEmailAsync(
        Tenant tenant,
        string ownerEmail,
        string templateType,
        IReadOnlyDictionary<string, string> tokens,
        CancellationToken cancellationToken)
    {
        try
        {
            await _notificationService.SendTemplatedEmailForTenantAsync(
                tenant.Id,
                new SendTemplatedEmailRequest(ownerEmail, templateType, tokens),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var slug = tenant.Slug;
            LogDecisionNotificationWarning(_logger, templateType, slug, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Approved go-live review {ReviewId} and published venue '{Slug}'.")]
    private static partial void LogReviewApproved(ILogger logger, Guid reviewId, string slug);

    [LoggerMessage(Level = LogLevel.Information, Message = "Requested changes on go-live review {ReviewId} for venue '{Slug}'.")]
    private static partial void LogReviewChangesRequested(ILogger logger, Guid reviewId, string slug);

    [LoggerMessage(Level = LogLevel.Information, Message = "Updated go-live gate mode for venue '{Slug}' to effective mode '{EffectiveMode}'.")]
    private static partial void LogGateModeUpdated(ILogger logger, string slug, string effectiveMode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to send go-live decision notification '{TemplateType}' for venue '{Slug}'.")]
    private static partial void LogDecisionNotificationWarning(ILogger logger, string templateType, string slug, Exception ex);
}
