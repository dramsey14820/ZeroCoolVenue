using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VendorManagementEndpoints
{
    public static IEndpointRouteBuilder MapVendorManagementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readAdminGroup = endpoints.MapGroup("/api/admin/vendors")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/vendors")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readAdminGroup.MapGet("/", async (
            string? status,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetVenueVendorsAsync(status, cancellationToken);
            return ToHttpResult(result);
        });

        readAdminGroup.MapGet("/{venueVendorId:guid}", async (
            Guid venueVendorId,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetVenueVendorByIdAsync(venueVendorId, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/invite", async (
            InviteVendorRequest request,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.InviteVendorAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/vendors/{result.Value!.VenueVendorId}", result.Value);
        });

        adminGroup.MapPost("/invites/{inviteId:guid}/revoke", async (
            Guid inviteId,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.RevokeInviteAsync(inviteId, cancellationToken);
            return result.Succeeded
                ? Results.Ok()
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        adminGroup.MapPost("/managed", async (
            CreateVenueManagedVendorRequest request,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateVenueManagedVendorAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/vendors/{result.Value!.Id}", result.Value);
        });

        adminGroup.MapPut("/{venueVendorId:guid}", async (
            Guid venueVendorId,
            UpdateVenueVendorAdminRequest request,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateVenueVendorAsAdminAsync(venueVendorId, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPut("/{venueVendorId:guid}/status", async (
            Guid venueVendorId,
            SetVendorApprovalStatusRequest request,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SetVendorApprovalStatusAsync(venueVendorId, request, cancellationToken);
            return ToHttpResult(result);
        });

        var inviteGroup = endpoints.MapGroup("/api/vendors/invites")
            .AllowAnonymous();

        inviteGroup.MapGet("/preview", async (
            string? token,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.PreviewInviteAsync(token ?? string.Empty, cancellationToken);
            return ToHttpResult(result);
        });

        inviteGroup.MapPost("/accept", async (
            AcceptVendorInviteRequest request,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AcceptInviteAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        var vendorGroup = endpoints.MapGroup("/api/vendor")
            .RequireAuthorization(AppPolicies.RequireVendor);

        vendorGroup.MapGet("/profile", async (
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetMyVendorProfileAsync(cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapPut("/profile", async (
            UpdateVendorSelfProfileRequest request,
            IVendorManagementService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateMyVendorProfileAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
