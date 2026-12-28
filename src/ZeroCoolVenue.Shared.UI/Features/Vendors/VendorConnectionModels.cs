namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public static class VendorConnectionDirections
{
    public const string VendorToVenue = "VendorToVenue";
    public const string VenueToVendor = "VenueToVendor";
}

public static class VendorConnectionStatuses
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Declined = "Declined";
    public const string Expired = "Expired";
    public const string Cancelled = "Cancelled";
}

public sealed record ApplyToVenuesRequest(
    IReadOnlyList<Guid> VenueTenantIds,
    string? Message = null,
    string? ProposedCategory = null,
    int ExpiryDays = 14);

public sealed record InviteMarketplaceVendorRequest(
    string? Message = null,
    string? ProposedCategory = null,
    int ExpiryDays = 14);

public sealed record RespondToConnectionTokenRequest(
    string Token,
    bool Approve,
    string? Note = null);

public sealed record RespondToConnectionRequest(
    bool Approve,
    string? Note = null);

public sealed record VendorConnectionRequestDto(
    Guid Id,
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    Guid VendorAccountId,
    string VendorBusinessName,
    string VendorContactName,
    string VendorEmail,
    string Direction,
    string Status,
    string ProposedCategory,
    string? Message,
    string? ResponseNote,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RespondedAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record CreatedVendorConnectionDto(
    VendorConnectionRequestDto Request,
    bool NotificationDispatched);

public sealed record ApplyToVenuesResponse(
    IReadOnlyList<CreatedVendorConnectionDto> Created,
    IReadOnlyList<Guid> SkippedAlreadyConnectedVenueIds,
    IReadOnlyList<Guid> SkippedPendingVenueIds);

public sealed record VendorConnectionTokenPreviewDto(
    Guid ConnectionRequestId,
    string Direction,
    string Status,
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    Guid VendorAccountId,
    string VendorBusinessName,
    string VendorCategory,
    string? VendorCity,
    string? VendorState,
    string? VendorDescription,
    string? Message,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record RespondToConnectionResponse(
    VendorConnectionRequestDto Request,
    Guid? VenueVendorId,
    string? VenueVendorApprovalStatus);

public interface IVendorConnectionService
{
    Task<VendorResult<ApplyToVenuesResponse>> ApplyToVenuesAsync(
        ApplyToVenuesRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<CreatedVendorConnectionDto>> InviteMarketplaceVendorAsync(
        Guid vendorAccountId,
        InviteMarketplaceVendorRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<VendorConnectionRequestDto>>> GetMyVendorConnectionsAsync(
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<VendorConnectionRequestDto>>> GetVenueConnectionsAsync(
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorConnectionTokenPreviewDto>> PreviewConnectionTokenAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<VendorResult<RespondToConnectionResponse>> RespondByTokenAsync(
        RespondToConnectionTokenRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<RespondToConnectionResponse>> RespondAsVenueAdminAsync(
        Guid connectionRequestId,
        RespondToConnectionRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<RespondToConnectionResponse>> RespondAsVendorAsync(
        Guid connectionRequestId,
        RespondToConnectionRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult> CancelConnectionRequestAsync(
        Guid connectionRequestId,
        CancellationToken cancellationToken = default);
}
