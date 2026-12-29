using System.Text;
using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupOnboardingMetricsEndpoints
{
    public static IEndpointRouteBuilder MapSetupOnboardingMetricsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints
            .MapPost("/api/admin/setup/metrics/activity", async (
                RecordOwnerActivityRequest? request,
                IOnboardingMetricsService metricsService,
                CancellationToken cancellationToken) =>
            {
                var result = await metricsService.RecordOwnerStepActivityAsync(
                    request ?? new RecordOwnerActivityRequest(),
                    cancellationToken);
                return ToHttpResult(result);
            })
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        endpoints
            .MapGet("/api/admin/setup/reminders/preference", async (
                ISetupStallReminderService reminderService,
                CancellationToken cancellationToken) =>
            {
                var result = await reminderService.GetCurrentVenueReminderPreferenceAsync(cancellationToken);
                return ToHttpResult(result);
            })
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        endpoints
            .MapPut("/api/admin/setup/reminders/preference", async (
                UpdateReminderPreferenceRequest request,
                ISetupStallReminderService reminderService,
                CancellationToken cancellationToken) =>
            {
                var result = await reminderService.UpdateCurrentVenueReminderPreferenceAsync(request, cancellationToken);
                return ToHttpResult(result);
            })
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        var metricsGroup = endpoints
            .MapGroup("/api/superadmin/onboarding-metrics")
            .RequireAuthorization(AppPolicies.RequireAdministrator);

        metricsGroup.MapGet("/dashboard", async (
            IOnboardingMetricsService metricsService,
            CancellationToken cancellationToken) =>
        {
            var result = await metricsService.GetDashboardAsync(cancellationToken);
            return ToHttpResult(result);
        });

        metricsGroup.MapGet("/venues/{tenantId:guid}", async (
            Guid tenantId,
            IOnboardingMetricsService metricsService,
            CancellationToken cancellationToken) =>
        {
            var result = await metricsService.GetVenueMetricsAsync(tenantId, cancellationToken);
            return ToHttpResult(result);
        });

        metricsGroup.MapGet("/export.csv", async (
            IOnboardingMetricsService metricsService,
            CancellationToken cancellationToken) =>
        {
            var result = await metricsService.ExportMetricsCsvAsync(cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            var bytes = Encoding.UTF8.GetBytes(result.Value);
            return Results.File(bytes, "text/csv; charset=utf-8", "onboarding-metrics.csv");
        });

        metricsGroup.MapGet("/timer/active", async (
            IOnboardingMetricsService metricsService,
            CancellationToken cancellationToken) =>
        {
            var result = await metricsService.GetActiveAdminTimerAsync(cancellationToken);
            return ToHttpResult(result);
        });

        metricsGroup.MapPost("/timer/start", async (
            StartAdminTimerRequest request,
            IOnboardingMetricsService metricsService,
            CancellationToken cancellationToken) =>
        {
            var result = await metricsService.StartAdminTimerAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        metricsGroup.MapPost("/timer/{entryId:guid}/stop", async (
            Guid entryId,
            StopAdminTimerRequest? request,
            IOnboardingMetricsService metricsService,
            CancellationToken cancellationToken) =>
        {
            var result = await metricsService.StopAdminTimerAsync(entryId, request, cancellationToken);
            return ToHttpResult(result);
        });

        metricsGroup.MapPost("/time-log", async (
            LogAdminTimeRequest request,
            IOnboardingMetricsService metricsService,
            CancellationToken cancellationToken) =>
        {
            var result = await metricsService.LogAdminTimeAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        metricsGroup.MapPost("/review-queue", async (
            RecordReviewQueueTimeRequest request,
            IOnboardingMetricsService metricsService,
            CancellationToken cancellationToken) =>
        {
            var result = await metricsService.RecordReviewQueueTimeAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        var supportGroup = endpoints
            .MapGroup("/api/superadmin/support-touches")
            .RequireAuthorization(AppPolicies.RequireAdministrator);

        supportGroup.MapPost("", async (
            LogSupportTouchRequest request,
            ISupportTouchService supportTouchService,
            CancellationToken cancellationToken) =>
        {
            var result = await supportTouchService.LogSupportTouchAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        supportGroup.MapGet("/venue/{tenantId:guid}", async (
            Guid tenantId,
            ISupportTouchService supportTouchService,
            CancellationToken cancellationToken) =>
        {
            var result = await supportTouchService.GetVenueSupportTouchesAsync(tenantId, cancellationToken);
            return ToHttpResult(result);
        });

        supportGroup.MapPut("/{supportTouchId:guid}/resolved", async (
            Guid supportTouchId,
            ResolveSupportTouchRequest request,
            ISupportTouchService supportTouchService,
            CancellationToken cancellationToken) =>
        {
            var result = await supportTouchService.MarkResolvedAsync(supportTouchId, request.IsResolved, cancellationToken);
            return ToHttpResult(result);
        });

        endpoints
            .MapPost("/api/superadmin/stall-reminders/run", async (
                ISetupStallReminderService reminderService,
                CancellationToken cancellationToken) =>
            {
                var result = await reminderService.RunDueRemindersSweepAsync(cancellationToken);
                return ToHttpResult(result);
            })
            .RequireAuthorization(AppPolicies.RequireAdministrator);

        return endpoints;
    }

    private static IResult ToHttpResult<T>(SetupResult<T> result)
    {
        if (result.Succeeded)
        {
            return Results.Json(result.Value, statusCode: result.StatusCode);
        }

        return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
    }

    public sealed record ResolveSupportTouchRequest(bool IsResolved);
}
