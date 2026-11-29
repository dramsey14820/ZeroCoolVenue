namespace ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

public sealed record TenantDomainResponse(Guid Id, string HostName, bool IsPrimary, bool SslVerified);

public sealed record TenantSummaryResponse(
    Guid Id,
    string Name,
    string Slug,
    bool IsActive,
    string TimeZoneId,
    int MaxAdminSeats,
    int UsedAdminSeats,
    string? PrimaryHostName,
    DateTimeOffset CreatedAtUtc);

public sealed record TenantDetailResponse(
    Guid Id,
    string Name,
    string Slug,
    bool IsActive,
    string TimeZoneId,
    int MaxAdminSeats,
    int UsedAdminSeats,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<TenantDomainResponse> Domains);

public sealed record PlatformOverviewResponse(
    int TotalTenants,
    int ActiveTenants,
    int SuspendedTenants,
    int TotalVenueAdmins,
    int TotalVenueCustomers,
    IReadOnlyList<TenantSummaryResponse> Tenants);

public sealed record ProvisionTenantRequest(
    string Name,
    string Slug,
    string PrimaryHostName,
    string TimeZoneId,
    int MaxAdminSeats,
    string InitialAdminFullName,
    string InitialAdminEmail,
    string InitialAdminPassword,
    string? ContactPhone = null,
    string? ContactEmail = null,
    string? AddressLine = null,
    string? CityStateZip = null);

public sealed record UpdateTenantRequest(
    string Name,
    string TimeZoneId,
    int MaxAdminSeats,
    string? ContactPhone = null,
    string? ContactEmail = null,
    string? AddressLine = null,
    string? CityStateZip = null);

public sealed record SetTenantStatusRequest(bool IsActive);

public sealed record AddTenantDomainRequest(string HostName, bool IsPrimary = false, bool SslVerified = false);

public sealed record PlatformResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static PlatformResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static PlatformResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static PlatformResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static PlatformResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record PlatformResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IPlatformAdminService
{
    Task<PlatformOverviewResponse> GetOverviewAsync(CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDetailResponse>> GetTenantByIdAsync(Guid tenantId, CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDetailResponse>> ProvisionTenantAsync(ProvisionTenantRequest request, CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDetailResponse>> UpdateTenantAsync(Guid tenantId, UpdateTenantRequest request, CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDetailResponse>> SetTenantStatusAsync(Guid tenantId, SetTenantStatusRequest request, CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDomainResponse>> AddTenantDomainAsync(Guid tenantId, AddTenantDomainRequest request, CancellationToken cancellationToken = default);
    Task<PlatformResult> RemoveTenantDomainAsync(Guid tenantId, Guid domainId, CancellationToken cancellationToken = default);
}
