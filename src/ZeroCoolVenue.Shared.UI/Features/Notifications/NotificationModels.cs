namespace ZeroCoolVenue.Shared.UI.Features.Notifications;

public static class EmailProviders
{
    public const string MailDev = "MailDev";
    public const string Acs = "Acs";
    public const string Stub = "Stub";
}

public static class SmsProviders
{
    public const string Stub = "Stub";
    public const string Acs = "Acs";
}

public static class NotificationChannels
{
    public const string Email = "Email";
    public const string Sms = "Sms";
}

public static class NotificationTemplates
{
    public const string AccountActivation = "AccountActivation";
    public const string TourConfirmation = "TourConfirmation";
    public const string ReservationUpdate = "ReservationUpdate";
    public const string PaymentReceipt = "PaymentReceipt";
    public const string TestNotification = "TestNotification";
    public const string VendorInvite = "VendorInvite";
    public const string VendorProfileAwaitingApproval = "VendorProfileAwaitingApproval";
    public const string VendorBookingRequest = "VendorBookingRequest";
    public const string VendorLegAccepted = "VendorLegAccepted";
    public const string VendorLegDeclined = "VendorLegDeclined";
    public const string VendorLegExpired = "VendorLegExpired";
    public const string VendorDocumentReminder = "VendorDocumentReminder";
    public const string FinalCountDeadlineReminder = "FinalCountDeadlineReminder";
    public const string VendorMarketplaceApplication = "VendorMarketplaceApplication";
    public const string VenueMarketplaceInvite = "VenueMarketplaceInvite";
    public const string VendorConnectionDecision = "VendorConnectionDecision";
    public const string MfaVerificationCode = "MfaVerificationCode";
    public const string SetupGoLiveRequested = "SetupGoLiveRequested";
    public const string SetupGoLiveApproved = "SetupGoLiveApproved";
    public const string SetupGoLiveChangesRequested = "SetupGoLiveChangesRequested";
    public const string SetupDoneForYouRequested = "SetupDoneForYouRequested";
    public const string SetupStallReminder = "SetupStallReminder";
    public const string ReviewRequest = "ReviewRequest";
    public const string ReviewReminder = "ReviewReminder";
    public const string NewPendingReview = "NewPendingReview";
}

public sealed record NotificationConfigResponse(
    string EmailProvider,
    string SmsProvider,
    string? FromEmail,
    string? FromName,
    string? ReplyToEmail,
    string? FromPhoneNumber,
    bool HasAcsConnectionString,
    string MailDevWebUiUrl);

public sealed record UpdateNotificationConfigRequest(
    string EmailProvider,
    string SmsProvider,
    string? FromEmail,
    string? FromName,
    string? ReplyToEmail,
    string? FromPhoneNumber,
    string? AcsConnectionString);

public sealed record SendTemplatedEmailRequest(
    string ToEmail,
    string TemplateType,
    IReadOnlyDictionary<string, string> Tokens,
    string? ToName = null);

public sealed record SendTemplatedSmsRequest(
    string ToPhoneNumber,
    string TemplateType,
    IReadOnlyDictionary<string, string> Tokens);

public sealed record SendTestNotificationRequest(
    string Channel,
    string Recipient,
    string TemplateType = NotificationTemplates.TestNotification);

public sealed record NotificationDispatchResponse(
    Guid LogId,
    string Channel,
    string Provider,
    string TemplateType,
    string Recipient,
    string Status,
    string? ExternalMessageId,
    string? ErrorMessage,
    DateTimeOffset CreatedAtUtc);

public sealed record NotificationLogResponse(
    Guid Id,
    string Channel,
    string Provider,
    string TemplateType,
    string Recipient,
    string Subject,
    string Status,
    string? ExternalMessageId,
    string? ErrorMessage,
    DateTimeOffset CreatedAtUtc);

public sealed record NotificationResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static NotificationResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static NotificationResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static NotificationResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static NotificationResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record NotificationResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface INotificationService
{
    Task<NotificationResult<NotificationConfigResponse>> GetConfigAsync(CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationConfigResponse>> UpdateConfigAsync(UpdateNotificationConfigRequest request, CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedEmailAsync(SendTemplatedEmailRequest request, CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedEmailForTenantAsync(Guid tenantId, SendTemplatedEmailRequest request, CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationDispatchResponse>> SendPlatformEmailAsync(SendTemplatedEmailRequest request, Guid? tenantId = null, CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedSmsAsync(SendTemplatedSmsRequest request, CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationDispatchResponse>> SendPlatformSmsAsync(SendTemplatedSmsRequest request, Guid? tenantId = null, CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationDispatchResponse>> SendTestNotificationAsync(SendTestNotificationRequest request, CancellationToken cancellationToken = default);
    Task<NotificationResult<IReadOnlyList<NotificationLogResponse>>> GetRecentLogsAsync(int take = 25, CancellationToken cancellationToken = default);
}
