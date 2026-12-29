namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public static class ReviewSweepOutcomes
{
    public const string Created = "Created";
    public const string Skipped = "Skipped";
    public const string ExistingRequest = "ExistingRequest";
}

public sealed record ReviewRequestSweepOptions(
    bool DryRun = false,
    bool IgnoreLocalSendWindow = false,
    Guid? TenantId = null);

public sealed record ReviewRequestDecisionItem(
    Guid TenantId,
    Guid ReservationId,
    string Outcome,
    string? SkipReason,
    string? ResolvedLocale,
    Guid? ReviewRequestId);

public sealed record ReviewRequestSweepResult(
    bool DryRun,
    int VenuesEvaluated,
    int VenuesEnabled,
    int VenuesOutsideSendWindow,
    int ReservationsInspected,
    int RequestsCreated,
    int SkippedCount,
    int ExistingRequestCount,
    IReadOnlyList<ReviewRequestDecisionItem> Decisions);

public interface IReviewSchedulerService
{
    Task<ReviewRequestSweepResult> SweepEligibleBookingsAsync(
        ReviewRequestSweepOptions? options = null,
        CancellationToken cancellationToken = default);
}
