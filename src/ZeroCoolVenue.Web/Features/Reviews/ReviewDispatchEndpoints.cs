using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Reviews;

namespace ZeroCoolVenue.Web.Features.Reviews;

public static class ReviewDispatchEndpoints
{
    public static IEndpointRouteBuilder MapReviewDispatchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var publicGroup = endpoints
            .MapGroup("/api/reviews")
            .AllowAnonymous();

        publicGroup.MapGet("/opt-out/{token}", async (
            string token,
            HttpContext httpContext,
            IReviewDispatchService dispatchService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store, private";
            var result = await dispatchService.OptOutByTokenAsync(token, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review opt-out failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        })
        .RequireRateLimiting(ReviewRateLimitPolicies.PublicRead);

        publicGroup.MapPost("/opt-out/{token}", async (
            string token,
            HttpContext httpContext,
            IReviewDispatchService dispatchService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store, private";
            var result = await dispatchService.OptOutByTokenAsync(token, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review opt-out failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        })
        .RequireRateLimiting(ReviewRateLimitPolicies.PublicSubmit);

        var adminReadGroup = endpoints
            .MapGroup("/api/admin/reviews")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        adminReadGroup.MapGet("/bookings/{reservationId:guid}/status", async (
            Guid reservationId,
            IReviewDispatchService dispatchService,
            CancellationToken cancellationToken) =>
        {
            var result = await dispatchService.GetBookingReviewStatusesAsync([reservationId], cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Booking review status lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            if (result.Value is not null && result.Value.TryGetValue(reservationId, out var status))
            {
                return Results.Ok(status);
            }

            return Results.NotFound();
        });

        var adminWriteGroup = endpoints
            .MapGroup("/api/admin/reviews")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        adminWriteGroup.MapPost("/bookings/{reservationId:guid}/send", async (
            Guid reservationId,
            IReviewDispatchService dispatchService,
            CancellationToken cancellationToken) =>
        {
            var result = await dispatchService.ManualSendOrResendAsync(reservationId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Manual review send failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        return endpoints;
    }
}
