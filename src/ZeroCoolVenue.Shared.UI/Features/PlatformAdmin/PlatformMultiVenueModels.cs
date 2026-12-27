using ZeroCoolVenue.Shared.UI.Features.Auth;

namespace ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

public sealed record PlatformOwnerSummaryDto(
    Guid UserId,
    string FullName,
    string Email,
    int ActiveVenueCount);

public sealed record AddVenueForOwnerRequest(
    string OwnerEmail,
    string Name,
    string Slug,
    string? PrimaryHostName = null,
    string TimeZoneId = "America/Chicago",
    int MaxAdminSeats = 5,
    string? ContactPhone = null,
    string? ContactEmail = null,
    string? AddressLine = null,
    string? CityStateZip = null,
    string? PlanCode = null);

public sealed record LinkVenueOwnerRequest(
    string UserEmail,
    string Role = VenueMembershipRoles.Owner,
    bool IsPrimaryOwner = false);

public interface IPlatformMultiVenueService
{
    Task<PlatformResult<IReadOnlyList<PlatformOwnerSummaryDto>>> GetOwnerAccountsAsync(
        CancellationToken cancellationToken = default);

    Task<PlatformResult<TenantDetailResponse>> AddVenueForExistingOwnerAsync(
        AddVenueForOwnerRequest request,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<IReadOnlyList<VenueMembershipDto>>> GetTenantMembershipsAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<VenueMembershipDto>> LinkExistingVenueToUserAsync(
        Guid tenantId,
        LinkVenueOwnerRequest request,
        CancellationToken cancellationToken = default);

    Task<PlatformResult> UnlinkVenueMemberAsync(
        Guid tenantId,
        Guid userId,
        bool allowRemoveLastVenue = false,
        CancellationToken cancellationToken = default);
}
