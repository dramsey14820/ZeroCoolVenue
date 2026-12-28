using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupChecklistEndpoints
{
    public static IEndpointRouteBuilder MapSetupChecklistEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/setup")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/setup")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet("/checklist", async (
            ISetupChecklistService checklistService,
            CancellationToken cancellationToken) =>
        {
            var result = await checklistService.GetChecklistAsync(cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapGet("/resume", async (
            ISetupChecklistService checklistService,
            CancellationToken cancellationToken) =>
        {
            var result = await checklistService.GetResumeInfoAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/steps/{stepKey}/skip", async (
            string stepKey,
            SkipSetupStepRequest? request,
            ISetupChecklistService checklistService,
            CancellationToken cancellationToken) =>
        {
            var result = await checklistService.SkipRecommendedStepAsync(stepKey, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapDelete("/steps/{stepKey}/skip", async (
            string stepKey,
            ISetupChecklistService checklistService,
            CancellationToken cancellationToken) =>
        {
            var result = await checklistService.UnskipStepAsync(stepKey, cancellationToken);
            return ToHttpResult(result);
        });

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
}
