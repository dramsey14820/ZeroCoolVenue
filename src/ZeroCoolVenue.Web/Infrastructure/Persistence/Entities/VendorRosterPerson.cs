using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VendorRosterPerson : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid VenueVendorId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string RoleOrLicenseType { get; set; } = VendorDocumentTypes.BartenderLicense;
    public string? LicenseNumber { get; set; }
    public DateOnly? LicenseExpiresOn { get; set; }
    public string VerificationStatus { get; set; } = VendorDocumentStatuses.Uploaded;
    public Guid? VerifiedByUserId { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public VenueVendor? VenueVendor { get; set; }
    public ICollection<VendorDocument> Documents { get; init; } = [];
}
