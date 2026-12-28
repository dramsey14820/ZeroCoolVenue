using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;

namespace ZeroCoolVenue.Web.Features.SitePublishing;

public static class SitePublishingEndpoints
{
    public static IEndpointRouteBuilder MapSitePublishingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/site-publishing")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/site-publishing")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet("/status", async (
            ISitePublishingService publishingService,
            CancellationToken cancellationToken) =>
        {
            var result = await publishingService.GetStatusAsync(cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapGet("/draft", async (
            ISitePublishingService publishingService,
            CancellationToken cancellationToken) =>
        {
            var result = await publishingService.GetDraftAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/draft", async (
            SaveSiteDraftRequest request,
            ISitePublishingService publishingService,
            CancellationToken cancellationToken) =>
        {
            var result = await publishingService.SaveDraftAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapDelete("/draft", async (
            ISitePublishingService publishingService,
            CancellationToken cancellationToken) =>
        {
            var result = await publishingService.DiscardDraftAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/publish", async (
            PublishSiteDraftRequest? request,
            ISitePublishingService publishingService,
            CancellationToken cancellationToken) =>
        {
            var result = await publishingService.PublishDraftAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapGet("/versions", async (
            ISitePublishingService publishingService,
            CancellationToken cancellationToken) =>
        {
            var result = await publishingService.GetVersionsAsync(cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapGet("/versions/{versionId:guid}", async (
            Guid versionId,
            ISitePublishingService publishingService,
            CancellationToken cancellationToken) =>
        {
            var result = await publishingService.GetVersionDetailAsync(versionId, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/versions/{versionId:guid}/restore", async (
            Guid versionId,
            ISitePublishingService publishingService,
            CancellationToken cancellationToken) =>
        {
            var result = await publishingService.RestoreVersionAsync(versionId, cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapPost("/preview/enable", (HttpContext httpContext) =>
        {
            httpContext.Response.Cookies.Append(
                SitePublishingConstants.PreviewCookieName,
                "1",
                new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = httpContext.Request.IsHttps,
                    IsEssential = true,
                    MaxAge = TimeSpan.FromHours(8),
                    Path = "/"
                });

            return Results.Ok(new { previewEnabled = true });
        });

        readGroup.MapPost("/preview/disable", (HttpContext httpContext) =>
        {
            httpContext.Response.Cookies.Delete(
                SitePublishingConstants.PreviewCookieName,
                new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = httpContext.Request.IsHttps,
                    Path = "/"
                });

            return Results.Ok(new { previewEnabled = false });
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(SitePublishingResult<T> result)
    {
        if (result.Succeeded)
        {
            return Results.Json(result.Value, statusCode: result.StatusCode);
        }

        return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
    }
}
