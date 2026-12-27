namespace ZeroCoolVenue.Shared.UI.Features.Auth;

public static class VenueMembershipRoles
{
    public const string Owner = "Owner";
    public const string Manager = "Manager";
    public const string ReadOnly = "ReadOnly";

    public static readonly IReadOnlyList<string> All = [Owner, Manager, ReadOnly];

    public static bool IsValid(string? role) =>
        !string.IsNullOrWhiteSpace(role) && All.Contains(role.Trim(), StringComparer.Ordinal);

    public static int GetRank(string? role) => role?.Trim() switch
    {
        Owner => 3,
        Manager => 2,
        ReadOnly => 1,
        _ => 0
    };

    public static bool CanRead(string? role) => GetRank(role) >= 1;

    public static bool CanWrite(string? role) => GetRank(role) >= 2;

    public static bool IsOwner(string? role) => GetRank(role) >= 3;

    public static bool MeetsMinimum(string? actualRole, string minimumRole) =>
        GetRank(actualRole) > 0 && GetRank(minimumRole) > 0 && GetRank(actualRole) >= GetRank(minimumRole);
}

public sealed class MultiVenueOptions
{
    public const string SectionName = "MultiVenue";

    /// <summary>
    /// Policy default: platform-admin-assisted venue creation (false).
    /// Flip to true when self-serve multi-location creation and pricing checkout are enabled.
    /// </summary>
    public bool AllowSelfServeVenueCreation { get; set; }

    /// <summary>
    /// Policy default: owner-level public landing page and cross-location links are OFF (false).
    /// </summary>
    public bool EnableOwnerPublicLanding { get; set; }
}

public sealed record UserVenueSummaryDto(
    Guid TenantId,
    string Slug,
    string Name,
    string CityStateZip,
    string Role,
    bool IsPrimaryOwner,
    bool TenantIsActive);

public sealed record VenueMembershipDto(
    Guid Id,
    Guid UserId,
    string FullName,
    string Email,
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string Role,
    bool IsPrimaryOwner,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertVenueMembershipRequest(
    Guid UserId,
    Guid TenantId,
    string Role,
    bool IsPrimaryOwner = false,
    bool IsActive = true);

public sealed record VenueMembershipResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static VenueMembershipResult Ok(int statusCode = 200) => new(true, statusCode, null);

    public static VenueMembershipResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);

    public static VenueMembershipResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);

    public static VenueMembershipResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record VenueMembershipResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IVenueMembershipService
{
    Task<IReadOnlyList<UserVenueSummaryDto>> GetUserVenuesAsync(
        Guid userId,
        bool includeInactiveTenants = false,
        CancellationToken cancellationToken = default);

    Task<VenueMembershipDto?> GetMembershipAsync(
        Guid userId,
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<string?> GetEffectiveRoleAsync(
        Guid userId,
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<bool> HasAccessAsync(
        Guid userId,
        Guid tenantId,
        string minimumRole = VenueMembershipRoles.ReadOnly,
        CancellationToken cancellationToken = default);

    Task<VenueMembershipResult<VenueMembershipDto>> UpsertMembershipAsync(
        UpsertVenueMembershipRequest request,
        CancellationToken cancellationToken = default);

    Task<VenueMembershipResult> DeactivateMembershipAsync(
        Guid userId,
        Guid tenantId,
        bool allowRemoveLastVenue = false,
        CancellationToken cancellationToken = default);
}
