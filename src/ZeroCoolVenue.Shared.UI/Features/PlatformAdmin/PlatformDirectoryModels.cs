namespace ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

public static class PlatformDirectoryCategories
{
    public const string Tenants = "tenants";
    public const string ActiveTenants = "active-tenants";
    public const string SuspendedTenants = "suspended-tenants";
    public const string VenueAdmins = "venue-admins";
    public const string VenueCustomers = "venue-customers";
}

public sealed record PlatformVenueAdminSummaryDto(
    Guid UserId,
    string FullName,
    string Email,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    int VenueCount,
    string PrimaryVenueSummary);

public sealed record PlatformVenueAdminMembershipItemDto(
    Guid TenantId,
    string TenantName,
    string TenantSlug,
    string Role,
    bool IsPrimaryOwner,
    bool IsActive);

public sealed record PlatformVenueAdminDetailDto(
    Guid UserId,
    string FullName,
    string Email,
    string? PhoneNumber,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<PlatformVenueAdminMembershipItemDto> Memberships);

public sealed record PlatformVenueCustomerSummaryDto(
    Guid UserId,
    string FullName,
    string Email,
    Guid TenantId,
    string TenantName,
    string TenantSlug,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    int TourCount,
    int ReservationCount);

public sealed record PlatformVenueCustomerDetailDto(
    Guid UserId,
    string FullName,
    string Email,
    string? PhoneNumber,
    Guid TenantId,
    string TenantName,
    string TenantSlug,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    int LeadCount,
    int TourCount,
    int ReservationCount,
    int PaymentCount,
    long TotalPaidCents);

public interface IPlatformDirectoryService
{
    Task<PlatformResult<IReadOnlyList<TenantSummaryResponse>>> GetTenantsAsync(
        string? statusFilter = null,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<IReadOnlyList<PlatformVenueAdminSummaryDto>>> GetVenueAdminsAsync(
        CancellationToken cancellationToken = default);

    Task<PlatformResult<PlatformVenueAdminDetailDto>> GetVenueAdminByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<IReadOnlyList<PlatformVenueCustomerSummaryDto>>> GetVenueCustomersAsync(
        CancellationToken cancellationToken = default);

    Task<PlatformResult<PlatformVenueCustomerDetailDto>> GetVenueCustomerByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
