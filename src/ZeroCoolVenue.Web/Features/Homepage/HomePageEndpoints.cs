using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Homepage;

namespace ZeroCoolVenue.Web.Features.Homepage;

public static class HomePageEndpoints
{
    public static IEndpointRouteBuilder MapHomePageEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/storefront/homepage", async (
            IHomePageService homePageService,
            CancellationToken cancellationToken) =>
        {
            var result = await homePageService.GetPublicHomePageAsync(cancellationToken);
            return ToHttpResult(result);
        })
        .AllowAnonymous();

        var readHomeGroup = endpoints.MapGroup("/api/admin/homepage")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/homepage")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readHomeGroup.MapGet(string.Empty, async (
            IHomePageService homePageService,
            CancellationToken cancellationToken) =>
        {
            var result = await homePageService.GetAdminHomePageAsync(cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPut(string.Empty, async (
            UpdateHomePageRequest request,
            IHomePageService homePageService,
            CancellationToken cancellationToken) =>
        {
            var result = await homePageService.UpdateHomePageAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        var readDesignGroup = endpoints.MapGroup("/api/admin/design")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var designGroup = endpoints.MapGroup("/api/admin/design")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readDesignGroup.MapGet(string.Empty, async (
            IHomePageService homePageService,
            CancellationToken cancellationToken) =>
        {
            var result = await homePageService.GetAdminStyleAsync(cancellationToken);
            return ToHttpResult(result);
        });

        designGroup.MapPut(string.Empty, async (
            HomePageStyleDto request,
            IHomePageService homePageService,
            CancellationToken cancellationToken) =>
        {
            var result = await homePageService.UpdateAdminStyleAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(HomePageResult<T> result)
    {
        if (result.Succeeded)
        {
            return Results.Json(result.Value, statusCode: result.StatusCode);
        }

        return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
    }
}
