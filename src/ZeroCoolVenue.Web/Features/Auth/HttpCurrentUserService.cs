using System.Security.Claims;
using ZeroCoolVenue.Shared.UI.Features.Auth;

namespace ZeroCoolVenue.Web.Features.Auth;

public sealed class HttpCurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ICircuitUserAccessor? _circuitUserAccessor;

    public HttpCurrentUserService(
        IHttpContextAccessor httpContextAccessor,
        ICircuitUserAccessor? circuitUserAccessor = null)
    {
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        _httpContextAccessor = httpContextAccessor;
        _circuitUserAccessor = circuitUserAccessor;
    }

    private ClaimsPrincipal? Principal => _httpContextAccessor.HttpContext?.User ?? _circuitUserAccessor?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId => TryParseGuidClaim(ClaimTypes.NameIdentifier);

    public Guid? TenantId => TryParseGuidClaim(AppClaimTypes.TenantId);

    public string? Email => Principal?.FindFirst(ClaimTypes.Email)?.Value
        ?? Principal?.FindFirst(ClaimTypes.Name)?.Value;

    public string? FullName => Principal?.FindFirst(AppClaimTypes.FullName)?.Value;

    public IReadOnlyCollection<string> Roles =>
        Principal is null
            ? []
            : Principal.FindAll(ClaimTypes.Role).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToArray();

    public bool IsInRole(string role) =>
        !string.IsNullOrWhiteSpace(role) && Principal?.IsInRole(role) == true;

    public bool IsAdministrator =>
        IsAuthenticated && IsInRole(AppRoles.Administrator) && !TenantId.HasValue;

    public bool CanAccessCustomerRecord(Guid? ownerUserId, Guid recordTenantId)
    {
        if (!IsAuthenticated)
        {
            return false;
        }

        if (IsAdministrator)
        {
            return true;
        }

        if (!TenantId.HasValue || TenantId.Value != recordTenantId)
        {
            return false;
        }

        if (IsInRole(AppRoles.VenueAdmin))
        {
            return true;
        }

        if (IsInRole(AppRoles.VenueCustomer))
        {
            return UserId.HasValue && ownerUserId.HasValue && UserId.Value == ownerUserId.Value;
        }

        return false;
    }

    private Guid? TryParseGuidClaim(string claimType)
    {
        var value = Principal?.FindFirst(claimType)?.Value;
        return Guid.TryParse(value, out var parsed) ? parsed : null;
    }
}
