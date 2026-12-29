namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public static class ReviewOptOutStates
{
    public const string OptedOut = "OptedOut";
    public const string AlreadyOptedOut = "AlreadyOptedOut";
    public const string Invalid = "Invalid";
}

public sealed record ReviewDispatchSweepOptions(
    bool DryRun = false,
    bool IgnoreLocalSendWindow = false,
    Guid? TenantId = null);

public sealed record ReviewDispatchSweepResult(
    bool DryRun,
    int VenuesEvaluated,
    int InitialEmailsSent,
    int ReminderEmailsSent,
    int RequestsInvalidated,
    int FailedDeliveries);

public sealed record ReviewOptOutResponse(
    string State,
    string VenueName,
    string Locale);

public sealed record BookingReviewStatusResponse(
    Guid ReservationId,
    string Status,
    bool IsOptedOut,
    bool ReviewsEnabled,
    bool CanManualSend,
    bool IsResend,
    DateTimeOffset? SentAtUtc,
    DateTimeOffset? ReminderSentAtUtc,
    DateTimeOffset? SubmittedAtUtc);

public sealed record ManualSendReviewResponse(
    Guid ReviewRequestId,
    Guid ReservationId,
    string Status,
    bool IsReminder,
    DateTimeOffset SentAtUtc);

public interface IReviewDispatchService
{
    Task<ReviewDispatchSweepResult> DispatchPendingAndRemindersAsync(
        ReviewDispatchSweepOptions? options = null,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ReviewOptOutResponse>> OptOutByTokenAsync(
        string rawOptOutToken,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<IReadOnlyDictionary<Guid, BookingReviewStatusResponse>>> GetBookingReviewStatusesAsync(
        IReadOnlyList<Guid> reservationIds,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ManualSendReviewResponse>> ManualSendOrResendAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);
}
