using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;

namespace ZeroCoolVenue.Web.Features.Cms;

public static class CmsEndpoints
{
    public static IEndpointRouteBuilder MapCmsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/storefront/cms/navigation", async (
            HttpContext httpContext,
            IAuthorizationService authorizationService,
            ICmsService cmsService,
            bool preview = false,
            CancellationToken cancellationToken = default) =>
        {
            var previewAuthFailure = await AuthorizePreviewIfRequestedAsync(httpContext, authorizationService, preview);
            if (previewAuthFailure is not null)
            {
                return previewAuthFailure;
            }

            if (preview)
            {
                httpContext.Response.Headers.CacheControl = "no-store, private";
            }

            var result = await cmsService.GetPublicNavigationAsync(preview, cancellationToken);
            return ToHttpResult(result);
        })
        .AllowAnonymous();

        endpoints.MapGet("/api/storefront/cms/pages/{slug}", async (
            string slug,
            HttpContext httpContext,
            IAuthorizationService authorizationService,
            ICmsService cmsService,
            bool preview = false,
            CancellationToken cancellationToken = default) =>
        {
            var previewAuthFailure = await AuthorizePreviewIfRequestedAsync(httpContext, authorizationService, preview);
            if (previewAuthFailure is not null)
            {
                return previewAuthFailure;
            }

            if (preview)
            {
                httpContext.Response.Headers.CacheControl = "no-store, private";
            }

            var result = await cmsService.GetPublicPageBySlugAsync(slug, preview, cancellationToken);
            return ToHttpResult(result);
        })
        .AllowAnonymous();

        var readGroup = endpoints.MapGroup("/api/admin/cms")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/cms")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet("/pages", async (
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.GetAdminPagesAsync(cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapGet("/pages/{id:guid}", async (
            Guid id,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.GetAdminPageByIdAsync(id, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/pages", async (
            CreateCmsPageRequest request,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.CreatePageAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/cms/pages/{result.Value!.Id}", result.Value);
        });

        adminGroup.MapPut("/pages/{id:guid}", async (
            Guid id,
            SaveCmsPageDraftRequest request,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.SavePageDraftAsync(id, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/pages/{id:guid}/publish", async (
            Guid id,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.PublishPageAsync(id, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/pages/{id:guid}/unpublish", async (
            Guid id,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.UnpublishPageAsync(id, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapDelete("/pages/{id:guid}", async (
            Guid id,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.DeletePageAsync(id, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.NoContent();
        });

        readGroup.MapGet("/navigation", async (
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.GetAdminNavigationAsync(cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPut("/navigation", async (
            UpdateSiteNavigationRequest request,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.SaveNavigationDraftAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/navigation/publish", async (
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.PublishNavigationAsync(cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static async Task<IResult?> AuthorizePreviewIfRequestedAsync(
        HttpContext httpContext,
        IAuthorizationService authorizationService,
        bool preview)
    {
        if (!preview)
        {
            return null;
        }

        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        var authorizationResult = await authorizationService.AuthorizeAsync(
            httpContext.User,
            resource: null,
            policyName: AppPolicies.RequireVenueAdmin);

        return authorizationResult.Succeeded
            ? null
            : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static IResult ToHttpResult<T>(CmsResult<T> result) =>
        result.Succeeded
            ? Results.Json(result.Value, statusCode: result.StatusCode)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
