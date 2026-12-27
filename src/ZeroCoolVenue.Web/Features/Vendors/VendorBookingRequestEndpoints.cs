using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VendorBookingRequestEndpoints
{
    public static IEndpointRouteBuilder MapVendorBookingRequestEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost("/api/vendor/bookings/{legId:guid}/respond", async (
            Guid legId,
            VendorLegDecisionRequest request,
            IVendorBookingRequestService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.RespondToLegAsVendorAsync(legId, request, cancellationToken);
            return ToHttpResult(result);
        }).RequireAuthorization(AppPolicies.RequireVendor);

        var tokenGroup = endpoints.MapGroup("/api/vendors/respond").AllowAnonymous();

        tokenGroup.MapGet("/preview", async (
            string? token,
            IVendorBookingRequestService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.PreviewLegResponseTokenAsync(token ?? string.Empty, cancellationToken);
            return ToHttpResult(result);
        });

        tokenGroup.MapPost("/", async (
            VendorLegTokenDecisionRequest request,
            IVendorBookingRequestService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.RespondToLegByTokenAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        endpoints.MapPost("/api/portal/legs/{legId:guid}/cancel", async (
            Guid legId,
            CustomerCancelLegRequest request,
            IVendorBookingRequestService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CancelLegAsCustomerAsync(legId, request, cancellationToken);
            return ToHttpResult(result);
        }).RequireAuthorization(AppPolicies.RequireVenueCustomer);

        var adminGroup = endpoints.MapGroup("/api/admin/legs")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        adminGroup.MapPost("/{failedLegId:guid}/substitute", async (
            Guid failedLegId,
            CreateSubstituteLegRequest request,
            IVendorBookingRequestService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateSubstituteLegAsAdminAsync(failedLegId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/reservations/{result.Value!.ReservationId}/legs", result.Value);
        });

        adminGroup.MapPost("/expire-overdue", async (
            IVendorBookingRequestService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ExpireOverdueLegsForCurrentTenantAsync(cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
