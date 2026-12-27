using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Web.Features.VenueAdmin;

public static class SelfServeLocationEndpoints
{
    public static IEndpointRouteBuilder MapSelfServeLocationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var ownerGroup = endpoints.MapGroup("/api/admin/locations")
            .RequireAuthorization(AppPolicies.RequireVenueOwner);

        ownerGroup.MapGet("/quote", async (
            ISelfServeLocationService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAddLocationQuoteAsync(cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        ownerGroup.MapPost("/checkout", async (
            SelfServeAddLocationRequest request,
            ISelfServeLocationService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateLocationWithSaasCheckoutAsync(request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/admin?venue={result.Value.Venue.Slug}", result.Value);
        });

        return endpoints;
    }
}
