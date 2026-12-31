using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public static class EventSheetConflictEndpoints
{
    public static IEndpointRouteBuilder MapEventSheetConflictEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints.MapGroup("/api/admin/bookings/{reservationId:guid}/event-sheet/warnings")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints.MapGroup("/api/admin/bookings/{reservationId:guid}/event-sheet/warnings")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            Guid reservationId,
            IEventSheetConflictService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetWarningsAsync(reservationId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        writeGroup.MapPost("/acknowledge", async (
            Guid reservationId,
            AcknowledgeWarningRequest request,
            IEventSheetConflictService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AcknowledgeWarningAsync(reservationId, request, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        return endpoints;
    }
}
