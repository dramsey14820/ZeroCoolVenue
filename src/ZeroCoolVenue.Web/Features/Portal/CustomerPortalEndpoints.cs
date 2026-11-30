using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Portal;

namespace ZeroCoolVenue.Web.Features.Portal;

public static class CustomerPortalEndpoints
{
    public static IEndpointRouteBuilder MapCustomerPortalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var portalGroup = endpoints.MapGroup("/api/portal")
            .RequireAuthorization(AppPolicies.RequireVenueCustomer);

        portalGroup.MapGet("/overview", async (
            ICustomerPortalService portalService,
            CancellationToken cancellationToken) =>
        {
            var result = await portalService.GetOverviewAsync(cancellationToken);
            return ToHttpResult(result);
        });

        portalGroup.MapPut("/requests/{id:guid}", async (
            Guid id,
            UpdateCustomerRequestInput request,
            ICustomerPortalService portalService,
            CancellationToken cancellationToken) =>
        {
            var result = await portalService.UpdateRequestAsync(id, request, cancellationToken);
            return ToHttpResult(result);
        });

        portalGroup.MapPost("/tours/{id:guid}/cancel", async (
            Guid id,
            ICustomerPortalService portalService,
            CancellationToken cancellationToken) =>
        {
            var result = await portalService.CancelTourAsync(id, cancellationToken);
            return ToHttpResult(result);
        });

        portalGroup.MapPut("/reservations/{id:guid}/options", async (
            Guid id,
            UpdateReservationOptionsRequest request,
            ICustomerPortalService portalService,
            CancellationToken cancellationToken) =>
        {
            var result = await portalService.UpdateReservationOptionsAsync(id, request, cancellationToken);
            return ToHttpResult(result);
        });

        portalGroup.MapPost("/reservations/{id:guid}/pay", async (
            Guid id,
            CustomerInitiatePaymentRequest request,
            ICustomerPortalService portalService,
            CancellationToken cancellationToken) =>
        {
            var result = await portalService.InitiateReservationPaymentAsync(id, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created("/api/portal/overview", result.Value);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(PortalResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
