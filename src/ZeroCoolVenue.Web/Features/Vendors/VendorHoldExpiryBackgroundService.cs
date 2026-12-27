using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed partial class VendorHoldExpiryBackgroundService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly ILogger<VendorHoldExpiryBackgroundService> _logger;

    public VendorHoldExpiryBackgroundService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<VendorHoldExpiryBackgroundService> logger)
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
            var service = scope.ServiceProvider.GetRequiredService<IVendorBookingRequestService>();
            var result = await service.ExpireAllTenantsOverdueLegsAsync(cancellationToken);
            if (result.ExpiredCount > 0)
            {
                LogExpiredLegs(_logger, result.ExpiredCount, result.RefundedCount);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSweepFailed(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Vendor hold expiry sweep expired {ExpiredCount} overdue leg(s) and issued {RefundedCount} refund(s).")]
    private static partial void LogExpiredLegs(ILogger logger, int expiredCount, int refundedCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Vendor hold expiry background sweep failed.")]
    private static partial void LogSweepFailed(ILogger logger, Exception ex);
}
