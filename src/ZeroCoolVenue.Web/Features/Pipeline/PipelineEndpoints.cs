using System.Globalization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;

namespace ZeroCoolVenue.Web.Features.Pipeline;

public static class PipelineEndpoints
{
    public static IEndpointRouteBuilder MapPipelineEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/availability", async (
            string? date,
            IPipelineService pipelineService,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            DateOnly targetDate;
            if (string.IsNullOrWhiteSpace(date))
            {
                targetDate = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime.AddDays(30));
            }
            else if (!DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out targetDate))
            {
                return Results.Problem(
                    detail: "Query parameter 'date' must be formatted as YYYY-MM-DD.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var result = await pipelineService.CheckDateAvailabilityAsync(targetDate, cancellationToken);
            return ToHttpResult(result);
        })
        .AllowAnonymous();

        endpoints.MapGet("/api/availability/month", async (
            int? year,
            int? month,
            IPipelineService pipelineService,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            var targetYear = year ?? utcNow.Year;
            var targetMonth = month ?? utcNow.Month;

            var result = await pipelineService.GetMonthAvailabilityAsync(targetYear, targetMonth, cancellationToken);
            return ToHttpResult(result);
        })
        .AllowAnonymous();

        endpoints.MapPost("/api/inquiries", async (
            SubmitInquiryRequest request,
            IPipelineService pipelineService,
            CancellationToken cancellationToken) =>
        {
            var result = await pipelineService.SubmitInquiryAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/pipeline/leads/{result.Value!.LeadId}", result.Value);
        })
        .AllowAnonymous();

        var readAdminGroup = endpoints.MapGroup("/api/admin/pipeline")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/pipeline")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readAdminGroup.MapGet("/leads", async (
            string? status,
            IPipelineService pipelineService,
            CancellationToken cancellationToken) =>
        {
            var result = await pipelineService.GetLeadsAsync(status, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPut("/leads/{id:guid}/status", async (
            Guid id,
            UpdateLeadStatusRequest request,
            IPipelineService pipelineService,
            CancellationToken cancellationToken) =>
        {
            var result = await pipelineService.UpdateLeadStatusAsync(id, request, cancellationToken);
            return ToHttpResult(result);
        });

        readAdminGroup.MapGet("/reservations", async (
            string? status,
            IPipelineService pipelineService,
            CancellationToken cancellationToken) =>
        {
            var result = await pipelineService.GetReservationsAsync(status, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/reservations", async (
            CreateReservationRequest request,
            IPipelineService pipelineService,
            CancellationToken cancellationToken) =>
        {
            var result = await pipelineService.CreateReservationAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/pipeline/reservations/{result.Value!.Id}", result.Value);
        });

        adminGroup.MapPut("/reservations/{id:guid}/status", async (
            Guid id,
            UpdateReservationStatusRequest request,
            IPipelineService pipelineService,
            CancellationToken cancellationToken) =>
        {
            var result = await pipelineService.UpdateReservationStatusAsync(id, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPut("/reservations/{id:guid}/reschedule", async (
            Guid id,
            RescheduleReservationRequest request,
            IPipelineService pipelineService,
            CancellationToken cancellationToken) =>
        {
            var result = await pipelineService.RescheduleReservationAsync(id, request, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(PipelineResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
