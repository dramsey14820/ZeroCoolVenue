using System.Security.Claims;

namespace ZeroCoolVenue.Web.Features.Auth;

public interface ICircuitUserAccessor
{
    ClaimsPrincipal? User { get; set; }
}

public sealed class CircuitUserAccessor : ICircuitUserAccessor
{
    public ClaimsPrincipal? User { get; set; }
}
