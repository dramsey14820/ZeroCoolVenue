using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class OnboardingMetricsService : IOnboardingMetricsService
{
    private static readonly HashSet<string> ValidStepKeys = new(SetupStepKeys.DefaultOrder, StringComparer.Ordinal);
    private static readonly char[] FormulaTriggerChars = ['=', '+', '-', '@', '\t', '\r'];

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUser;
    private readonly IVenueMembershipService _membershipService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OnboardingMetricsService> _logger;

    public OnboardingMetricsService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUser,
        IVenueMembershipService membershipService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<OnboardingMetricsService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _membershipService = membershipService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<OwnerActivityAckDto>> RecordOwnerStepActivityAsync(
        RecordOwnerActivityRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_currentUser.IsAuthenticated || !_currentUser.UserId.HasValue)
        {
            return SetupResult.Fail<OwnerActivityAckDto>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required to record setup activity.");
        }

        if (!_tenantContext.TenantId.HasValue)
        {
            return SetupResult.Fail<OwnerActivityAckDto>(
                StatusCodes.Status400BadRequest,
                "An active venue context is required.");
        }

        var normalizedStepKey = NormalizeAndValidateStepKey(request.StepKey, out var stepKeyValid);
        if (!stepKeyValid)
        {
            return SetupResult.Fail<OwnerActivityAckDto>(
                StatusCodes.Status400BadRequest,
                $"Unknown setup step key '{request.StepKey}'.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var userId = _currentUser.UserId.Value;

        if (_currentUser.IsAdministrator)
        {
            return SetupResult.Fail<OwnerActivityAckDto>(
                StatusCodes.Status403Forbidden,
                "Owner activity pings apply only to venue owners and staff; administrators record time via admin timers, manual logs, or review-queue capture.");
        }

        var membership = await _membershipService.GetMembershipAsync(userId, tenantId, cancellationToken);
        if (membership is null || !membership.IsActive)
        {
            return SetupResult.Fail<OwnerActivityAckDto>(
                StatusCodes.Status403Forbidden,
                "You do not have active access to this venue.");
        }

        var actorType = string.Equals(membership.Role, VenueMembershipRoles.Owner, StringComparison.Ordinal)
            ? OnboardingActorTypes.Owner
            : OnboardingActorTypes.Staff;

        var nowUtc = _timeProvider.GetUtcNow();
        var idleGapMinutes = Math.Max(1, _policyOptions.IdleGapExclusionMinutes);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<OwnerActivityAckDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var recentEntries = await dbContext.OnboardingTimeEntries
            .IgnoreQueryFilters()
            .Where(e => e.TenantId == tenantId
                        && e.ActorType == actorType
                        && e.ActorUserId == userId
                        && e.StepKey == normalizedStepKey
                        && e.Source == OnboardingTimeSources.Automatic)
            .ToListAsync(cancellationToken);

        var latestEntry = recentEntries
            .OrderByDescending(e => e.EndedAtUtc ?? e.StartedAtUtc)
            .FirstOrDefault();

        OnboardingTimeEntry targetEntry;
        bool startedNewWindow;

        if (latestEntry is null)
        {
            startedNewWindow = true;
            targetEntry = new OnboardingTimeEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ActorType = actorType,
                ActorUserId = userId,
                StepKey = normalizedStepKey,
                StartedAtUtc = nowUtc,
                EndedAtUtc = nowUtc,
                ActiveMinutes = 1,
                Source = OnboardingTimeSources.Automatic,
                IsDoneForYou = false,
                Note = null,
                CreatedAtUtc = nowUtc
            };
            dbContext.OnboardingTimeEntries.Add(targetEntry);
        }
        else
        {
            var previousUtc = latestEntry.EndedAtUtc ?? latestEntry.StartedAtUtc;
            var deltaMinutes = OnboardingActiveTimeCalculator.CalculateIncrementalDeltaMinutes(
                previousUtc,
                nowUtc,
                idleGapMinutes,
                out startedNewWindow);

            if (startedNewWindow)
            {
                targetEntry = new OnboardingTimeEntry
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    ActorType = actorType,
                    ActorUserId = userId,
                    StepKey = normalizedStepKey,
                    StartedAtUtc = nowUtc,
                    EndedAtUtc = nowUtc,
                    ActiveMinutes = 1,
                    Source = OnboardingTimeSources.Automatic,
                    IsDoneForYou = false,
                    Note = null,
                    CreatedAtUtc = nowUtc
                };
                dbContext.OnboardingTimeEntries.Add(targetEntry);
            }
            else
            {
                latestEntry.ActiveMinutes += deltaMinutes;
                latestEntry.EndedAtUtc = nowUtc;
                targetEntry = latestEntry;
            }
        }

        var progress = await SetupGoLivePublishingHelper.EnsureProgressRowAsync(dbContext, tenant, nowUtc, cancellationToken);
        progress.LastActivityAtUtc = nowUtc;
        progress.UpdatedAtUtc = nowUtc;

        await dbContext.SaveChangesAsync(cancellationToken);

        return SetupResult.Ok(new OwnerActivityAckDto(
            targetEntry.Id,
            targetEntry.StepKey,
            targetEntry.ActiveMinutes,
            startedNewWindow,
            nowUtc));
    }

    public async Task<SetupResult<OnboardingTimeEntryDto?>> GetActiveAdminTimerAsync(
        CancellationToken cancellationToken = default)
    {
        if (!IsPlatformAdmin(out var adminUserId))
        {
            return SetupResult.Fail<OnboardingTimeEntryDto?>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can access onboarding time instrumentation.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var openEntries = await dbContext.OnboardingTimeEntries
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.ActorType == OnboardingActorTypes.Admin
                        && e.ActorUserId == adminUserId
                        && e.EndedAtUtc == null)
            .ToListAsync(cancellationToken);

        var active = openEntries
            .OrderByDescending(e => e.StartedAtUtc)
            .FirstOrDefault();

        if (active is null)
        {
            return SetupResult.Ok<OnboardingTimeEntryDto?>(null);
        }

        var venueName = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == active.TenantId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? "Unknown Venue";

        var elapsed = Math.Max(0, (int)Math.Round((_timeProvider.GetUtcNow() - active.StartedAtUtc).TotalMinutes, MidpointRounding.AwayFromZero));
        return SetupResult.Ok<OnboardingTimeEntryDto?>(MapTimeEntry(active, venueName, elapsed));
    }

    public async Task<SetupResult<OnboardingTimeEntryDto>> StartAdminTimerAsync(
        StartAdminTimerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsPlatformAdmin(out var adminUserId))
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can start onboarding timers.");
        }

        var normalizedStepKey = NormalizeAndValidateStepKey(request.StepKey, out var stepKeyValid);
        if (!stepKeyValid)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status400BadRequest,
                $"Unknown setup step key '{request.StepKey}'.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == request.TenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status404NotFound,
                "Target venue was not found.");
        }

        var hasOpenTimer = await dbContext.OnboardingTimeEntries
            .IgnoreQueryFilters()
            .AnyAsync(
                e => e.ActorType == OnboardingActorTypes.Admin
                     && e.ActorUserId == adminUserId
                     && e.EndedAtUtc == null,
                cancellationToken);

        if (hasOpenTimer)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status409Conflict,
                "You already have an active onboarding timer running. Stop it before starting a new timer.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var entry = new OnboardingTimeEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            ActorType = OnboardingActorTypes.Admin,
            ActorUserId = adminUserId,
            StepKey = normalizedStepKey,
            StartedAtUtc = nowUtc,
            EndedAtUtc = null,
            ActiveMinutes = 0,
            Source = OnboardingTimeSources.Manual,
            IsDoneForYou = request.IsDoneForYou,
            Note = SetupGoLivePublishingHelper.NormalizeOptional(request.Note, 500),
            CreatedAtUtc = nowUtc
        };

        dbContext.OnboardingTimeEntries.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);

        LogAdminTimerStarted(_logger, entry.Id, tenant.Id, entry.IsDoneForYou);
        return SetupResult.Ok(MapTimeEntry(entry, tenant.Name), StatusCodes.Status201Created);
    }

    public async Task<SetupResult<OnboardingTimeEntryDto>> StopAdminTimerAsync(
        Guid entryId,
        StopAdminTimerRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsPlatformAdmin(out var adminUserId))
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can stop onboarding timers.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entry = await dbContext.OnboardingTimeEntries
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(e => e.Id == entryId && e.ActorType == OnboardingActorTypes.Admin, cancellationToken);

        if (entry is null)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status404NotFound,
                "Admin timer entry was not found.");
        }

        if (entry.ActorUserId != adminUserId)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status403Forbidden,
                "You can only stop your own active onboarding timer.");
        }

        if (entry.EndedAtUtc.HasValue)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status409Conflict,
                "This onboarding timer has already been stopped.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var elapsedMinutes = Math.Max(
            1,
            (int)Math.Round(Math.Max(0, (nowUtc - entry.StartedAtUtc).TotalMinutes), MidpointRounding.AwayFromZero));

        entry.EndedAtUtc = nowUtc;
        entry.ActiveMinutes = elapsedMinutes;

        var stopNote = SetupGoLivePublishingHelper.NormalizeOptional(request?.Note, 500);
        if (!string.IsNullOrWhiteSpace(stopNote))
        {
            entry.Note = string.IsNullOrWhiteSpace(entry.Note)
                ? stopNote
                : SetupGoLivePublishingHelper.NormalizeOptional($"{entry.Note} | {stopNote}", 500);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var venueName = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == entry.TenantId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? "Unknown Venue";

        LogAdminTimerStopped(_logger, entry.Id, entry.TenantId, entry.ActiveMinutes);
        return SetupResult.Ok(MapTimeEntry(entry, venueName));
    }

    public async Task<SetupResult<OnboardingTimeEntryDto>> LogAdminTimeAsync(
        LogAdminTimeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsPlatformAdmin(out var adminUserId))
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can log onboarding time.");
        }

        if (request.Minutes is < 1 or > 1440)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status400BadRequest,
                "Logged minutes must be between 1 and 1440.");
        }

        var normalizedStepKey = NormalizeAndValidateStepKey(request.StepKey, out var stepKeyValid);
        if (!stepKeyValid)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status400BadRequest,
                $"Unknown setup step key '{request.StepKey}'.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == request.TenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status404NotFound,
                "Target venue was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var entry = new OnboardingTimeEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            ActorType = OnboardingActorTypes.Admin,
            ActorUserId = adminUserId,
            StepKey = normalizedStepKey,
            StartedAtUtc = nowUtc.AddMinutes(-request.Minutes),
            EndedAtUtc = nowUtc,
            ActiveMinutes = request.Minutes,
            Source = OnboardingTimeSources.Manual,
            IsDoneForYou = request.IsDoneForYou,
            Note = SetupGoLivePublishingHelper.NormalizeOptional(request.Note, 500),
            CreatedAtUtc = nowUtc
        };

        dbContext.OnboardingTimeEntries.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);

        LogAdminTimeRecorded(_logger, entry.Id, tenant.Id, entry.ActiveMinutes, entry.IsDoneForYou);
        return SetupResult.Ok(MapTimeEntry(entry, tenant.Name), StatusCodes.Status201Created);
    }

    public async Task<SetupResult<OnboardingTimeEntryDto>> RecordReviewQueueTimeAsync(
        RecordReviewQueueTimeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsPlatformAdmin(out var adminUserId))
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can record review-queue time.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == request.TenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<OnboardingTimeEntryDto>(
                StatusCodes.Status404NotFound,
                "Target venue was not found.");
        }

        var decidedAtUtc = request.DecidedAtUtc ?? _timeProvider.GetUtcNow();
        var rawMinutes = (decidedAtUtc - request.OpenedAtUtc).TotalMinutes;
        var activeMinutes = Math.Clamp(
            (int)Math.Round(Math.Max(0, rawMinutes), MidpointRounding.AwayFromZero),
            1,
            240);

        var startedAtUtc = request.OpenedAtUtc <= decidedAtUtc
            ? request.OpenedAtUtc
            : decidedAtUtc.AddMinutes(-activeMinutes);

        var entry = new OnboardingTimeEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            ActorType = OnboardingActorTypes.Admin,
            ActorUserId = adminUserId,
            StepKey = SetupStepKeys.ReviewGoLive,
            StartedAtUtc = startedAtUtc,
            EndedAtUtc = decidedAtUtc,
            ActiveMinutes = activeMinutes,
            Source = OnboardingTimeSources.ReviewQueue,
            IsDoneForYou = false,
            Note = SetupGoLivePublishingHelper.NormalizeOptional(request.Note, 500),
            CreatedAtUtc = _timeProvider.GetUtcNow()
        };

        dbContext.OnboardingTimeEntries.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);

        return SetupResult.Ok(MapTimeEntry(entry, tenant.Name), StatusCodes.Status201Created);
    }

    public async Task<SetupResult<OnboardingMetricsDashboardDto>> GetDashboardAsync(
        CancellationToken cancellationToken = default)
    {
        if (!IsPlatformAdmin(out var adminUserId))
        {
            return SetupResult.Fail<OnboardingMetricsDashboardDto>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can view onboarding metrics reports.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenants = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.IsActive)
            .ToListAsync(cancellationToken);

        var progressRows = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var timeEntries = await dbContext.OnboardingTimeEntries
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var supportTouches = await dbContext.SupportTouches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var progressByTenant = progressRows.ToDictionary(p => p.TenantId);
        var entriesByTenant = timeEntries.GroupBy(e => e.TenantId).ToDictionary(g => g.Key, g => g.ToList());
        var touchesByTenant = supportTouches.GroupBy(s => s.TenantId).ToDictionary(g => g.Key, g => g.ToList());
        var tenantNames = tenants.ToDictionary(t => t.Id, t => t.Name);

        var venueMetrics = tenants
            .Select(tenant => BuildVenueMetrics(
                tenant,
                progressByTenant.GetValueOrDefault(tenant.Id),
                entriesByTenant.GetValueOrDefault(tenant.Id) ?? [],
                touchesByTenant.GetValueOrDefault(tenant.Id) ?? [],
                nowUtc))
            .OrderByDescending(v => string.Equals(v.HealthStatus, OnboardingHealthStatuses.Abandoned, StringComparison.Ordinal))
            .ThenByDescending(v => string.Equals(v.HealthStatus, OnboardingHealthStatuses.Stalled, StringComparison.Ordinal))
            .ThenByDescending(v => v.TotalSelfServePlatformMinutes)
            .ThenBy(v => v.VenueName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var selfServeTotals = venueMetrics.Select(v => v.TotalSelfServePlatformMinutes).OrderBy(v => v).ToList();
        var averagePlatformMinutes = selfServeTotals.Count > 0
            ? Math.Round(selfServeTotals.Average(), 1, MidpointRounding.AwayFromZero)
            : 0.0;
        var medianPlatformMinutes = CalculateMedian(selfServeTotals);

        var wallClockValues = venueMetrics
            .Where(v => v.WallClockDaysToGoLive.HasValue)
            .Select(v => v.WallClockDaysToGoLive!.Value)
            .ToList();
        double? averageWallClockDays = wallClockValues.Count > 0
            ? Math.Round(wallClockValues.Average(), 2, MidpointRounding.AwayFromZero)
            : null;

        var activeTimerEntity = timeEntries
            .Where(e => e.ActorType == OnboardingActorTypes.Admin
                        && e.ActorUserId == adminUserId
                        && e.EndedAtUtc == null)
            .OrderByDescending(e => e.StartedAtUtc)
            .FirstOrDefault();

        OnboardingTimeEntryDto? activeTimerDto = null;
        if (activeTimerEntity is not null)
        {
            var elapsed = Math.Max(0, (int)Math.Round((nowUtc - activeTimerEntity.StartedAtUtc).TotalMinutes, MidpointRounding.AwayFromZero));
            var timerVenue = tenantNames.GetValueOrDefault(activeTimerEntity.TenantId) ?? "Unknown Venue";
            activeTimerDto = MapTimeEntry(activeTimerEntity, timerVenue, elapsed);
        }

        var recentTouches = supportTouches
            .OrderByDescending(s => s.OccurredAtUtc)
            .Take(25)
            .Select(s => new SupportTouchDto(
                s.Id,
                s.TenantId,
                tenantNames.GetValueOrDefault(s.TenantId) ?? "Unknown Venue",
                s.OccurredAtUtc,
                s.Channel,
                s.StepKey,
                s.Topic,
                s.Minutes,
                s.InitiatedBy,
                s.IsResolved,
                s.Note,
                s.LoggedByUserId,
                s.CreatedAtUtc))
            .ToList();

        var reminderDays = GetSortedReminderDays();

        return SetupResult.Ok(new OnboardingMetricsDashboardDto(
            TargetPlatformMinutesPerVenue: Math.Max(1, _policyOptions.TargetPlatformMinutesPerVenue),
            IdleGapExclusionMinutes: Math.Max(1, _policyOptions.IdleGapExclusionMinutes),
            AbandonedAfterDays: Math.Max(1, _policyOptions.AbandonedAfterDays),
            StallReminderDays: reminderDays,
            TotalVenues: venueMetrics.Count,
            LiveVenues: venueMetrics.Count(v => string.Equals(v.HealthStatus, OnboardingHealthStatuses.Live, StringComparison.Ordinal)),
            ActiveInSetupVenues: venueMetrics.Count(v => string.Equals(v.HealthStatus, OnboardingHealthStatuses.Active, StringComparison.Ordinal)),
            StalledVenues: venueMetrics.Count(v => string.Equals(v.HealthStatus, OnboardingHealthStatuses.Stalled, StringComparison.Ordinal)),
            AbandonedVenues: venueMetrics.Count(v => string.Equals(v.HealthStatus, OnboardingHealthStatuses.Abandoned, StringComparison.Ordinal)),
            VenuesMeetingTarget: venueMetrics.Count(v => v.MeetsPlatformTarget),
            AverageSelfServePlatformMinutes: averagePlatformMinutes,
            MedianSelfServePlatformMinutes: medianPlatformMinutes,
            AverageWallClockDaysToGoLive: averageWallClockDays,
            ActiveAdminTimer: activeTimerDto,
            Venues: venueMetrics,
            RecentSupportTouches: recentTouches));
    }

    public async Task<SetupResult<VenueOnboardingMetricsDto>> GetVenueMetricsAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        if (!IsPlatformAdmin(out _))
        {
            return SetupResult.Fail<VenueOnboardingMetricsDto>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can view venue onboarding metrics.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<VenueOnboardingMetricsDto>(
                StatusCodes.Status404NotFound,
                "Target venue was not found.");
        }

        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);

        var entries = await dbContext.OnboardingTimeEntries
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        var touches = await dbContext.SupportTouches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        return SetupResult.Ok(BuildVenueMetrics(tenant, progress, entries, touches, _timeProvider.GetUtcNow()));
    }

    public async Task<SetupResult<string>> ExportMetricsCsvAsync(
        CancellationToken cancellationToken = default)
    {
        var dashboardResult = await GetDashboardAsync(cancellationToken);
        if (!dashboardResult.Succeeded || dashboardResult.Value is null)
        {
            return SetupResult.Fail<string>(
                dashboardResult.StatusCode,
                dashboardResult.ErrorMessage ?? "Unable to export onboarding metrics.");
        }

        var sb = new StringBuilder();
        sb.AppendLine("TenantId,VenueName,VenueSlug,SetupState,HealthStatus,ProgressPercent,HasActiveDoneForYou,OwnerActiveMinutes,SelfServeAdminMinutes,SupportTouchCount,SupportTouchMinutes,TotalSelfServePlatformMinutes,DoneForYouMinutes,MeetsPlatformTarget,WallClockDaysToGoLive,InactiveDays,RemindersSentCount,RemindersOptedOut");

        foreach (var v in dashboardResult.Value.Venues)
        {
            sb.Append(v.TenantId.ToString("D", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(EscapeCsvCell(v.VenueName)).Append(',');
            sb.Append(EscapeCsvCell(v.VenueSlug)).Append(',');
            sb.Append(EscapeCsvCell(v.SetupState)).Append(',');
            sb.Append(EscapeCsvCell(v.HealthStatus)).Append(',');
            sb.Append(v.ProgressPercent.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.HasActiveDoneForYou ? "true" : "false").Append(',');
            sb.Append(v.OwnerActiveMinutes.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.SelfServeAdminMinutes.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.SupportTouchCount.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.SupportTouchMinutes.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.TotalSelfServePlatformMinutes.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.DoneForYouMinutes.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.MeetsPlatformTarget ? "true" : "false").Append(',');
            sb.Append(v.WallClockDaysToGoLive.HasValue ? v.WallClockDaysToGoLive.Value.ToString("0.00", CultureInfo.InvariantCulture) : string.Empty).Append(',');
            sb.Append(v.InactiveDays.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.RemindersSentCount.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.AppendLine(v.RemindersOptedOut ? "true" : "false");
        }

        return SetupResult.Ok(sb.ToString());
    }

    private VenueOnboardingMetricsDto BuildVenueMetrics(
        Tenant tenant,
        VenueSetupProgress? progress,
        List<OnboardingTimeEntry> entries,
        List<SupportTouch> touches,
        DateTimeOffset nowUtc)
    {
        var state = progress?.State ?? (tenant.IsSitePublished ? SetupProgressStates.Live : SetupProgressStates.NotStarted);
        var isLive = tenant.IsSitePublished || string.Equals(state, SetupProgressStates.Live, StringComparison.Ordinal);

        var startedAtUtc = progress?.StartedAtUtc ?? tenant.CreatedAtUtc;
        var lastActivityAtUtc = progress?.LastActivityAtUtc ?? startedAtUtc;
        var goLiveAtUtc = progress?.GoLiveAtUtc ?? (tenant.IsSitePublished ? tenant.SitePublishedAtUtc : null);

        var inactiveDays = isLive
            ? 0
            : Math.Max(0, (int)Math.Floor((nowUtc - lastActivityAtUtc).TotalDays));

        var reminderDays = GetSortedReminderDays();
        var firstStallDay = reminderDays.Count > 0 ? reminderDays[0] : 3;
        var abandonedDays = Math.Max(1, _policyOptions.AbandonedAfterDays);

        string healthStatus;
        if (isLive)
        {
            healthStatus = OnboardingHealthStatuses.Live;
        }
        else if (inactiveDays >= abandonedDays)
        {
            healthStatus = OnboardingHealthStatuses.Abandoned;
        }
        else if (inactiveDays >= firstStallDay)
        {
            healthStatus = OnboardingHealthStatuses.Stalled;
        }
        else
        {
            healthStatus = OnboardingHealthStatuses.Active;
        }

        double? wallClockDays = null;
        if (goLiveAtUtc.HasValue)
        {
            var spanDays = Math.Max(0, (goLiveAtUtc.Value - startedAtUtc).TotalDays);
            wallClockDays = Math.Round(spanDays, 2, MidpointRounding.AwayFromZero);
        }

        var ownerActiveMinutes = entries
            .Where(e => string.Equals(e.ActorType, OnboardingActorTypes.Owner, StringComparison.Ordinal)
                        || string.Equals(e.ActorType, OnboardingActorTypes.Staff, StringComparison.Ordinal))
            .Sum(e => e.ActiveMinutes);

        var selfServeAdminMinutes = entries
            .Where(e => string.Equals(e.ActorType, OnboardingActorTypes.Admin, StringComparison.Ordinal)
                        && !e.IsDoneForYou)
            .Sum(e => e.ActiveMinutes);

        var doneForYouMinutes = entries
            .Where(e => string.Equals(e.ActorType, OnboardingActorTypes.Admin, StringComparison.Ordinal)
                        && e.IsDoneForYou)
            .Sum(e => e.ActiveMinutes);

        var supportTouchCount = touches.Count;
        var supportTouchMinutes = touches.Sum(t => t.Minutes);
        var totalSelfServePlatformMinutes = selfServeAdminMinutes + supportTouchMinutes;
        var targetMinutes = Math.Max(1, _policyOptions.TargetPlatformMinutesPerVenue);

        var stepKeys = entries
            .Select(e => e.StepKey)
            .Concat(touches.Select(t => t.StepKey))
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var stepBreakdown = stepKeys
            .Select(stepKey =>
            {
                var stepEntries = entries.Where(e => string.Equals(e.StepKey, stepKey, StringComparison.Ordinal)).ToList();
                var stepTouches = touches.Where(t => string.Equals(t.StepKey, stepKey, StringComparison.Ordinal)).ToList();
                var meta = SetupStepCatalog.GetMetadata(stepKey);
                return new VenueStepTimeBreakdownDto(
                    StepKey: stepKey,
                    StepTitle: meta.Title,
                    OwnerActiveMinutes: stepEntries
                        .Where(e => string.Equals(e.ActorType, OnboardingActorTypes.Owner, StringComparison.Ordinal)
                                    || string.Equals(e.ActorType, OnboardingActorTypes.Staff, StringComparison.Ordinal))
                        .Sum(e => e.ActiveMinutes),
                    SelfServeAdminMinutes: stepEntries
                        .Where(e => string.Equals(e.ActorType, OnboardingActorTypes.Admin, StringComparison.Ordinal) && !e.IsDoneForYou)
                        .Sum(e => e.ActiveMinutes),
                    DoneForYouMinutes: stepEntries
                        .Where(e => string.Equals(e.ActorType, OnboardingActorTypes.Admin, StringComparison.Ordinal) && e.IsDoneForYou)
                        .Sum(e => e.ActiveMinutes),
                    SupportTouchCount: stepTouches.Count,
                    SupportTouchMinutes: stepTouches.Sum(t => t.Minutes));
            })
            .OrderByDescending(b => b.SelfServeAdminMinutes + b.SupportTouchMinutes + b.OwnerActiveMinutes)
            .ToList();

        return new VenueOnboardingMetricsDto(
            TenantId: tenant.Id,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            SetupState: state,
            HealthStatus: healthStatus,
            ProgressPercent: progress?.ProgressPercent ?? (isLive ? 100 : 0),
            HasActiveDoneForYou: progress?.HasActiveDoneForYou ?? false,
            StartedAtUtc: startedAtUtc,
            LastActivityAtUtc: lastActivityAtUtc,
            GoLiveAtUtc: goLiveAtUtc,
            WallClockDaysToGoLive: wallClockDays,
            InactiveDays: inactiveDays,
            OwnerActiveMinutes: ownerActiveMinutes,
            SelfServeAdminMinutes: selfServeAdminMinutes,
            DoneForYouMinutes: doneForYouMinutes,
            SupportTouchCount: supportTouchCount,
            SupportTouchMinutes: supportTouchMinutes,
            TotalSelfServePlatformMinutes: totalSelfServePlatformMinutes,
            MeetsPlatformTarget: totalSelfServePlatformMinutes <= targetMinutes,
            RemindersSentCount: progress?.RemindersSentCount ?? 0,
            LastReminderSentAtUtc: progress?.LastReminderSentAtUtc,
            RemindersOptedOut: progress?.RemindersOptedOut ?? false,
            StepBreakdown: stepBreakdown);
    }

    private List<int> GetSortedReminderDays()
    {
        var configured = _policyOptions.StallReminderDays ?? [];
        var valid = configured.Where(d => d > 0).Distinct().OrderBy(d => d).ToList();
        return valid.Count > 0 ? valid : [3, 10];
    }

    private bool IsPlatformAdmin(out Guid adminUserId)
    {
        if (_currentUser.IsAuthenticated && _currentUser.IsAdministrator && _currentUser.UserId.HasValue)
        {
            adminUserId = _currentUser.UserId.Value;
            return true;
        }

        adminUserId = Guid.Empty;
        return false;
    }

    private static string? NormalizeAndValidateStepKey(string? stepKey, out bool isValid)
    {
        if (string.IsNullOrWhiteSpace(stepKey))
        {
            isValid = true;
            return null;
        }

        var trimmed = stepKey.Trim();
        isValid = ValidStepKeys.Contains(trimmed);
        return isValid ? trimmed : null;
    }

    private static double CalculateMedian(List<int> sortedValues)
    {
        if (sortedValues.Count == 0)
        {
            return 0.0;
        }

        var mid = sortedValues.Count / 2;
        if (sortedValues.Count % 2 == 1)
        {
            return sortedValues[mid];
        }

        return Math.Round((sortedValues[mid - 1] + sortedValues[mid]) / 2.0, 1, MidpointRounding.AwayFromZero);
    }

    private static string EscapeCsvCell(string? value)
    {
        var text = (value ?? string.Empty)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);

        var trimmedStart = text.TrimStart();
        if (trimmedStart.Length > 0 && FormulaTriggerChars.Contains(trimmedStart[0]))
        {
            text = "'" + text;
        }

        var escaped = text.Replace("\"", "\"\"", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }

    private static OnboardingTimeEntryDto MapTimeEntry(
        OnboardingTimeEntry entry,
        string venueName,
        int? activeMinutesOverride = null) =>
        new(
            Id: entry.Id,
            TenantId: entry.TenantId,
            VenueName: venueName,
            ActorType: entry.ActorType,
            ActorUserId: entry.ActorUserId,
            StepKey: entry.StepKey,
            StartedAtUtc: entry.StartedAtUtc,
            EndedAtUtc: entry.EndedAtUtc,
            ActiveMinutes: activeMinutesOverride ?? entry.ActiveMinutes,
            Source: entry.Source,
            IsDoneForYou: entry.IsDoneForYou,
            Note: entry.Note,
            CreatedAtUtc: entry.CreatedAtUtc);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin onboarding timer {EntryId} started for tenant {TenantId} (IsDoneForYou={IsDoneForYou}).")]
    private static partial void LogAdminTimerStarted(ILogger logger, Guid entryId, Guid tenantId, bool isDoneForYou);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin onboarding timer {EntryId} stopped for tenant {TenantId} ({ActiveMinutes} min).")]
    private static partial void LogAdminTimerStopped(ILogger logger, Guid entryId, Guid tenantId, int activeMinutes);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin onboarding time {EntryId} logged for tenant {TenantId} ({ActiveMinutes} min, IsDoneForYou={IsDoneForYou}).")]
    private static partial void LogAdminTimeRecorded(ILogger logger, Guid entryId, Guid tenantId, int activeMinutes, bool isDoneForYou);
}
