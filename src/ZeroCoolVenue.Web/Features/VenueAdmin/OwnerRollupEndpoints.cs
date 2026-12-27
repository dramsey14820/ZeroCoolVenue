using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Web.Features.VenueAdmin;

public static class OwnerRollupEndpoints
{
    public static IEndpointRouteBuilder MapOwnerRollupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/admin/reports")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        group.MapGet("/venue-summary", async (
            DateOnly? from,
            DateOnly? to,
            IOwnerRollupService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetCurrentVenueSummaryAsync(from, to, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/owner-rollup", async (
            DateOnly? from,
            DateOnly? to,
            IOwnerRollupService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetOwnerRollupAsync(from, to, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        return endpoints;
    }
}
