using ZeroCoolVenue.Shared.UI.Features.Reviews;

namespace ZeroCoolVenue.Web.Features.Reviews;

public static class PublicReviewsEndpoints
{
    public static IEndpointRouteBuilder MapPublicReviewsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/storefront/reviews", async (
            int? page,
            int? pageSize,
            IPublicReviewsService publicReviewsService,
            CancellationToken cancellationToken) =>
        {
            var result = await publicReviewsService.GetPublicReviewsAsync(
                page ?? 1,
                pageSize ?? 6,
                cancellationToken);

            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Public reviews lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        })
        .AllowAnonymous();

        return endpoints;
    }
}
