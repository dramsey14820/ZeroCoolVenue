using ZeroCoolVenue.Shared.UI.Features.Storefront;

namespace ZeroCoolVenue.Web.Features.Storefront;

public static class OwnerLocationsEndpoints
{
    public static IEndpointRouteBuilder MapOwnerLocationsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/storefront/owner-locations", async (
            IOwnerLocationsDirectoryService service,
            CancellationToken cancellationToken) =>
        {
            var response = await service.GetPublicLocationsForCurrentVenueAsync(cancellationToken);
            if (!response.IsEnabled)
            {
                return Results.Problem(
                    detail: "Public owner locations directory is not enabled for this venue.",
                    statusCode: StatusCodes.Status404NotFound);
            }

            return Results.Ok(response);
        }).AllowAnonymous();

        return endpoints;
    }
}
