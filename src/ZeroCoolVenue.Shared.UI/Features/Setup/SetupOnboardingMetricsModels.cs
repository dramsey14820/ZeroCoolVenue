namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public static class OnboardingHealthStatuses
{
    public const string Live = "Live";
    public const string Active = "Active";
    public const string Stalled = "Stalled";
    public const string Abandoned = "Abandoned";
}

public static class OnboardingActiveTimeCalculator
{
    public static int CalculateActiveMinutes(
        IReadOnlyList<DateTimeOffset> activityTimestampsUtc,
        int idleGapExclusionMinutes)
    {
        ArgumentNullException.ThrowIfNull(activityTimestampsUtc);
        if (activityTimestampsUtc.Count == 0)
        {
            return 0;
        }

        if (activityTimestampsUtc.Count == 1)
        {
            return 1;
        }

        var maxGap = TimeSpan.FromMinutes(Math.Max(1, idleGapExclusionMinutes));
        var ordered = activityTimestampsUtc.OrderBy(t => t).ToList();
        var activeDuration = TimeSpan.Zero;

        for (var i = 1; i < ordered.Count; i++)
        {
            var delta = ordered[i] - ordered[i - 1];
            if (delta > TimeSpan.Zero && delta <= maxGap)
            {
                activeDuration += delta;
            }
        }

        var rounded = (int)Math.Round(activeDuration.TotalMinutes, MidpointRounding.AwayFromZero);
        return Math.Max(1, rounded);
    }

    public static int CalculateIncrementalDeltaMinutes(
        DateTimeOffset previousActivityUtc,
        DateTimeOffset currentActivityUtc,
        int idleGapExclusionMinutes,
        out bool startedNewWindow)
    {
        var maxGap = TimeSpan.FromMinutes(Math.Max(1, idleGapExclusionMinutes));
        var delta = currentActivityUtc - previousActivityUtc;

        if (delta <= TimeSpan.Zero)
        {
            startedNewWindow = false;
            return 0;
        }

        if (delta > maxGap)
        {
            startedNewWindow = true;
            return 1;
        }

        startedNewWindow = false;
        return Math.Max(1, (int)Math.Round(delta.TotalMinutes, MidpointRounding.AwayFromZero));
    }
}

public sealed record RecordOwnerActivityRequest(string? StepKey = null);

public sealed record OwnerActivityAckDto(
    Guid EntryId,
    string? StepKey,
    int ActiveMinutes,
    bool StartedNewSessionWindow,
    DateTimeOffset RecordedAtUtc);

public sealed record StartAdminTimerRequest(
    Guid TenantId,
    string? StepKey = null,
    bool IsDoneForYou = false,
    string? Note = null);

public sealed record StopAdminTimerRequest(string? Note = null);

public sealed record LogAdminTimeRequest(
    Guid TenantId,
    int Minutes,
    string? StepKey = null,
    bool IsDoneForYou = false,
    string? Note = null);

public sealed record RecordReviewQueueTimeRequest(
    Guid TenantId,
    DateTimeOffset OpenedAtUtc,
    DateTimeOffset? DecidedAtUtc = null,
    string? Note = null);

public sealed record OnboardingTimeEntryDto(
    Guid Id,
    Guid TenantId,
    string VenueName,
    string ActorType,
    Guid? ActorUserId,
    string? StepKey,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? EndedAtUtc,
    int ActiveMinutes,
    string Source,
    bool IsDoneForYou,
    string? Note,
    DateTimeOffset CreatedAtUtc);

public sealed record LogSupportTouchRequest(
    Guid TenantId,
    string Channel,
    string Topic,
    int Minutes,
    string InitiatedBy,
    string? StepKey = null,
    bool IsResolved = false,
    string? Note = null,
    DateTimeOffset? OccurredAtUtc = null);

public sealed record SupportTouchDto(
    Guid Id,
    Guid TenantId,
    string VenueName,
    DateTimeOffset OccurredAtUtc,
    string Channel,
    string? StepKey,
    string Topic,
    int Minutes,
    string InitiatedBy,
    bool IsResolved,
    string? Note,
    Guid? LoggedByUserId,
    DateTimeOffset CreatedAtUtc);

public sealed record VenueStepTimeBreakdownDto(
    string StepKey,
    string StepTitle,
    int OwnerActiveMinutes,
    int SelfServeAdminMinutes,
    int DoneForYouMinutes,
    int SupportTouchCount,
    int SupportTouchMinutes);

public sealed record VenueOnboardingMetricsDto(
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string SetupState,
    string HealthStatus,
    int ProgressPercent,
    bool HasActiveDoneForYou,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? LastActivityAtUtc,
    DateTimeOffset? GoLiveAtUtc,
    double? WallClockDaysToGoLive,
    int InactiveDays,
    int OwnerActiveMinutes,
    int SelfServeAdminMinutes,
    int DoneForYouMinutes,
    int SupportTouchCount,
    int SupportTouchMinutes,
    int TotalSelfServePlatformMinutes,
    bool MeetsPlatformTarget,
    int RemindersSentCount,
    DateTimeOffset? LastReminderSentAtUtc,
    bool RemindersOptedOut,
    IReadOnlyList<VenueStepTimeBreakdownDto> StepBreakdown);

public sealed record OnboardingMetricsDashboardDto(
    int TargetPlatformMinutesPerVenue,
    int IdleGapExclusionMinutes,
    int AbandonedAfterDays,
    IReadOnlyList<int> StallReminderDays,
    int TotalVenues,
    int LiveVenues,
    int ActiveInSetupVenues,
    int StalledVenues,
    int AbandonedVenues,
    int VenuesMeetingTarget,
    double AverageSelfServePlatformMinutes,
    double MedianSelfServePlatformMinutes,
    double? AverageWallClockDaysToGoLive,
    OnboardingTimeEntryDto? ActiveAdminTimer,
    IReadOnlyList<VenueOnboardingMetricsDto> Venues,
    IReadOnlyList<SupportTouchDto> RecentSupportTouches);

public sealed record VenueReminderPreferenceDto(
    Guid TenantId,
    bool RemindersOptedOut,
    int RemindersSentCount,
    DateTimeOffset? LastReminderSentAtUtc);

public sealed record UpdateReminderPreferenceRequest(bool RemindersOptedOut);

public sealed record StallReminderSweepResultDto(
    int VenuesInspected,
    int RemindersSent,
    int SkippedOptedOut,
    int SkippedMaxReached,
    int AbandonedCount,
    IReadOnlyList<Guid> NotifiedTenantIds);

public interface IOnboardingMetricsService
{
    Task<SetupResult<OwnerActivityAckDto>> RecordOwnerStepActivityAsync(
        RecordOwnerActivityRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<OnboardingTimeEntryDto?>> GetActiveAdminTimerAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<OnboardingTimeEntryDto>> StartAdminTimerAsync(
        StartAdminTimerRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<OnboardingTimeEntryDto>> StopAdminTimerAsync(
        Guid entryId,
        StopAdminTimerRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<OnboardingTimeEntryDto>> LogAdminTimeAsync(
        LogAdminTimeRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<OnboardingTimeEntryDto>> RecordReviewQueueTimeAsync(
        RecordReviewQueueTimeRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<OnboardingMetricsDashboardDto>> GetDashboardAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<VenueOnboardingMetricsDto>> GetVenueMetricsAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<SetupResult<string>> ExportMetricsCsvAsync(
        CancellationToken cancellationToken = default);
}

public interface ISupportTouchService
{
    Task<SetupResult<SupportTouchDto>> LogSupportTouchAsync(
        LogSupportTouchRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<IReadOnlyList<SupportTouchDto>>> GetVenueSupportTouchesAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SupportTouchDto>> MarkResolvedAsync(
        Guid supportTouchId,
        bool isResolved,
        CancellationToken cancellationToken = default);
}

public interface ISetupStallReminderService
{
    Task<SetupResult<VenueReminderPreferenceDto>> GetCurrentVenueReminderPreferenceAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<VenueReminderPreferenceDto>> UpdateCurrentVenueReminderPreferenceAsync(
        UpdateReminderPreferenceRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<StallReminderSweepResultDto>> RunDueRemindersSweepAsync(
        CancellationToken cancellationToken = default);

    Task<StallReminderSweepResultDto> ProcessDueRemindersForAllTenantsAsync(
        CancellationToken cancellationToken = default);
}
