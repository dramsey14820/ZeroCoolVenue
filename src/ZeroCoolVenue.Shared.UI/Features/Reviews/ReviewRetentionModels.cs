namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public sealed record ReviewRetentionPurgeOptions(bool DryRun = false);

public sealed record ReviewRetentionPurgeResult(
    bool DryRun,
    DateTimeOffset CutoffUtc,
    int RetentionMonths,
    int TenantsAffected,
    int PurgedRequestCount,
    int PurgedRejectedReviewCount,
    int DeletedPhotoBlobCount);

public interface IReviewRetentionService
{
    Task<ReviewRetentionPurgeResult> PurgeExpiredRecordsAsync(
        ReviewRetentionPurgeOptions? options = null,
        CancellationToken cancellationToken = default);
}
