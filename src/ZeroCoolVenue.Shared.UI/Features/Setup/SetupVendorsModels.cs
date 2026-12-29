using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public sealed record SetupVendorComplianceSummaryDto(
    int TotalDocuments,
    int VerifiedDocuments,
    int PendingVerificationDocuments,
    int IssueDocuments,
    string SummaryStatus,
    string SummaryLabel);

public sealed record SetupVendorStatusItemDto(
    Guid VenueVendorId,
    string BusinessName,
    string DisplayName,
    string PrimaryCategory,
    string ContactName,
    string Email,
    string ApprovalStatus,
    bool IsVisibleOnStorefront,
    string? LatestInviteStatus,
    DateTimeOffset? InviteExpiresAtUtc,
    int TotalOfferingsCount,
    int ActiveOfferingsCount,
    SetupVendorComplianceSummaryDto Compliance,
    string SetupReadinessLabel,
    bool IsPendingOnboarding);

public sealed record SetupVendorsOverviewDto(
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    bool IsOwner,
    bool CanEdit,
    bool CanApproveVendors,
    bool AllowPendingVendorsAtGoLive,
    bool AttestedNoOutsideVendors,
    DateTimeOffset? AttestedAtUtc,
    string? AttestationNote,
    bool IsStepComplete,
    string StepCompletionNote,
    int TotalVendorCount,
    int ApprovedVendorCount,
    int PendingVendorCount,
    int TotalOfferingsCount,
    int VerifiedDocumentsCount,
    IReadOnlyList<SetupVendorStatusItemDto> Vendors);

public sealed record AttestNoOutsideVendorsRequest(string? Note = null);

public sealed record SetupInviteVendorResultDto(
    InviteVendorResponse Invite,
    SetupVendorsOverviewDto Overview);

public interface ISetupVendorsService
{
    Task<SetupResult<SetupVendorsOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupInviteVendorResultDto>> InviteVendorFromSetupAsync(
        InviteVendorRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupVendorsOverviewDto>> ApproveVendorFromSetupAsync(
        Guid venueVendorId,
        bool visibleOnStorefront = true,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupVendorsOverviewDto>> AttestNoOutsideVendorsAsync(
        AttestNoOutsideVendorsRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupVendorsOverviewDto>> ClearNoOutsideVendorsAttestationAsync(
        CancellationToken cancellationToken = default);
}
