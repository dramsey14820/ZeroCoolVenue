namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public sealed record VendorInviteSummaryDto(
    Guid Id,
    Guid VenueVendorId,
    string InviteeName,
    string Category,
    string InviteeEmail,
    string Status,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? AcceptedAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record InviteVendorRequest(
    string InviteeName,
    string Category,
    string Email,
    int ExpiryDays = 7);

public sealed record InviteVendorResponse(
    Guid VenueVendorId,
    Guid InviteId,
    string InviteeEmail,
    string InviteUrl,
    DateTimeOffset ExpiresAtUtc,
    bool NotificationDispatched);

public sealed record InvitePreviewResponse(
    Guid InviteId,
    string VenueName,
    string InviteeName,
    string Category,
    string InviteeEmail,
    DateTimeOffset ExpiresAtUtc,
    bool AccountAlreadyExists);

public sealed record AcceptVendorInviteRequest(
    string Token,
    string Password,
    string BusinessName,
    string ContactName,
    string? Phone,
    string? WebsiteUrl,
    string? Description);

public sealed record AcceptVendorInviteResponse(
    Guid VenueVendorId,
    Guid VendorAccountId,
    string ApprovalStatus,
    string RedirectPath);

public sealed record VenueVendorSummaryDto(
    Guid Id,
    Guid VendorAccountId,
    bool HasLoginAccount,
    string BusinessName,
    string DisplayName,
    string ContactName,
    string Email,
    string? Phone,
    string? WebsiteUrl,
    string? Description,
    string? EffectiveDescription,
    string? LogoUrl,
    string PrimaryCategory,
    string ApprovalStatus,
    string? DisplayNameOverride,
    string? DescriptionOverride,
    IReadOnlyList<string> PhotoUrls,
    string? LoadInNotes,
    bool ManagedByVenue,
    bool IsVisibleOnStorefront,
    DateTimeOffset? ApprovedAtUtc,
    DateTimeOffset? SuspendedOrRemovedAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    VendorInviteSummaryDto? LatestInvite);

public sealed record CreateVenueManagedVendorRequest(
    string BusinessName,
    string ContactName,
    string Email,
    string PrimaryCategory,
    string? Phone,
    string? WebsiteUrl,
    string? Description,
    string? LoadInNotes,
    IReadOnlyList<string>? PhotoUrls,
    bool ApproveImmediately = false);

public sealed record UpdateVenueVendorAdminRequest(
    string BusinessName,
    string ContactName,
    string? Phone,
    string? WebsiteUrl,
    string? Description,
    string PrimaryCategory,
    string? DisplayNameOverride,
    string? DescriptionOverride,
    string? LoadInNotes,
    IReadOnlyList<string>? PhotoUrls,
    bool IsVisibleOnStorefront);

public sealed record UpdateVendorSelfProfileRequest(
    string BusinessName,
    string ContactName,
    string? Phone,
    string? WebsiteUrl,
    string? Description,
    string? LogoUrl,
    string? DisplayNameOverride,
    string? DescriptionOverride,
    string? LoadInNotes,
    IReadOnlyList<string>? PhotoUrls);

public sealed record SetVendorApprovalStatusRequest(
    string ApprovalStatus,
    bool? IsVisibleOnStorefront = null);

public sealed record VendorResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static VendorResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static VendorResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static VendorResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static VendorResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record VendorResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IVendorManagementService
{
    Task<VendorResult<IReadOnlyList<VenueVendorSummaryDto>>> GetVenueVendorsAsync(
        string? approvalStatus = null,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VenueVendorSummaryDto>> GetVenueVendorByIdAsync(
        Guid venueVendorId,
        CancellationToken cancellationToken = default);

    Task<VendorResult<InviteVendorResponse>> InviteVendorAsync(
        InviteVendorRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult> RevokeInviteAsync(
        Guid inviteId,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VenueVendorSummaryDto>> CreateVenueManagedVendorAsync(
        CreateVenueManagedVendorRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VenueVendorSummaryDto>> UpdateVenueVendorAsAdminAsync(
        Guid venueVendorId,
        UpdateVenueVendorAdminRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VenueVendorSummaryDto>> SetVendorApprovalStatusAsync(
        Guid venueVendorId,
        SetVendorApprovalStatusRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<InvitePreviewResponse>> PreviewInviteAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<VendorResult<AcceptVendorInviteResponse>> AcceptInviteAsync(
        AcceptVendorInviteRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VenueVendorSummaryDto>> GetMyVendorProfileAsync(
        CancellationToken cancellationToken = default);

    Task<VendorResult<VenueVendorSummaryDto>> UpdateMyVendorProfileAsync(
        UpdateVendorSelfProfileRequest request,
        CancellationToken cancellationToken = default);
}
