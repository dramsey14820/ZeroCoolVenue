using System.Globalization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VendorAvailabilityEndpoints
{
    public static IEndpointRouteBuilder MapVendorAvailabilityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var vendorGroup = endpoints.MapGroup("/api/marketplace/me/availability")
            .RequireAuthorization(AppPolicies.RequireVendorAccount);

        vendorGroup.MapGet("/", async (
            IVendorAvailabilityService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetMyScheduleAsync(cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapPut("/weekly", async (
            UpdateVendorWeeklyAvailabilityRequest request,
            IVendorAvailabilityService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateMyWeeklyScheduleAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapPut("/overrides", async (
            UpsertVendorAvailabilityOverrideRequest request,
            IVendorAvailabilityService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpsertMyOverrideAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return result.StatusCode == StatusCodes.Status201Created
                ? Results.Created($"/api/marketplace/me/availability/overrides/{result.Value!.Date:yyyy-MM-dd}", result.Value)
                : Results.Ok(result.Value);
        });

        vendorGroup.MapDelete("/overrides/{date}", async (
            string date,
            IVendorAvailabilityService service,
            CancellationToken cancellationToken) =>
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
            {
                return Results.Problem(
                    detail: "Date must be in yyyy-MM-dd format.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var result = await service.DeleteMyOverrideAsync(parsedDate, cancellationToken);
            return result.Succeeded
                ? Results.NoContent()
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        vendorGroup.MapGet("/calendar", async (
            int year,
            int month,
            IVendorAvailabilityService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetMyCalendarMonthAsync(year, month, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
