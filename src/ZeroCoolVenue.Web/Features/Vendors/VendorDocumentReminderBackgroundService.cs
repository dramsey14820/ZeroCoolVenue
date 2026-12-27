using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed partial class VendorDocumentReminderBackgroundService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromHours(6);

    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<VendorDocumentReminderBackgroundService> _logger;

    public VendorDocumentReminderBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<VendorDocumentReminderBackgroundService> logger)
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
            var service = scope.ServiceProvider.GetRequiredService<IVendorComplianceService>();
            var result = await service.SendDueRemindersForAllTenantsAsync(cancellationToken);
            if (result.RemindersSent > 0)
            {
                LogRemindersSent(_logger, result.RemindersSent, result.UpcomingEventsInspected);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSweepFailed(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Vendor document reminder sweep sent {RemindersSent} reminder(s) across {UpcomingEventsInspected} upcoming event(s).")]
    private static partial void LogRemindersSent(ILogger logger, int remindersSent, int upcomingEventsInspected);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Vendor document reminder background sweep failed.")]
    private static partial void LogSweepFailed(ILogger logger, Exception ex);
}
