using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VenueReviewSettings : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public bool Enabled { get; set; }
    public int RequestDelayDays { get; set; } = 2;
    public bool ReminderEnabled { get; set; } = true;
    public int ReminderDelayDays { get; set; } = 7;
    public int TokenExpiryDays { get; set; } = 30;
    public bool AutoPublish { get; set; }
    public bool PhotosAllowed { get; set; }
    public bool HideWhenEmpty { get; set; } = true;
    public bool ShowAggregateRating { get; set; } = true;
    public bool ShowRatingDistribution { get; set; } = true;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
}
