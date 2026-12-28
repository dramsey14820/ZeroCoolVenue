using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PackageModeler;

namespace ZeroCoolVenue.Web.Features.PackageModeler;

public static class PackageModelerEndpoints
{
    public static IEndpointRouteBuilder MapPackageModelerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/portal/package-models")
            .RequireAuthorization(AppPolicies.RequireTenantAccess);

        group.MapGet("/", async (
            IPackageModelerService packageModelerService,
            CancellationToken cancellationToken) =>
        {
            var result = await packageModelerService.GetMySavedModelsAsync(cancellationToken);
            return ToHttpResult(result);
        });

        group.MapGet("/{id:guid}", async (
            Guid id,
            IPackageModelerService packageModelerService,
            CancellationToken cancellationToken) =>
        {
            var result = await packageModelerService.GetMySavedModelByIdAsync(id, cancellationToken);
            return ToHttpResult(result);
        });

        group.MapPost("/", async (
            SavePackageModelRequest request,
            IPackageModelerService packageModelerService,
            CancellationToken cancellationToken) =>
        {
            var result = await packageModelerService.SaveModelAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/portal/package-models/{result.Value!.Id}", result.Value);
        });

        group.MapDelete("/{id:guid}", async (
            Guid id,
            IPackageModelerService packageModelerService,
            CancellationToken cancellationToken) =>
        {
            var result = await packageModelerService.DeleteModelAsync(id, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.NoContent();
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(PackageModelerResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
