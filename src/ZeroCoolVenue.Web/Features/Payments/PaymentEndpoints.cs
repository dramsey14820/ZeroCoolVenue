using System.Text;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Payments;

namespace ZeroCoolVenue.Web.Features.Payments;

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var publicGroup = endpoints.MapGroup("/api/payments").AllowAnonymous();

        publicGroup.MapGet("/policy", async (
            IPaymentService paymentService,
            CancellationToken cancellationToken) =>
        {
            var result = await paymentService.GetPublicPolicyAsync(cancellationToken);
            return ToHttpResult(result);
        });

        var authenticatedPaymentGroup = endpoints.MapGroup("/api/payments")
            .RequireAuthorization(AppPolicies.RequireTenantAccess);

        authenticatedPaymentGroup.MapPost("/checkout", async (
            CreateCheckoutRequest request,
            IPaymentService paymentService,
            CancellationToken cancellationToken) =>
        {
            var result = await paymentService.CreateCheckoutSessionAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/payments/history", result.Value);
        });

        publicGroup.MapPost("/webhooks/stripe", async (
            HttpRequest httpRequest,
            IPaymentService paymentService,
            CancellationToken cancellationToken) =>
        {
            string payload;
            using (var reader = new StreamReader(httpRequest.Body, Encoding.UTF8))
            {
                payload = await reader.ReadToEndAsync(cancellationToken);
            }

            var signatureHeader = httpRequest.Headers["Stripe-Signature"].ToString();
            var result = await paymentService.ProcessStripeWebhookAsync(payload, signatureHeader, cancellationToken);
            return ToHttpResult(result);
        });

        var readAdminGroup = endpoints.MapGroup("/api/admin/payments")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/payments")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readAdminGroup.MapGet("/config", async (
            IPaymentService paymentService,
            CancellationToken cancellationToken) =>
        {
            var result = await paymentService.GetAdminConfigAsync(cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPut("/config", async (
            UpdatePaymentConfigRequest request,
            IPaymentService paymentService,
            CancellationToken cancellationToken) =>
        {
            var result = await paymentService.UpdateAdminConfigAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        readAdminGroup.MapGet("/history", async (
            int? take,
            IPaymentService paymentService,
            CancellationToken cancellationToken) =>
        {
            var result = await paymentService.GetAdminHistoryAsync(take ?? 50, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(PaymentResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
