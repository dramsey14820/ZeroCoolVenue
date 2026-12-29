using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupVendorsEndpoints
{
    public static IEndpointRouteBuilder MapSetupVendorsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/setup/vendors")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/setup/vendors")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            ISetupVendorsService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetOverviewAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/invite", async (
            InviteVendorRequest request,
            ISetupVendorsService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.InviteVendorFromSetupAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/{venueVendorId:guid}/approve", async (
            Guid venueVendorId,
            bool? visibleOnStorefront,
            ISetupVendorsService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ApproveVendorFromSetupAsync(
                venueVendorId,
                visibleOnStorefront ?? true,
                cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/attest-none", async (
            AttestNoOutsideVendorsRequest? request,
            ISetupVendorsService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AttestNoOutsideVendorsAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapDelete("/attest-none", async (
            ISetupVendorsService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ClearNoOutsideVendorsAttestationAsync(cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(SetupResult<T> result) =>
        result.Succeeded
            ? Results.Json(result.Value, statusCode: result.StatusCode)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
