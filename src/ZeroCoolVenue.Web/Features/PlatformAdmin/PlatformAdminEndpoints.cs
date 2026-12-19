using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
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

        group.MapGet("/tenants/{tenantId:guid}/domains/verification", async (
            Guid tenantId,
            IDomainVerificationService domainVerificationService,
            CancellationToken cancellationToken) =>
        {
            var result = await domainVerificationService.GetTenantDomainsVerificationStateAsync(tenantId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Domain verification state lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPost("/tenants/{tenantId:guid}/domains/{domainId:guid}/verify", async (
            Guid tenantId,
            Guid domainId,
            IDomainVerificationService domainVerificationService,
            CancellationToken cancellationToken) =>
        {
            var result = await domainVerificationService.VerifyDomainAsync(tenantId, domainId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Domain verification failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPatch("/tenants/{tenantId:guid}/domains/{domainId:guid}/primary", async (
            Guid tenantId,
            Guid domainId,
            IDomainVerificationService domainVerificationService,
            CancellationToken cancellationToken) =>
        {
            var result = await domainVerificationService.SetPrimaryDomainAsync(tenantId, domainId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Primary domain update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapGet("/tenants/{tenantId:guid}/homepage", async (
            Guid tenantId,
            IHomePageService homePageService,
            CancellationToken cancellationToken) =>
        {
            var result = await homePageService.GetTenantHomePageAsync(tenantId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Tenant homepage lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPut("/tenants/{tenantId:guid}/homepage", async (
            Guid tenantId,
            UpdateHomePageRequest request,
            IHomePageService homePageService,
            CancellationToken cancellationToken) =>
        {
            var result = await homePageService.UpdateTenantHomePageAsync(tenantId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Tenant homepage update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapGet("/tenants/{tenantId:guid}/media", async (
            Guid tenantId,
            IGalleryMediaService galleryMediaService,
            CancellationToken cancellationToken) =>
        {
            var result = await galleryMediaService.GetTenantGalleryAsync(tenantId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Tenant media lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPost("/tenants/{tenantId:guid}/media", async (
            Guid tenantId,
            HttpRequest httpRequest,
            IGalleryMediaService galleryMediaService,
            CancellationToken cancellationToken) =>
        {
            if (!httpRequest.HasFormContentType)
            {
                return Results.Problem(
                    title: "Invalid media upload",
                    detail: "Multipart form-data payload is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var form = await httpRequest.ReadFormAsync(cancellationToken);
            var file = form.Files.GetFile("file");
            if (file is null)
            {
                return Results.Problem(
                    title: "Invalid media upload",
                    detail: "A media file is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var title = form["title"].FirstOrDefault() ?? Path.GetFileNameWithoutExtension(file.FileName);
            var category = form["category"].FirstOrDefault() ?? "Homepage";
            var altText = form["altText"].FirstOrDefault() ?? title;
            var sortOrder = int.TryParse(form["sortOrder"].FirstOrDefault(), out var parsedSort) ? parsedSort : 0;
            var isPublished = !bool.TryParse(form["isPublished"].FirstOrDefault(), out var parsedPub) || parsedPub;

            await using var stream = file.OpenReadStream();
            var result = await galleryMediaService.UploadTenantMediaAsync(
                tenantId,
                new UploadGalleryMediaRequest(
                    Title: title,
                    Category: category,
                    AltText: altText,
                    FileName: file.FileName,
                    ContentType: file.ContentType ?? string.Empty,
                    FileSizeBytes: file.Length,
                    SortOrder: sortOrder,
                    IsPublished: isPublished),
                stream,
                cancellationToken);

            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(
                    title: "Tenant media upload failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Created($"/api/superadmin/tenants/{tenantId}/media/{result.Value.Id}", result.Value);
        })
        .DisableAntiforgery();

        return endpoints;
    }
}
