using System.Globalization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Tours;

namespace ZeroCoolVenue.Web.Features.Tours;

public static class TourEndpoints
{
    public static IEndpointRouteBuilder MapTourEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var publicGroup = endpoints.MapGroup("/api/tours").AllowAnonymous();

        publicGroup.MapGet("/slots", async (
            string? date,
            ITourBookingService tourBookingService,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            DateOnly targetDate;
            if (string.IsNullOrWhiteSpace(date))
            {
                targetDate = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime.AddDays(3));
            }
            else if (!DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out targetDate))
            {
                return Results.Problem(
                    detail: "Query parameter 'date' must be formatted as YYYY-MM-DD.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var result = await tourBookingService.GetAvailableSlotsAsync(targetDate, cancellationToken);
            return ToHttpResult(result);
        });

        publicGroup.MapPost("/book", async (
            BookTourRequest request,
            ITourBookingService tourBookingService,
            CancellationToken cancellationToken) =>
        {
            var result = await tourBookingService.BookTourAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/tours/{result.Value!.BookingId}", result.Value);
        });

        publicGroup.MapPost("/register-and-book", async (
            RegisterAndBookTourRequest request,
            ITourBookingService tourBookingService,
            CancellationToken cancellationToken) =>
        {
            var result = await tourBookingService.RegisterAndBookTourAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/tours/{result.Value!.BookingId}", result.Value);
        });

        var readAdminGroup = endpoints.MapGroup("/api/admin/tours")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/tours")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readAdminGroup.MapGet("/", async (
            string? status,
            ITourBookingService tourBookingService,
            CancellationToken cancellationToken) =>
        {
            var result = await tourBookingService.GetAdminToursAsync(status, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/{id:guid}/cancel", async (
            Guid id,
            ITourBookingService tourBookingService,
            CancellationToken cancellationToken) =>
        {
            var result = await tourBookingService.CancelTourAsync(id, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(TourResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
