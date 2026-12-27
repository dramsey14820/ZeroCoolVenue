using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;

namespace ZeroCoolVenue.Web.Features.Notifications;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readAdmin = endpoints.MapGroup("/api/admin/notifications")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var admin = endpoints.MapGroup("/api/admin/notifications")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readAdmin.MapGet("/config", async (
            INotificationService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetConfigAsync(cancellationToken);
            return ToHttpResult(result);
        });

        admin.MapPut("/config", async (
            UpdateNotificationConfigRequest request,
            INotificationService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateConfigAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        admin.MapPost("/test", async (
            SendTestNotificationRequest request,
            INotificationService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SendTestNotificationAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        readAdmin.MapGet("/logs", async (
            int? take,
            INotificationService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetRecentLogsAsync(take ?? 25, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(NotificationResult<T> result)
    {
        if (result.Succeeded)
        {
            return Results.Json(result.Value, statusCode: result.StatusCode);
        }

        return Results.Problem(
            detail: result.ErrorMessage ?? "Notification request failed.",
            statusCode: result.StatusCode);
    }
}
