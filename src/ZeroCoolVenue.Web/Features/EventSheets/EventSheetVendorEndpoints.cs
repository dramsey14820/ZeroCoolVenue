using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public static class EventSheetVendorEndpoints
{
    public static IEndpointRouteBuilder MapEventSheetVendorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/admin/bookings/{reservationId:guid}/event-sheet/vendors")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        group.MapPost(string.Empty, async (
            Guid reservationId,
            CreateManualVendorEntryRequest request,
            IEventSheetVendorService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateManualVendorEntryAsync(reservationId, request, cancellationToken);
            return ToHttpResult(result);
        });

        group.MapPut("/{vendorEntryId:guid}", async (
            Guid reservationId,
            Guid vendorEntryId,
            UpdateVendorEntryRequest request,
            IEventSheetVendorService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateVendorEntryAsync(reservationId, vendorEntryId, request, cancellationToken);
            return ToHttpResult(result);
        });

        group.MapDelete("/{vendorEntryId:guid}", async (
            Guid reservationId,
            Guid vendorEntryId,
            IEventSheetVendorService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeleteManualVendorEntryAsync(reservationId, vendorEntryId, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(EventSheetResult<T> result)
    {
        if (!result.Succeeded)
        {
            return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        }

        return result.StatusCode == StatusCodes.Status201Created
            ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
            : Results.Ok(result.Value);
    }

    private static IResult ToHttpResult(EventSheetResult result) =>
        result.Succeeded
            ? Results.NoContent()
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
