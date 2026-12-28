using System.Globalization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VendorCatalogEndpoints
{
    public static IEndpointRouteBuilder MapVendorCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/vendors/catalog", async (
            string? eventDate,
            IVendorCatalogService service,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(eventDate))
            {
                var result = await service.GetPublicCatalogAsync(cancellationToken);
                return ToHttpResult(result);
            }

            if (!DateOnly.TryParseExact(eventDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
            {
                return Results.Problem(
                    detail: "eventDate must be in yyyy-MM-dd format.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var dateResult = await service.GetPublicCatalogForDateAsync(parsedDate, cancellationToken);
            return ToHttpResult(dateResult);
        }).AllowAnonymous();

        endpoints.MapGet("/api/portal/reservations/{reservationId:guid}/legs", async (
            Guid reservationId,
            IVendorCatalogService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetCustomerReservationLegsAsync(reservationId, cancellationToken);
            return ToHttpResult(result);
        }).RequireAuthorization(AppPolicies.RequireVenueCustomer);

        endpoints.MapGet("/api/admin/reservations/{reservationId:guid}/legs", async (
            Guid reservationId,
            IVendorCatalogService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAdminReservationLegsAsync(reservationId, cancellationToken);
            return ToHttpResult(result);
        }).RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        endpoints.MapGet("/api/vendor/bookings", async (
            IVendorCatalogService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetMyVendorBookingLegsAsync(cancellationToken);
            return ToHttpResult(result);
        }).RequireAuthorization(AppPolicies.RequireVendor);

        return endpoints;
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
