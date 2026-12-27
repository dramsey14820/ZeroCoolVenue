using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Web.Features.VenueAdmin;

public static class VenueCloneEndpoints
{
    public static IEndpointRouteBuilder MapVenueCloneEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var ownerGroup = endpoints.MapGroup("/api/admin/settings")
            .RequireAuthorization(AppPolicies.RequireVenueOwner);

        ownerGroup.MapGet("/clone-sources", async (
            IVenueCloneService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetCloneSourcesAsync(cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        ownerGroup.MapPost("/clone-from-sibling", async (
            CloneSettingsFromSiblingRequest request,
            IVenueCloneService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CloneFromSiblingAsync(request, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        return endpoints;
    }
}
