namespace ZeroCoolVenue.Shared.UI.Features.Payments;

public static class PaymentProviders
{
    public const string Stub = "Stub";
    public const string StripeConnect = "StripeConnect";
    public const string StripeApiKeys = "StripeApiKeys";
}

public static class PaymentTypes
{
    public const string Deposit = "Deposit";
    public const string Balance = "Balance";
}

public static class PaymentStatuses
{
    public const string Pending = "Pending";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
    public const string Refunded = "Refunded";
}

public sealed record PublicPaymentPolicyResponse(
    string VenueName,
    string Provider,
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent,
    string Currency);

public sealed record PaymentConfigResponse(
    string Provider,
    string? PublishableKey,
    string? ConnectedAccountId,
    bool HasSecretKey,
    bool HasWebhookSecret,
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent);

public sealed record UpdatePaymentConfigRequest(
    string Provider,
    string? PublishableKey,
    string? ConnectedAccountId,
    string? SecretKey,
    string? WebhookSecret);

public sealed record CheckoutVendorAddOnInput(
    Guid VendorOfferingId,
    int Quantity = 1);

public sealed record CheckoutLineItemDto(
    string Label,
    string Category,
    int AmountCents,
    int Quantity,
    Guid? VendorLegId = null,
    string? LegStatus = null);

public sealed record CreateCheckoutRequest(
    string PaymentType,
    Guid? ReservationId,
    DateOnly? EventDate,
    string FullName,
    string Email,
    string? Phone,
    string? EventType,
    string? PackageName,
    bool AcceptedNonRefundableTerms,
    string? SuccessUrl = null,
    string? CancelUrl = null,
    Guid? PackageId = null,
    int? GuestCount = null,
    decimal? EventDurationHours = null,
    IReadOnlyList<CheckoutVendorAddOnInput>? VendorAddOns = null,
    bool IncludesAlcoholService = false,
    IReadOnlyList<Guid>? AcceptedAttestationRuleIds = null);

public sealed record CheckoutSessionResponse(
    Guid PaymentId,
    Guid? ReservationId,
    Guid? LeadId,
    string Provider,
    string ExternalCheckoutId,
    string CheckoutUrl,
    string PaymentType,
    int AmountCents,
    string Currency,
    string Status,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<CheckoutLineItemDto>? LineItems = null);

public sealed record WebhookProcessingResponse(
    bool Processed,
    bool AlreadyProcessed,
    string EventType,
    Guid? PaymentId,
    string? PaymentStatus,
    Guid? ReservationId,
    string? ReservationStatus);

public sealed record PaymentHistoryItemResponse(
    Guid Id,
    Guid? ReservationId,
    Guid? LeadId,
    string Provider,
    string ExternalCheckoutId,
    string? ExternalPaymentId,
    string PaymentType,
    int AmountCents,
    string Currency,
    string Status,
    DateTimeOffset TermsAcceptedAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record PaymentResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static PaymentResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static PaymentResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static PaymentResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static PaymentResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record PaymentResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IPaymentService
{
    Task<PaymentResult<PublicPaymentPolicyResponse>> GetPublicPolicyAsync(CancellationToken cancellationToken = default);
    Task<PaymentResult<PaymentConfigResponse>> GetAdminConfigAsync(CancellationToken cancellationToken = default);
    Task<PaymentResult<PaymentConfigResponse>> UpdateAdminConfigAsync(UpdatePaymentConfigRequest request, CancellationToken cancellationToken = default);
    Task<PaymentResult<CheckoutSessionResponse>> CreateCheckoutSessionAsync(CreateCheckoutRequest request, CancellationToken cancellationToken = default);
    Task<PaymentResult<WebhookProcessingResponse>> ProcessStripeWebhookAsync(string payload, string signatureHeader, CancellationToken cancellationToken = default);
    Task<PaymentResult<IReadOnlyList<PaymentHistoryItemResponse>>> GetAdminHistoryAsync(int take = 50, CancellationToken cancellationToken = default);
}
