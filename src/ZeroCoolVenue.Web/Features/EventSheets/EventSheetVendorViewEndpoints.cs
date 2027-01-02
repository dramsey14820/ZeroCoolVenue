using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public static class EventSheetVendorViewEndpoints
{
    public static IEndpointRouteBuilder MapEventSheetVendorViewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/vendor/events/{reservationId:guid}/event-sheet")
            .RequireAuthorization(AppPolicies.RequireVendor);

        group.MapGet(string.Empty, async (
            Guid reservationId,
            IEventSheetVendorViewService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetVendorSheetAsync(reservationId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPut("/entries/{vendorEntryId:guid}", async (
            Guid reservationId,
            Guid vendorEntryId,
            VendorUpdateOwnEntryRequest request,
            IEventSheetVendorViewService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateOwnVendorEntryAsync(reservationId, vendorEntryId, request, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        return endpoints;
    }
}
