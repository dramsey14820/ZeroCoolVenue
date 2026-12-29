using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupDesignEndpoints
{
    public static IEndpointRouteBuilder MapSetupDesignEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/setup/design")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/setup/design")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            ISetupDesignService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetDesignOverviewAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/confirm-blank", async (
            ConfirmBlankDesignRequest? request,
            ISetupDesignService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ConfirmBlankStartAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/apply-preset", async (
            ApplySetupPresetRequest request,
            ISetupDesignService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ApplyPresetAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/brand-style", async (
            UpdateSetupBrandStyleRequest request,
            ISetupDesignService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SaveQuickBrandStyleAsync(request, cancellationToken);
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
