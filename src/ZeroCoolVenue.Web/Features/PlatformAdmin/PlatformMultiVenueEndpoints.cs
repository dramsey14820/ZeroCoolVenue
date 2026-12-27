using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Web.Features.PlatformAdmin;

public static class PlatformMultiVenueEndpoints
{
    public static IEndpointRouteBuilder MapPlatformMultiVenueEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup("/api/superadmin")
            .RequireAuthorization(AppPolicies.RequireAdministrator);

        group.MapGet("/owners", async (
            IPlatformMultiVenueService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetOwnerAccountsAsync(cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPost("/owners/venues", async (
            AddVenueForOwnerRequest request,
            IPlatformMultiVenueService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AddVenueForExistingOwnerAsync(request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/superadmin/tenants/{result.Value.Id}", result.Value);
        });

        group.MapGet("/tenants/{tenantId:guid}/memberships", async (
            Guid tenantId,
            IPlatformMultiVenueService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetTenantMembershipsAsync(tenantId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPost("/tenants/{tenantId:guid}/memberships", async (
            Guid tenantId,
            LinkVenueOwnerRequest request,
            IPlatformMultiVenueService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.LinkExistingVenueToUserAsync(tenantId, request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Json(result.Value, statusCode: result.StatusCode);
        });

        group.MapDelete("/tenants/{tenantId:guid}/memberships/{userId:guid}", async (
            Guid tenantId,
            Guid userId,
            bool? allowRemoveLastVenue,
            IPlatformMultiVenueService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UnlinkVenueMemberAsync(
                tenantId,
                userId,
                allowRemoveLastVenue ?? false,
                cancellationToken);

            return result.Succeeded
                ? Results.NoContent()
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/tenants/{tenantId:guid}/subscription", async (
            Guid tenantId,
            ISaasBillingService billingService,
            CancellationToken cancellationToken) =>
        {
            var result = await billingService.GetVenueSubscriptionAsync(tenantId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPatch("/tenants/{tenantId:guid}/subscription", async (
            Guid tenantId,
            UpdateVenueSubscriptionStatusRequest request,
            ISaasBillingService billingService,
            CancellationToken cancellationToken) =>
        {
            var result = await billingService.UpdateSubscriptionStatusAsync(tenantId, request, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/billing/quote", (
            int? venueCount,
            string? planCode,
            ISaasBillingService billingService) =>
        {
            var quote = billingService.QuoteForVenue(venueCount ?? 1, planCode);
            return Results.Ok(quote);
        });

        return endpoints;
    }
}
