using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Web.Features.PlatformAdmin;

public static class PlatformAdminEndpoints
{
    public static IEndpointRouteBuilder MapPlatformAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup("/api/superadmin")
            .RequireAuthorization(AppPolicies.RequireAdministrator);

        group.MapGet("/overview", async (
            IPlatformAdminService platformAdminService,
            CancellationToken cancellationToken) =>
        {
            var overview = await platformAdminService.GetOverviewAsync(cancellationToken);
            return Results.Ok(overview);
        });

        group.MapGet("/tenants/{tenantId:guid}", async (
            Guid tenantId,
            IPlatformAdminService platformAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await platformAdminService.GetTenantByIdAsync(tenantId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Tenant lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPost("/tenants", async (
            ProvisionTenantRequest request,
            IPlatformAdminService platformAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await platformAdminService.ProvisionTenantAsync(request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(
                    title: "Tenant provisioning failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Created($"/api/superadmin/tenants/{result.Value.Id}", result.Value);
        });

        group.MapPut("/tenants/{tenantId:guid}", async (
            Guid tenantId,
            UpdateTenantRequest request,
            IPlatformAdminService platformAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await platformAdminService.UpdateTenantAsync(tenantId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Tenant update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPatch("/tenants/{tenantId:guid}/status", async (
            Guid tenantId,
            SetTenantStatusRequest request,
            IPlatformAdminService platformAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await platformAdminService.SetTenantStatusAsync(tenantId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Tenant status update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPost("/tenants/{tenantId:guid}/domains", async (
            Guid tenantId,
            AddTenantDomainRequest request,
            IPlatformAdminService platformAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await platformAdminService.AddTenantDomainAsync(tenantId, request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(
                    title: "Domain assignment failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Created($"/api/superadmin/tenants/{tenantId}/domains/{result.Value.Id}", result.Value);
        });

        group.MapDelete("/tenants/{tenantId:guid}/domains/{domainId:guid}", async (
            Guid tenantId,
            Guid domainId,
            IPlatformAdminService platformAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await platformAdminService.RemoveTenantDomainAsync(tenantId, domainId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Domain removal failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.NoContent();
        });

        return endpoints;
    }
}
