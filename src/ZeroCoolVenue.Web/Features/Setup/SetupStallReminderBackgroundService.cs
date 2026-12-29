using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupStallReminderBackgroundService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromHours(6);

    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<SetupStallReminderBackgroundService> _logger;

    public SetupStallReminderBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<SetupStallReminderBackgroundService> logger)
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
            var service = scope.ServiceProvider.GetRequiredService<ISetupStallReminderService>();
            var result = await service.ProcessDueRemindersForAllTenantsAsync(cancellationToken);
            if (result.RemindersSent > 0)
            {
                LogSweepCompleted(_logger, result.RemindersSent, result.VenuesInspected, result.AbandonedCount);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSweepFailed(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Setup stall reminder sweep sent {RemindersSent} reminder(s) across {VenuesInspected} unpublished venue(s) ({AbandonedCount} abandoned).")]
    private static partial void LogSweepCompleted(ILogger logger, int remindersSent, int venuesInspected, int abandonedCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Setup stall reminder background sweep failed.")]
    private static partial void LogSweepFailed(ILogger logger, Exception ex);
}
