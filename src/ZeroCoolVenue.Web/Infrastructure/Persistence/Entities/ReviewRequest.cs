using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class ReviewRequest : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string SubjectType { get; set; } = ReviewSubjectTypes.Venue;
    public Guid SubjectId { get; set; }
    public Guid ReservationId { get; set; }
    public string CustomerEmailSnapshot { get; set; } = string.Empty;
    public string CustomerEmailHash { get; set; } = string.Empty;
    public string Locale { get; set; } = "en-US";
    public string? TokenHash { get; set; }
    public string? ReminderTokenHash { get; set; }
    public string? OptOutTokenHash { get; set; }
    public string Status { get; set; } = ReviewRequestStatuses.Created;
    public string? SkipReason { get; set; }
    public string? FailureReason { get; set; }
    public bool IsManualSend { get; set; }
    public DateTimeOffset? SentAtUtc { get; set; }
    public DateTimeOffset? ReminderSentAtUtc { get; set; }
    public DateTimeOffset? ExpiresAtUtc { get; set; }
    public DateTimeOffset? SubmittedAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventReservation? Reservation { get; set; }
}
