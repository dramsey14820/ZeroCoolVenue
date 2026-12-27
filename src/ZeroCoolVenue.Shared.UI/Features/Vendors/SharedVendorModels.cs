namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public sealed record SiblingVenueVendorCandidateDto(
    Guid SourceVenueVendorId,
    Guid SourceTenantId,
    string SourceVenueName,
    Guid VendorAccountId,
    string BusinessName,
    string ContactName,
    string Email,
    string PrimaryCategory,
    bool HasLoginAccount,
    int ActiveOfferingsCount,
    int DocumentCount,
    DateTimeOffset? ApprovedAtUtc);

public sealed record ApproveSiblingVendorRequest(
    Guid SourceVenueVendorId,
    bool CopyOfferings = true,
    bool CopyDocumentsForVerification = true,
    bool ApproveImmediately = false,
    bool MakeVisibleOnStorefront = false,
    string? LoadInNotesOverride = null);

public sealed record ApproveSiblingVendorResponse(
    VenueVendorSummaryDto VenueVendor,
    int OfferingsCopiedCount,
    int DocumentsCarriedOverCount,
    string VerificationNote);

public sealed record SharedVendorDocumentViewDto(
    Guid DocumentId,
    Guid SourceTenantId,
    string SourceVenueName,
    Guid VendorAccountId,
    string BusinessName,
    string DocumentType,
    string? CustomTypeLabel,
    string OriginalFileName,
    string ContentType,
    DateOnly? ExpiresOn,
    string VerificationStatus,
    bool IsCurrentVenueDocument,
    DateTimeOffset UploadedAtUtc);

public interface ISharedVendorRelationshipService
{
    Task<VendorResult<IReadOnlyList<SiblingVenueVendorCandidateDto>>> GetSiblingApprovedVendorsAsync(
        CancellationToken cancellationToken = default);

    Task<VendorResult<ApproveSiblingVendorResponse>> LinkOrApproveFromSiblingVenueAsync(
        ApproveSiblingVendorRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<SharedVendorDocumentViewDto>>> GetSharedVendorDocumentsAsync(
        Guid venueVendorId,
        CancellationToken cancellationToken = default);
}
