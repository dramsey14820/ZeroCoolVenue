using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupDoneForYouEndpoints
{
    public static IEndpointRouteBuilder MapSetupDoneForYouEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var venueReadGroup = endpoints
            .MapGroup("/api/admin/setup/done-for-you")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var venueWriteGroup = endpoints
            .MapGroup("/api/admin/setup/done-for-you")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        venueReadGroup.MapGet("", async (
            ISetupDoneForYouService dfyService,
            CancellationToken cancellationToken) =>
        {
            var result = await dfyService.GetOverviewAsync(cancellationToken);
            return ToHttpResult(result);
        });

        venueWriteGroup.MapPost("", async (
            CreateDoneForYouRequest request,
            ISetupDoneForYouService dfyService,
            CancellationToken cancellationToken) =>
        {
            var result = await dfyService.CreateRequestAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        venueWriteGroup.MapPost("/{requestId:guid}/withdraw", async (
            Guid requestId,
            ISetupDoneForYouService dfyService,
            CancellationToken cancellationToken) =>
        {
            var result = await dfyService.WithdrawRequestAsync(requestId, cancellationToken);
            return ToHttpResult(result);
        });

        endpoints
            .MapGet("/api/admin/assist/status", async (
                IAdminAssistService assistService,
                CancellationToken cancellationToken) =>
            {
                var result = await assistService.GetCurrentVenueAssistStatusAsync(cancellationToken);
                return ToHttpResult(result);
            })
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var superAdminDfyGroup = endpoints
            .MapGroup("/api/superadmin/done-for-you")
            .RequireAuthorization(AppPolicies.RequireAdministrator);

        superAdminDfyGroup.MapGet("/queue", async (
            IPlatformDoneForYouService platformDfyService,
            CancellationToken cancellationToken) =>
        {
            var result = await platformDfyService.GetQueueAsync(cancellationToken);
            return ToHttpResult(result);
        });

        superAdminDfyGroup.MapPut("/{requestId:guid}", async (
            Guid requestId,
            UpdateDoneForYouRequest request,
            IPlatformDoneForYouService platformDfyService,
            CancellationToken cancellationToken) =>
        {
            var result = await platformDfyService.UpdateRequestAsync(requestId, request, cancellationToken);
            return ToHttpResult(result);
        });

        var superAdminAssistGroup = endpoints
            .MapGroup("/api/superadmin/admin-assist")
            .RequireAuthorization(AppPolicies.RequireAdministrator);

        superAdminAssistGroup.MapGet("/sessions", async (
            IAdminAssistService assistService,
            CancellationToken cancellationToken) =>
        {
            var result = await assistService.GetActiveAdminSessionsAsync(cancellationToken);
            return ToHttpResult(result);
        });

        superAdminAssistGroup.MapPost("/{tenantId:guid}/start", async (
            Guid tenantId,
            StartAdminAssistRequest? request,
            IAdminAssistService assistService,
            CancellationToken cancellationToken) =>
        {
            var result = await assistService.StartAssistSessionAsync(tenantId, request, cancellationToken);
            return ToHttpResult(result);
        });

        superAdminAssistGroup.MapPost("/{tenantId:guid}/end", async (
            Guid tenantId,
            EndAdminAssistRequest? request,
            IAdminAssistService assistService,
            CancellationToken cancellationToken) =>
        {
            var result = await assistService.EndAssistSessionAsync(tenantId, request, cancellationToken);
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
