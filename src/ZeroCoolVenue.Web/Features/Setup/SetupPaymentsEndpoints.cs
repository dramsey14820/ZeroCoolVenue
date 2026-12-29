using System.Text;
using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupPaymentsEndpoints
{
    public static IEndpointRouteBuilder MapSetupPaymentsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/setup/payments")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/setup/payments")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            ISetupPaymentsService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetStatusAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/connect", async (
            StartStripeConnectRequest? request,
            ISetupPaymentsService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.StartOrContinueConnectAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/refresh", async (
            bool? fromCallback,
            ISetupPaymentsService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SyncStatusAsync(fromCallback ?? false, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/disconnect", async (
            DisconnectStripeRequest? request,
            ISetupPaymentsService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DisconnectAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        endpoints.MapPost("/api/payments/webhooks/stripe-connect", async (
            HttpRequest httpRequest,
            ISetupPaymentsService service,
            CancellationToken cancellationToken) =>
        {
            string payload;
            using (var reader = new StreamReader(httpRequest.Body, Encoding.UTF8))
            {
                payload = await reader.ReadToEndAsync(cancellationToken);
            }

            var signatureHeader = httpRequest.Headers["Stripe-Signature"].ToString();
            var result = await service.ProcessConnectWebhookAsync(payload, signatureHeader, cancellationToken);
            return ToHttpResult(result);
        }).AllowAnonymous();

        return endpoints;
    }

    private static IResult ToHttpResult<T>(SetupResult<T> result) =>
        result.Succeeded
            ? Results.Json(result.Value, statusCode: result.StatusCode)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
