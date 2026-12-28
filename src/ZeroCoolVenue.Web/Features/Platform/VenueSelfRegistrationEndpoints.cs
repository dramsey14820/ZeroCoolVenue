using ZeroCoolVenue.Shared.UI.Features.Platform;

namespace ZeroCoolVenue.Web.Features.Platform;

public static class VenueSelfRegistrationEndpoints
{
    public static IEndpointRouteBuilder MapVenueSelfRegistrationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/platform").AllowAnonymous();

        group.MapGet("/slug-availability", async (
            string? slug,
            IVenueSelfRegistrationService registrationService,
            CancellationToken cancellationToken) =>
        {
            var result = await registrationService.CheckSlugAvailabilityAsync(slug, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPost("/register-venue", async (
            RegisterVenueRequest request,
            IVenueSelfRegistrationService registrationService,
            CancellationToken cancellationToken) =>
        {
            var result = await registrationService.RegisterVenueAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/superadmin/tenants/{result.Value!.TenantId}", result.Value);
        });

        return endpoints;
    }
}
