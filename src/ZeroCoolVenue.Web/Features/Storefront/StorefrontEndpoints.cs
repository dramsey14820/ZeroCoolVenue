using System.Text;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Storefront;

namespace ZeroCoolVenue.Web.Features.Storefront;

public static class StorefrontEndpoints
{
    public static IEndpointRouteBuilder MapStorefrontEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/storefront/spaces", async (
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.GetPublicSpacesAsync(cancellationToken);
            return ToHttpResult(result);
        })
        .AllowAnonymous();

        endpoints.MapGet("/api/storefront/packages", async (
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.GetPublicPackagesAsync(cancellationToken);
            return ToHttpResult(result);
        })
        .AllowAnonymous();

        endpoints.MapGet("/api/storefront/snapshot", async (
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.GetStorefrontSnapshotAsync(cancellationToken);
            return ToHttpResult(result);
        })
        .AllowAnonymous();

        endpoints.MapGet("/sitemap.xml", async (
            HttpRequest request,
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.GenerateSitemapXmlAsync(
                request.Scheme,
                request.Host.Value ?? string.Empty,
                cancellationToken);

            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Content(result.Value!, "application/xml", Encoding.UTF8);
        })
        .AllowAnonymous();

        var readAdminGroup = endpoints.MapGroup("/api/admin/catalog")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/catalog")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readAdminGroup.MapGet("/spaces", async (
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.GetAdminSpacesAsync(cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/spaces", async (
            UpsertVenueSpaceRequest request,
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.CreateSpaceAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/catalog/spaces/{result.Value!.Id}", result.Value);
        });

        adminGroup.MapPut("/spaces/{id:guid}", async (
            Guid id,
            UpsertVenueSpaceRequest request,
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.UpdateSpaceAsync(id, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapDelete("/spaces/{id:guid}", async (
            Guid id,
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.DeleteSpaceAsync(id, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.NoContent();
        });

        readAdminGroup.MapGet("/packages", async (
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.GetAdminPackagesAsync(cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/packages", async (
            UpsertEventPackageRequest request,
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.CreatePackageAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/catalog/packages/{result.Value!.Id}", result.Value);
        });

        adminGroup.MapPut("/packages/{id:guid}", async (
            Guid id,
            UpsertEventPackageRequest request,
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.UpdatePackageAsync(id, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapDelete("/packages/{id:guid}", async (
            Guid id,
            IStorefrontCatalogService catalogService,
            CancellationToken cancellationToken) =>
        {
            var result = await catalogService.DeletePackageAsync(id, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.NoContent();
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(StorefrontResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
