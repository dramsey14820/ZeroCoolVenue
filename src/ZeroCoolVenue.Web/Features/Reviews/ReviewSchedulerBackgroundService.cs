using ZeroCoolVenue.Shared.UI.Features.Reviews;

namespace ZeroCoolVenue.Web.Features.Reviews;

public sealed partial class ReviewSchedulerBackgroundService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<ReviewSchedulerBackgroundService> _logger;

    public ReviewSchedulerBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<ReviewSchedulerBackgroundService> logger)
    {
        ArgumentNullException.ThrowIfNull(serviceScopeFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunSweepSafelyAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    private async Task RunSweepSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var scheduler = scope.ServiceProvider.GetRequiredService<IReviewSchedulerService>();
            var result = await scheduler.SweepEligibleBookingsAsync(
                new ReviewRequestSweepOptions(DryRun: false),
                cancellationToken);

            var dispatcher = scope.ServiceProvider.GetService<IReviewDispatchService>();
            ReviewDispatchSweepResult? dispatchResult = null;
            if (dispatcher is not null)
            {
                dispatchResult = await dispatcher.DispatchPendingAndRemindersAsync(
                    new ReviewDispatchSweepOptions(DryRun: false),
                    cancellationToken);
            }

            var retention = scope.ServiceProvider.GetService<IReviewRetentionService>();
            ReviewRetentionPurgeResult? retentionResult = null;
            if (retention is not null)
            {
                retentionResult = await retention.PurgeExpiredRecordsAsync(
                    new ReviewRetentionPurgeOptions(DryRun: false),
                    cancellationToken);
            }

            if (result.RequestsCreated > 0
                || result.SkippedCount > 0
                || (dispatchResult is not null && (dispatchResult.InitialEmailsSent > 0 || dispatchResult.ReminderEmailsSent > 0)))
            {
                LogSweepSummary(
                    _logger,
                    result.RequestsCreated,
                    result.SkippedCount,
                    dispatchResult?.InitialEmailsSent ?? 0,
                    dispatchResult?.ReminderEmailsSent ?? 0,
                    result.VenuesEnabled,
                    result.ReservationsInspected);
            }

            if (retentionResult is not null
                && (retentionResult.PurgedRequestCount > 0 || retentionResult.PurgedRejectedReviewCount > 0))
            {
                LogRetentionPurgeSummary(
                    _logger,
                    retentionResult.PurgedRequestCount,
                    retentionResult.PurgedRejectedReviewCount,
                    retentionResult.DeletedPhotoBlobCount,
                    retentionResult.TenantsAffected,
                    retentionResult.RetentionMonths);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSweepFailed(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Post-event review sweep created {RequestsCreated} request(s), recorded {SkippedCount} skip(s), sent {InitialEmailsSent} initial email(s) and {ReminderEmailsSent} reminder(s) across {VenuesEnabled} enabled venue(s) ({ReservationsInspected} booking(s) inspected).")]
    private static partial void LogSweepSummary(ILogger logger, int requestsCreated, int skippedCount, int initialEmailsSent, int reminderEmailsSent, int venuesEnabled, int reservationsInspected);

    [LoggerMessage(Level = LogLevel.Information, Message = "Post-event review retention purge removed {PurgedRequestCount} expired/unsubmitted request(s) and {PurgedRejectedReviewCount} rejected review(s) ({DeletedPhotoBlobCount} photo(s)) across {TenantsAffected} venue(s) older than {RetentionMonths} month(s).")]
    private static partial void LogRetentionPurgeSummary(ILogger logger, int purgedRequestCount, int purgedRejectedReviewCount, int deletedPhotoBlobCount, int tenantsAffected, int retentionMonths);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Post-event review eligibility background sweep failed.")]
    private static partial void LogSweepFailed(ILogger logger, Exception ex);
}
