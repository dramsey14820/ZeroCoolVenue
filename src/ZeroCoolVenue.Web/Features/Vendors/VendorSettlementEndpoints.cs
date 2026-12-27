using System.Text;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VendorSettlementEndpoints
{
    public static IEndpointRouteBuilder MapVendorSettlementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost("/api/portal/reservations/{reservationId:guid}/final-count", async (
            Guid reservationId,
            UpdateFinalGuestCountRequest request,
            IVendorSettlementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AdjustFinalGuestCountAsCustomerAsync(reservationId, request, cancellationToken);
            return ToHttpResult(result);
        }).RequireAuthorization(AppPolicies.RequireVenueCustomer);

        var readAdminGroup = endpoints.MapGroup("/api/admin")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        adminGroup.MapPost("/reservations/{reservationId:guid}/final-count", async (
            Guid reservationId,
            UpdateFinalGuestCountRequest request,
            IVendorSettlementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AdjustFinalGuestCountAsAdminAsync(reservationId, request, cancellationToken);
            return ToHttpResult(result);
        });

        readAdminGroup.MapGet("/vendors/settlement", async (
            Guid? reservationId,
            Guid? venueVendorId,
            IVendorSettlementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetSettlementSummaryAsync(reservationId, venueVendorId, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/vendors/settlement/mark-paid", async (
            MarkSettlementPaidRequest request,
            IVendorSettlementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.MarkSettlementPaidAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        readAdminGroup.MapGet("/vendors/settlement/export.csv", async (
            Guid? reservationId,
            Guid? venueVendorId,
            HttpContext httpContext,
            IVendorSettlementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ExportSettlementCsvAsync(reservationId, venueVendorId, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
            httpContext.Response.Headers["Cache-Control"] = "no-store";
            return Results.File(
                Encoding.UTF8.GetBytes(result.Value),
                contentType: "text/csv; charset=utf-8",
                fileDownloadName: "vendor-settlement-ledger.csv");
        });

        readAdminGroup.MapGet("/vendors/roster/event-day", async (
            Guid? reservationId,
            IVendorSettlementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetEventDayRostersAsync(reservationId, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/vendors/settlement/send-final-count-reminders", async (
            IVendorSettlementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SendFinalCountDeadlineRemindersAsync(cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
