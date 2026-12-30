using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public static class EventSheetTemplateEndpoints
{
    public static IEndpointRouteBuilder MapEventSheetTemplateEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints.MapGroup("/api/admin/event-templates")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints.MapGroup("/api/admin/event-templates")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            IEventSheetTemplateService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetTemplatesAsync(cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapGet("/{templateId:guid}", async (
            Guid templateId,
            IEventSheetTemplateService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetTemplateAsync(templateId, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost(string.Empty, async (
            UpsertEventSheetTemplateRequest request,
            IEventSheetTemplateService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateVenueTemplateAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/{templateId:guid}", async (
            Guid templateId,
            UpsertEventSheetTemplateRequest request,
            IEventSheetTemplateService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateVenueTemplateAsync(templateId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/{templateId:guid}/copy", async (
            Guid templateId,
            CopyEventSheetTemplateRequest? request,
            IEventSheetTemplateService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CopyTemplateToVenueAsync(templateId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapDelete("/{templateId:guid}", async (
            Guid templateId,
            IEventSheetTemplateService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeleteVenueTemplateAsync(templateId, cancellationToken);
            return ToHttpResult(result);
        });

        endpoints.MapPost(
            "/api/admin/bookings/{reservationId:guid}/event-sheet/apply-template",
            async (
                Guid reservationId,
                ApplyEventSheetTemplateRequest request,
                IEventSheetTemplateService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.ApplyTemplateToSheetAsync(reservationId, request, cancellationToken);
                return ToHttpResult(result);
            })
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        return endpoints;
    }

    private static IResult ToHttpResult<T>(EventSheetResult<T> result) =>
        result.Succeeded
            ? Results.Json(result.Value, statusCode: result.StatusCode)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);

    private static IResult ToHttpResult(EventSheetResult result) =>
        result.Succeeded
            ? Results.StatusCode(result.StatusCode)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
