using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupPackagesEndpoints
{
    public static IEndpointRouteBuilder MapSetupPackagesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var packagesReadGroup = endpoints
            .MapGroup("/api/admin/setup/packages")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var packagesWriteGroup = endpoints
            .MapGroup("/api/admin/setup/packages")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        var addOnsWriteGroup = endpoints
            .MapGroup("/api/admin/setup/addons")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        packagesReadGroup.MapGet(string.Empty, async (
            ISetupPackagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetOverviewAsync(cancellationToken);
            return ToHttpResult(result);
        });

        packagesWriteGroup.MapPost(string.Empty, async (
            SaveSetupPackageRequest request,
            ISetupPackagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreatePackageAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        packagesWriteGroup.MapPut("/{packageId:guid}", async (
            Guid packageId,
            SaveSetupPackageRequest request,
            ISetupPackagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdatePackageAsync(packageId, request, cancellationToken);
            return ToHttpResult(result);
        });

        packagesWriteGroup.MapDelete("/{packageId:guid}", async (
            Guid packageId,
            ISetupPackagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeletePackageAsync(packageId, cancellationToken);
            return ToHttpResult(result);
        });

        packagesWriteGroup.MapPut("/payment-rules", async (
            UpdateSetupPaymentRulesRequest request,
            ISetupPackagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdatePaymentRulesAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        addOnsWriteGroup.MapPost(string.Empty, async (
            SaveSetupAddOnRequest request,
            ISetupPackagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateAddOnAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        addOnsWriteGroup.MapPut("/{addOnId:guid}", async (
            Guid addOnId,
            SaveSetupAddOnRequest request,
            ISetupPackagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateAddOnAsync(addOnId, request, cancellationToken);
            return ToHttpResult(result);
        });

        addOnsWriteGroup.MapDelete("/{addOnId:guid}", async (
            Guid addOnId,
            ISetupPackagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeleteAddOnAsync(addOnId, cancellationToken);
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
