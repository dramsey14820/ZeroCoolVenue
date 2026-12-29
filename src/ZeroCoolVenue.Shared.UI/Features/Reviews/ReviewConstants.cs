namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public static class ReviewSubjectTypes
{
    public const string Venue = "Venue";
    // Future seam reserved for vendor reviews phase (do not implement vendor logic in this phase):
    // public const string Vendor = "Vendor";
}

public static class ReviewRequestStatuses
{
    public const string Created = "Created";
    public const string Sent = "Sent";
    public const string Reminded = "Reminded";
    public const string Submitted = "Submitted";
    public const string Expired = "Expired";
    public const string Revoked = "Revoked";
    public const string OptedOut = "OptedOut";
    public const string Skipped = "Skipped";
}

public static class ReviewRequestSkipReasons
{
    public const string VenueDisabled = "VenueDisabled";
    public const string MissingEmail = "MissingEmail";
    public const string BookingCancelled = "BookingCancelled";
    public const string BookingNoShow = "BookingNoShow";
    public const string BookingUnpaid = "BookingUnpaid";
    public const string FullyRefunded = "FullyRefunded";
    public const string OptedOut = "OptedOut";
    public const string AlreadyReviewed = "AlreadyReviewed";
    public const string ActiveRequestExists = "ActiveRequestExists";
    public const string BeforeEligibilityDate = "BeforeEligibilityDate";
    public const string OutsideLocalSendWindow = "OutsideLocalSendWindow";
}

public static class ReviewSources
{
    public const string VerifiedBooking = "VerifiedBooking";
    public const string Manual = "Manual";
}

public static class ManualTestimonialSources
{
    public const string Email = "Email";
    public const string InPerson = "InPerson";
    public const string Google = "Google";
    public const string Facebook = "Facebook";
    public const string Other = "Other";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Email,
        InPerson,
        Google,
        Facebook,
        Other
    };

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim());
}

public static class ReviewDisplayNameModes
{
    public const string FullName = "FullName";
    public const string FirstAndLastInitial = "FirstAndLastInitial";
    public const string Anonymous = "Anonymous";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        FullName,
        FirstAndLastInitial,
        Anonymous
    };

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim());
}

public static class ReviewStatuses
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Withdrawn = "Withdrawn";
}

public static class ReviewRejectionReasons
{
    public const string Spam = "Spam";
    public const string Abusive = "Abusive";
    public const string ContainsPrivateInfo = "ContainsPrivateInfo";
    public const string NotAboutThisVenue = "NotAboutThisVenue";
    public const string Other = "Other";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Spam,
        Abusive,
        ContainsPrivateInfo,
        NotAboutThisVenue,
        Other
    };

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim());
}

public static class ReviewOptOutSources
{
    public const string EmailLink = "EmailLink";
    public const string ReminderLink = "ReminderLink";
    public const string AdminRecorded = "AdminRecorded";
}

public static class ReviewAuditActions
{
    public const string SettingsUpdated = "SettingsUpdated";
    public const string RequestCreated = "RequestCreated";
    public const string RequestSent = "RequestSent";
    public const string RequestReminded = "RequestReminded";
    public const string RequestRevoked = "RequestRevoked";
    public const string ReviewSubmitted = "ReviewSubmitted";
    public const string ReviewApproved = "ReviewApproved";
    public const string ReviewRejected = "ReviewRejected";
    public const string ReviewFeatured = "ReviewFeatured";
    public const string ReviewUnfeatured = "ReviewUnfeatured";
    public const string ReviewWithdrawn = "ReviewWithdrawn";
    public const string ReviewDeleted = "ReviewDeleted";
    public const string ManualTestimonialAdded = "ManualTestimonialAdded";
    public const string OptOutRecorded = "OptOutRecorded";
    public const string RetentionPurged = "RetentionPurged";
}

/// <summary>
/// Configurable policy defaults for post-event reviews (SectionName = "Reviews").
/// </summary>
public sealed class ReviewPolicyOptions
{
    public const string SectionName = "Reviews";

    // Policy default: T+2 days after event date (venue configurable 0..14).
    public int DefaultRequestDelayDays { get; set; } = 2;
    public int MinRequestDelayDays { get; set; }
    public int MaxRequestDelayDays { get; set; } = 14;

    // Policy default: one reminder at T+7 days, then silence; token expires T+30 days after event.
    public int DefaultReminderDelayDays { get; set; } = 7;
    public int DefaultTokenExpiryDays { get; set; } = 30;
    public int MinTokenExpiryDays { get; set; } = 7;
    public int MaxTokenExpiryDays { get; set; } = 90;

    // Policy default: civilized venue-local send window (10:00..20:00 venue-local time).
    public int PreferredSendWindowStartHourLocal { get; set; } = 10;
    public int PreferredSendWindowEndHourLocal { get; set; } = 20;

    // Policy default: moderation required (auto-publish off by default); hide empty section by default.
    public bool DefaultAutoPublish { get; set; }
    public bool DefaultHideWhenEmpty { get; set; } = true;

    // Policy default: optional customer photos capped in count and byte size.
    public int MaxPhotosPerReview { get; set; } = 4;
    public long MaxPhotoSizeBytes { get; set; } = 5 * 1024 * 1024;
    public int MaxReviewTextLength { get; set; } = 4000;

    // Policy default: expired tokens and rejected reviews (with photos) purgeable after 12 months.
    public int RetentionMonths { get; set; } = 12;

    // Policy default: captcha provider seam disabled by default.
    public bool CaptchaEnabled { get; set; }

    // Policy default: built-in ASP.NET Core rate limiting on public review endpoints.
    public bool RateLimitingEnabled { get; set; } = true;
    public int PublicReadPermitLimitPerMinute { get; set; } = 30;
    public int PublicSubmitPermitLimitPerMinute { get; set; } = 10;
    public int PublicTokenPermitLimitPerMinute { get; set; } = 20;

    // Policy default: manual testimonials excluded from aggregate rating, count, distribution, and JSON-LD.
    public bool AllowManualTestimonialsInAggregate { get; set; }
}
