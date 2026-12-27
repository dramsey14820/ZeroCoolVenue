using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class SettlementLedgerEntry : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ReservationId { get; set; }
    public Guid VenueVendorId { get; set; }
    public Guid? ReservationVendorLegId { get; set; }
    public string EntryType { get; set; } = SettlementEntryTypes.LegCharge;
    public int AmountCents { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool IsPaid { get; set; }
    public DateTimeOffset? PaidAtUtc { get; set; }
    public Guid? MarkedPaidByUserId { get; set; }
    public string? PaymentReference { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventReservation? Reservation { get; set; }
    public VenueVendor? VenueVendor { get; set; }
    public ReservationVendorLeg? ReservationVendorLeg { get; set; }
}
