using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupGoLiveEndpoints
{
    public static IEndpointRouteBuilder MapSetupGoLiveEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var venueReadGroup = endpoints
            .MapGroup("/api/admin/setup/go-live")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var venueWriteGroup = endpoints
            .MapGroup("/api/admin/setup/go-live")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        venueReadGroup.MapGet("", async (
            ISetupGoLiveService goLiveService,
            CancellationToken cancellationToken) =>
        {
            var result = await goLiveService.GetOverviewAsync(cancellationToken);
            return ToHttpResult(result);
        });

        venueWriteGroup.MapPost("/request", async (
            RequestGoLiveRequest? request,
            ISetupGoLiveService goLiveService,
            CancellationToken cancellationToken) =>
        {
            var result = await goLiveService.RequestGoLiveAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        var superAdminGroup = endpoints
            .MapGroup("/api/superadmin/go-live")
            .RequireAuthorization(AppPolicies.RequireAdministrator);

        superAdminGroup.MapGet("/queue", async (
            IPlatformGoLiveReviewService reviewService,
            CancellationToken cancellationToken) =>
        {
            var result = await reviewService.GetReviewQueueAsync(cancellationToken);
            return ToHttpResult(result);
        });

        superAdminGroup.MapPost("/reviews/{reviewId:guid}/approve", async (
            Guid reviewId,
            DecideGoLiveReviewRequest? request,
            IPlatformGoLiveReviewService reviewService,
            CancellationToken cancellationToken) =>
        {
            var result = await reviewService.ApproveReviewAsync(reviewId, request, cancellationToken);
            return ToHttpResult(result);
        });

        superAdminGroup.MapPost("/reviews/{reviewId:guid}/request-changes", async (
            Guid reviewId,
            DecideGoLiveReviewRequest request,
            IPlatformGoLiveReviewService reviewService,
            CancellationToken cancellationToken) =>
        {
            var result = await reviewService.RequestChangesAsync(reviewId, request, cancellationToken);
            return ToHttpResult(result);
        });

        superAdminGroup.MapPut("/tenants/{tenantId:guid}/gate-mode", async (
            Guid tenantId,
            UpdateVenueGoLiveGateModeRequest request,
            IPlatformGoLiveReviewService reviewService,
            CancellationToken cancellationToken) =>
        {
            var result = await reviewService.UpdateTenantGateModeOverrideAsync(tenantId, request, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(SetupResult<T> result)
    {
        if (result.Succeeded)
        {
            return Results.Json(result.Value, statusCode: result.StatusCode);
        }

        return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
    }
}
