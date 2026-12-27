using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VendorDocument : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid VenueVendorId { get; set; }
    public Guid? VendorRosterPersonId { get; set; }
    public string DocumentType { get; set; } = VendorDocumentTypes.CertificateOfInsurance;
    public string? CustomTypeLabel { get; set; }
    public string CredentialScope { get; set; } = VendorCredentialScopes.Company;
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public string StorageKey { get; set; } = string.Empty;
    public DateOnly? ExpiresOn { get; set; }
    public string VerificationStatus { get; set; } = VendorDocumentStatuses.Uploaded;
    public string VerificationChecklistJson { get; set; } = "{}";
    public string? RejectionReason { get; set; }
    public Guid? UploadedByUserId { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; }
    public Guid? VerifiedByUserId { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public DateTimeOffset? LastReminderSentAtUtc { get; set; }
    public int? LastReminderDaysThreshold { get; set; }

    public Tenant? Tenant { get; set; }
    public VenueVendor? VenueVendor { get; set; }
    public VendorRosterPerson? VendorRosterPerson { get; set; }
}
