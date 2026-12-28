using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VendorConnectionEndpoints
{
    public static IEndpointRouteBuilder MapVendorConnectionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var publicTokenGroup = endpoints.MapGroup("/api/marketplace/connections").AllowAnonymous();

        publicTokenGroup.MapGet("/preview", async (
            string? token,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.PreviewConnectionTokenAsync(token ?? string.Empty, cancellationToken);
            return ToHttpResult(result);
        });

        publicTokenGroup.MapPost("/respond", async (
            RespondToConnectionTokenRequest request,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.RespondByTokenAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        var vendorGroup = endpoints.MapGroup("/api/marketplace/connections")
            .RequireAuthorization(AppPolicies.RequireVendorAccount);

        vendorGroup.MapGet("/", async (
            string? status,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.GetMyVendorConnectionsAsync(status, cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapPost("/apply", async (
            ApplyToVenuesRequest request,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.ApplyToVenuesAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created("/api/marketplace/connections", result.Value);
        });

        vendorGroup.MapPost("/{connectionRequestId:guid}/respond", async (
            Guid connectionRequestId,
            RespondToConnectionRequest request,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.RespondAsVendorAsync(connectionRequestId, request, cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapDelete("/{connectionRequestId:guid}", async (
            Guid connectionRequestId,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.CancelConnectionRequestAsync(connectionRequestId, cancellationToken);
            return result.Succeeded
                ? Results.NoContent()
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        var adminGroup = endpoints.MapGroup("/api/admin/vendors")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        adminGroup.MapPost("/marketplace/{vendorAccountId:guid}/invite", async (
            Guid vendorAccountId,
            InviteMarketplaceVendorRequest? request,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.InviteMarketplaceVendorAsync(
                vendorAccountId,
                request ?? new InviteMarketplaceVendorRequest(),
                cancellationToken);

            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/vendors/connections/{result.Value!.Request.Id}", result.Value);
        });

        adminGroup.MapGet("/connections", async (
            string? status,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.GetVenueConnectionsAsync(status, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/connections/{connectionRequestId:guid}/respond", async (
            Guid connectionRequestId,
            RespondToConnectionRequest request,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.RespondAsVenueAdminAsync(connectionRequestId, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapDelete("/connections/{connectionRequestId:guid}", async (
            Guid connectionRequestId,
            IVendorConnectionService connectionService,
            CancellationToken cancellationToken) =>
        {
            var result = await connectionService.CancelConnectionRequestAsync(connectionRequestId, cancellationToken);
            return result.Succeeded
                ? Results.NoContent()
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
