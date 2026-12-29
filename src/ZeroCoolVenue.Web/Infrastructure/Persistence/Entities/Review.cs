using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class Review : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string SubjectType { get; set; } = ReviewSubjectTypes.Venue;
    public Guid SubjectId { get; set; }
    public Guid? ReservationId { get; set; }
    public Guid? ReviewRequestId { get; set; }
    public string Source { get; set; } = ReviewSources.VerifiedBooking;
    public string? ManualSourceLabel { get; set; }
    public bool ManualPermissionAttested { get; set; }
    public int? Rating { get; set; }
    public string ReviewText { get; set; } = string.Empty;
    public string AuthorDisplayName { get; set; } = string.Empty;
    public string AuthorDisplayMode { get; set; } = ReviewDisplayNameModes.FirstAndLastInitial;
    public string? AuthorLocale { get; set; }
    public DateOnly? EventDate { get; set; }
    public string? PackageNameSnapshot { get; set; }
    public string? SpaceLabelSnapshot { get; set; }
    public string Status { get; set; } = ReviewStatuses.Pending;
    public bool IsFeatured { get; set; }
    public bool IsSpamFlagged { get; set; }
    public string? SpamSignalSummary { get; set; }
    public string? InternalRejectionReason { get; set; }
    public string? InternalRejectionNote { get; set; }
    public DateTimeOffset? ConsentedAtUtc { get; set; }
    public DateTimeOffset SubmittedAtUtc { get; set; }
    public Guid? ModeratedByUserId { get; set; }
    public DateTimeOffset? ModeratedAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventReservation? Reservation { get; set; }
    public ICollection<ReviewPhoto> Photos { get; init; } = [];
}
