using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Calendar;

namespace ZeroCoolVenue.Web.Features.Calendar;

public static class CalendarEndpoints
{
    public static IEndpointRouteBuilder MapCalendarEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints.MapGroup("/api/admin/calendar")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints.MapGroup("/api/admin/calendar")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet("/config", async (
            ICalendarSyncService calendarSyncService,
            CancellationToken cancellationToken) =>
        {
            var result = await calendarSyncService.GetConfigAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/config", async (
            UpdateCalendarConfigRequest request,
            ICalendarSyncService calendarSyncService,
            CancellationToken cancellationToken) =>
        {
            var result = await calendarSyncService.UpdateConfigAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/test", async (
            ICalendarSyncService calendarSyncService,
            CancellationToken cancellationToken) =>
        {
            var result = await calendarSyncService.TestConnectionAsync(cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(CalendarResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
