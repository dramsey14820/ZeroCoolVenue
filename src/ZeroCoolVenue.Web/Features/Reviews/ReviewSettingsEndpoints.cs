using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Reviews;

namespace ZeroCoolVenue.Web.Features.Reviews;

public static class ReviewSettingsEndpoints
{
    public static IEndpointRouteBuilder MapReviewSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/reviews")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/reviews")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet("/settings", async (
            IReviewSettingsService reviewSettingsService,
            CancellationToken cancellationToken) =>
        {
            var result = await reviewSettingsService.GetSettingsAsync(cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review settings lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        writeGroup.MapPut("/settings", async (
            UpdateVenueReviewSettingsRequest request,
            IReviewSettingsService reviewSettingsService,
            CancellationToken cancellationToken) =>
        {
            var result = await reviewSettingsService.UpdateSettingsAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review settings update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        return endpoints;
    }
}
