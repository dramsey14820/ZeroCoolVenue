using ZeroCoolVenue.Shared.UI.Features.Reviews;

namespace ZeroCoolVenue.Web.Features.Reviews;

public static class ReviewSubmissionEndpoints
{
    public static IEndpointRouteBuilder MapReviewSubmissionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup("/api/reviews")
            .AllowAnonymous();

        group.MapGet("/submit/{token}", async (
            string token,
            HttpContext httpContext,
            IReviewSubmissionService submissionService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store, private";
            var result = await submissionService.GetFormByTokenAsync(token, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review link lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        })
        .RequireRateLimiting(ReviewRateLimitPolicies.PublicRead);

        group.MapPost("/submit/{token}", async (
            string token,
            SubmitPublicReviewRequest request,
            HttpContext httpContext,
            IReviewSubmissionService submissionService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store, private";
            var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
            var result = await submissionService.SubmitByTokenAsync(token, request, remoteIp, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review submission failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Json(result.Value, statusCode: result.StatusCode);
        })
        .RequireRateLimiting(ReviewRateLimitPolicies.PublicSubmit);

        return endpoints;
    }
}
