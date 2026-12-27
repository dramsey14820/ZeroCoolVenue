using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class ReservationVendorLeg : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ReservationId { get; set; }
    public Guid VenueVendorId { get; set; }
    public Guid? VendorOfferingId { get; set; }
    public string OfferingNameSnapshot { get; set; } = string.Empty;
    public string VendorNameSnapshot { get; set; } = string.Empty;
    public string CategorySnapshot { get; set; } = VendorCategories.Other;
    public string PricingModelSnapshot { get; set; } = VendorPricingModels.Flat;
    public int UnitPriceCentsSnapshot { get; set; }
    public int Quantity { get; set; } = 1;
    public int? GuestCountSnapshot { get; set; }
    public decimal? DurationHoursSnapshot { get; set; }
    public int? MinimumGuestCountSnapshot { get; set; }
    public int? MinimumChargeCentsSnapshot { get; set; }
    public int SubtotalCents { get; set; }
    public int RefundedCents { get; set; }
    public string LegStatus { get; set; } = VendorLegStatuses.PendingVendorConfirmation;
    public string? DecisionReason { get; set; }
    public string? ResponseTokenHash { get; set; }
    public DateTimeOffset HoldExpiresAtUtc { get; set; }
    public DateTimeOffset? RespondedAtUtc { get; set; }
    public Guid? RespondedByUserId { get; set; }
    public Guid? AssignedRosterPersonId { get; set; }
    public DateOnly? FinalCountDeadlineDate { get; set; }
    public Guid? ReplacedByLegId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventReservation? Reservation { get; set; }
    public VenueVendor? VenueVendor { get; set; }
    public VendorOffering? VendorOffering { get; set; }
    public VendorRosterPerson? AssignedRosterPerson { get; set; }
}
