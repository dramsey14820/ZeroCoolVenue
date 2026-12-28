namespace ZeroCoolVenue.Shared.UI.Features.Auth;

public sealed record RegisterCustomerRequest(
    string FullName,
    string Email,
    string Password);

public sealed record LoginRequest(
    string Email,
    string Password,
    bool RememberMe = false);

public sealed record AuthUserResponse(
    Guid UserId,
    string Email,
    string FullName,
    Guid? TenantId,
    IReadOnlyList<string> Roles);

public sealed record AuthResult(
    bool Succeeded,
    int StatusCode,
    string? ErrorMessage,
    AuthUserResponse? User,
    bool RequiresMfa = false,
    string? MfaChallengeToken = null,
    IReadOnlyList<string>? AvailableMfaMethods = null,
    string? DefaultMfaMethod = null,
    string? MfaMaskedEmail = null,
    string? MfaMaskedPhoneNumber = null);

public interface IAuthService
{
    Task<AuthResult> RegisterCustomerAsync(
        RegisterCustomerRequest request,
        CancellationToken cancellationToken = default);

    Task<AuthResult> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default);

    Task LogoutAsync(CancellationToken cancellationToken = default);
}

public interface ICurrentUserService
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    Guid? TenantId { get; }
    string? Email { get; }
    string? FullName { get; }
    IReadOnlyCollection<string> Roles { get; }
    bool IsInRole(string role);
    bool IsAdministrator { get; }
    bool CanAccessCustomerRecord(Guid? ownerUserId, Guid recordTenantId);
}
