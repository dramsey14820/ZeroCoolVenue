using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventSheetVendorEntry : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EventSheetId { get; set; }
    public Guid? ReservationVendorLegId { get; set; }
    public string VendorNameSnapshot { get; set; } = string.Empty;
    public string CategorySnapshot { get; set; } = VendorCategories.Other;
    public string? OfferingNameSnapshot { get; set; }
    public string? LegStatusSnapshot { get; set; }
    public bool IsDeparted { get; set; }
    public string? DayOfContactName { get; set; }
    public string? DayOfContactPhone { get; set; }
    public string? DayOfContactEmail { get; set; }
    public string ContactVisibility { get; set; } = SheetContactVisibilities.AllParticipants;
    public int ArrivalDayOffset { get; set; }
    public TimeOnly? ArrivalLocal { get; set; }
    public int SetupReadyDayOffset { get; set; }
    public TimeOnly? SetupReadyLocal { get; set; }
    public int TeardownStartDayOffset { get; set; }
    public TimeOnly? TeardownStartLocal { get; set; }
    public int DepartureDayOffset { get; set; }
    public TimeOnly? DepartureLocal { get; set; }
    public string? LoadInNotes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public EventSheet? EventSheet { get; set; }
    public ReservationVendorLeg? ReservationVendorLeg { get; set; }
}
