using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class Payment : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? ReservationId { get; set; }
    public Guid? CustomerUserId { get; set; }
    public Guid? LeadId { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string ExternalCheckoutId { get; set; } = string.Empty;
    public string? ExternalPaymentId { get; set; }
    public string PaymentType { get; set; } = string.Empty;
    public int AmountCents { get; set; }
    public string Currency { get; set; } = "usd";
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset TermsAcceptedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventReservation? Reservation { get; set; }
    public Lead? Lead { get; set; }
    public ApplicationUser? CustomerUser { get; set; }
}
