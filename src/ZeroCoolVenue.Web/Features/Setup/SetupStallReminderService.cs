using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupStallReminderService : ISetupStallReminderService
{
    private static readonly TimeSpan MinimumHoursBetweenReminders = TimeSpan.FromHours(24);

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUser;
    private readonly IVenueMembershipService _membershipService;
    private readonly INotificationService _notificationService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TenancyOptions _tenancyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupStallReminderService> _logger;

    public SetupStallReminderService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUser,
        IVenueMembershipService membershipService,
        INotificationService notificationService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        IOptions<TenancyOptions> tenancyOptions,
        TimeProvider timeProvider,
        ILogger<SetupStallReminderService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(tenancyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _membershipService = membershipService;
        _notificationService = notificationService;
        _policyOptions = policyOptions.Value;
        _tenancyOptions = tenancyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<VenueReminderPreferenceDto>> GetCurrentVenueReminderPreferenceAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.UserId.HasValue)
        {
            return SetupResult.Fail<VenueReminderPreferenceDto>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        if (!_tenantContext.TenantId.HasValue)
        {
            return SetupResult.Fail<VenueReminderPreferenceDto>(
                StatusCodes.Status400BadRequest,
                "An active venue context is required.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        if (!_currentUser.IsAdministrator)
        {
            var membership = await _membershipService.GetMembershipAsync(_currentUser.UserId.Value, tenantId, cancellationToken);
            if (membership is null || !membership.IsActive)
            {
                return SetupResult.Fail<VenueReminderPreferenceDto>(
                    StatusCodes.Status403Forbidden,
                    "You do not have access to this venue.");
            }
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);

        return SetupResult.Ok(new VenueReminderPreferenceDto(
            TenantId: tenantId,
            RemindersOptedOut: progress?.RemindersOptedOut ?? false,
            RemindersSentCount: progress?.RemindersSentCount ?? 0,
            LastReminderSentAtUtc: progress?.LastReminderSentAtUtc));
    }

    public async Task<SetupResult<VenueReminderPreferenceDto>> UpdateCurrentVenueReminderPreferenceAsync(
        UpdateReminderPreferenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_currentUser.IsAuthenticated || !_currentUser.UserId.HasValue)
        {
            return SetupResult.Fail<VenueReminderPreferenceDto>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        if (!_tenantContext.TenantId.HasValue)
        {
            return SetupResult.Fail<VenueReminderPreferenceDto>(
                StatusCodes.Status400BadRequest,
                "An active venue context is required.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        string actorRole;
        var isAdminAssist = false;

        if (_currentUser.IsAdministrator)
        {
            actorRole = AppRoles.Administrator;
            isAdminAssist = true;
        }
        else
        {
            var membership = await _membershipService.GetMembershipAsync(_currentUser.UserId.Value, tenantId, cancellationToken);
            if (membership is null
                || !membership.IsActive
                || (!string.Equals(membership.Role, VenueMembershipRoles.Owner, StringComparison.Ordinal)
                    && !string.Equals(membership.Role, VenueMembershipRoles.Manager, StringComparison.Ordinal)))
            {
                return SetupResult.Fail<VenueReminderPreferenceDto>(
                    StatusCodes.Status403Forbidden,
                    "Venue Owner or Manager permissions are required to update setup reminder preferences.");
            }

            actorRole = membership.Role;
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<VenueReminderPreferenceDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var progress = await SetupGoLivePublishingHelper.EnsureProgressRowAsync(dbContext, tenant, nowUtc, cancellationToken);
        progress.RemindersOptedOut = request.RemindersOptedOut;
        progress.UpdatedAtUtc = nowUtc;

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUser.UserId.Value,
            ActorRole = actorRole,
            IsAdminAssist = isAdminAssist,
            Action = "SetupReminderPreferenceUpdated",
            TargetType = "VenueSetupProgress",
            TargetKey = tenant.Slug,
            Summary = request.RemindersOptedOut
                ? "Opted out of setup stall reminder emails."
                : "Re-enabled setup stall reminder emails.",
            MetadataJson = JsonSerializer.Serialize(new { request.RemindersOptedOut }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return SetupResult.Ok(new VenueReminderPreferenceDto(
            TenantId: tenantId,
            RemindersOptedOut: progress.RemindersOptedOut,
            RemindersSentCount: progress.RemindersSentCount,
            LastReminderSentAtUtc: progress.LastReminderSentAtUtc));
    }

    public async Task<SetupResult<StallReminderSweepResultDto>> RunDueRemindersSweepAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.IsAdministrator)
        {
            return SetupResult.Fail<StallReminderSweepResultDto>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can manually trigger the stall reminder sweep.");
        }

        var result = await ProcessDueRemindersForAllTenantsAsync(cancellationToken);
        return SetupResult.Ok(result);
    }

    public async Task<StallReminderSweepResultDto> ProcessDueRemindersForAllTenantsAsync(
        CancellationToken cancellationToken = default)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var scheduleDays = GetSortedReminderDays();
        var abandonedAfterDays = Math.Max(1, _policyOptions.AbandonedAfterDays);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenants = await dbContext.Tenants
            .IgnoreQueryFilters()
            .Include(t => t.Domains)
            .Where(t => t.IsActive && !t.IsSitePublished)
            .ToListAsync(cancellationToken);

        var tenantIds = tenants.Select(t => t.Id).ToList();
        var progressMap = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .Where(p => tenantIds.Contains(p.TenantId))
            .ToDictionaryAsync(p => p.TenantId, cancellationToken);

        var venuesInspected = 0;
        var remindersSent = 0;
        var skippedOptedOut = 0;
        var skippedMaxReached = 0;
        var abandonedCount = 0;
        var notifiedTenantIds = new List<Guid>();

        foreach (var tenant in tenants)
        {
            if (progressMap.TryGetValue(tenant.Id, out var existingProgress)
                && string.Equals(existingProgress.State, SetupProgressStates.Live, StringComparison.Ordinal))
            {
                continue;
            }

            venuesInspected++;
            var progress = existingProgress ?? await SetupGoLivePublishingHelper.EnsureProgressRowAsync(
                dbContext,
                tenant,
                nowUtc,
                cancellationToken);

            var referenceActivityUtc = progress.LastActivityAtUtc ?? progress.StartedAtUtc ?? tenant.CreatedAtUtc;
            var inactiveDays = (nowUtc - referenceActivityUtc).TotalDays;

            if (inactiveDays >= abandonedAfterDays)
            {
                abandonedCount++;
            }

            if (progress.RemindersOptedOut)
            {
                skippedOptedOut++;
                continue;
            }

            if (progress.RemindersSentCount >= scheduleDays.Count)
            {
                skippedMaxReached++;
                continue;
            }

            if (progress.LastReminderSentAtUtc.HasValue
                && (nowUtc - progress.LastReminderSentAtUtc.Value) < MinimumHoursBetweenReminders)
            {
                continue;
            }

            var thresholdDays = scheduleDays[progress.RemindersSentCount];
            if (inactiveDays < thresholdDays)
            {
                continue;
            }

            var ownerEmail = await SetupGoLivePublishingHelper.ResolveOwnerNotificationEmailAsync(
                dbContext,
                tenant,
                cancellationToken);

            if (string.IsNullOrWhiteSpace(ownerEmail))
            {
                LogMissingOwnerEmail(_logger, tenant.Id, tenant.Slug);
                continue;
            }

            var setupUrl = SetupGoLivePublishingHelper
                .BuildVenueHostUrl(tenant, _tenancyOptions, preview: false)
                .TrimEnd('/') + "/admin/setup";

            var nextReminderNumber = progress.RemindersSentCount + 1;
            var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ProgressPercent"] = progress.ProgressPercent.ToString(CultureInfo.InvariantCulture),
                ["NextStepTitle"] = "Continue your Venue Setup Checklist",
                ["SetupUrl"] = setupUrl,
                ["ReminderNumber"] = nextReminderNumber.ToString(CultureInfo.InvariantCulture),
                ["TotalReminders"] = scheduleDays.Count.ToString(CultureInfo.InvariantCulture)
            };

            var dispatch = await _notificationService.SendTemplatedEmailForTenantAsync(
                tenant.Id,
                new SendTemplatedEmailRequest(
                    ToEmail: ownerEmail,
                    TemplateType: NotificationTemplates.SetupStallReminder,
                    Tokens: tokens),
                cancellationToken);

            if (!dispatch.Succeeded)
            {
                LogReminderDispatchFailed(_logger, tenant.Id, dispatch.ErrorMessage ?? "Unknown dispatch error");
                continue;
            }

            progress.RemindersSentCount = nextReminderNumber;
            progress.LastReminderSentAtUtc = nowUtc;
            progress.UpdatedAtUtc = nowUtc;

            dbContext.SetupAuditEntries.Add(new SetupAuditEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                ActorUserId = null,
                ActorRole = "System",
                IsAdminAssist = false,
                Action = "SetupStallReminderSent",
                TargetType = "VenueSetupProgress",
                TargetKey = tenant.Slug,
                Summary = $"Sent stall reminder #{nextReminderNumber} of {scheduleDays.Count} after {Math.Floor(inactiveDays).ToString(CultureInfo.InvariantCulture)} inactive day(s).",
                MetadataJson = JsonSerializer.Serialize(new
                {
                    ReminderNumber = nextReminderNumber,
                    ThresholdDays = thresholdDays,
                    SetupUrl = setupUrl
                }),
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);

            remindersSent++;
            notifiedTenantIds.Add(tenant.Id);
            LogReminderSent(_logger, tenant.Id, nextReminderNumber, scheduleDays.Count);
        }

        return new StallReminderSweepResultDto(
            VenuesInspected: venuesInspected,
            RemindersSent: remindersSent,
            SkippedOptedOut: skippedOptedOut,
            SkippedMaxReached: skippedMaxReached,
            AbandonedCount: abandonedCount,
            NotifiedTenantIds: notifiedTenantIds);
    }

    private List<int> GetSortedReminderDays()
    {
        var configured = _policyOptions.StallReminderDays ?? [];
        var valid = configured.Where(d => d > 0).Distinct().OrderBy(d => d).ToList();
        return valid.Count > 0 ? valid : [3, 10];
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Setup stall reminder #{ReminderNumber}/{TotalReminders} sent for tenant {TenantId}.")]
    private static partial void LogReminderSent(ILogger logger, Guid tenantId, int reminderNumber, int totalReminders);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped setup stall reminder for tenant {TenantId} ({Slug}) because no owner or contact email is configured.")]
    private static partial void LogMissingOwnerEmail(ILogger logger, Guid tenantId, string slug);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to dispatch setup stall reminder for tenant {TenantId}: {ErrorMessage}")]
    private static partial void LogReminderDispatchFailed(ILogger logger, Guid tenantId, string errorMessage);
}
