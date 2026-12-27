using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Web.Features.PlatformAdmin;

public static class PlatformAdminEndpoints
{
    private const long MaxMultipartUploadBytes = 65L * 1024 * 1024;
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

        group.MapGet("/directory/tenants", async (
            string? status,
            IPlatformDirectoryService directoryService,
            CancellationToken cancellationToken) =>
        {
            var result = await directoryService.GetTenantsAsync(status, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Tenant directory lookup failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/directory/venue-admins", async (
            IPlatformDirectoryService directoryService,
            CancellationToken cancellationToken) =>
        {
            var result = await directoryService.GetVenueAdminsAsync(cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Venue admins directory lookup failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/directory/venue-admins/{userId:guid}", async (
            Guid userId,
            IPlatformDirectoryService directoryService,
            CancellationToken cancellationToken) =>
        {
            var result = await directoryService.GetVenueAdminByIdAsync(userId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Venue admin lookup failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/directory/venue-customers", async (
            IPlatformDirectoryService directoryService,
            CancellationToken cancellationToken) =>
        {
            var result = await directoryService.GetVenueCustomersAsync(cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Venue customers directory lookup failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/directory/venue-customers/{userId:guid}", async (
            Guid userId,
            IPlatformDirectoryService directoryService,
            CancellationToken cancellationToken) =>
        {
            var result = await directoryService.GetVenueCustomerByIdAsync(userId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Venue customer lookup failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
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

        group.MapGet("/tenants/{tenantId:guid}/design", async (
            Guid tenantId,
            IHomePageService homePageService,
            CancellationToken cancellationToken) =>
        {
            var result = await homePageService.GetTenantStyleAsync(tenantId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Tenant design lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPut("/tenants/{tenantId:guid}/design", async (
            Guid tenantId,
            HomePageStyleDto request,
            IHomePageService homePageService,
            CancellationToken cancellationToken) =>
        {
            var result = await homePageService.UpdateTenantStyleAsync(tenantId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Tenant design update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapGet("/tenants/{tenantId:guid}/cms/pages", async (
            Guid tenantId,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.GetTenantPagesAsync(tenantId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Tenant CMS pages lookup failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/tenants/{tenantId:guid}/cms/pages/{pageId:guid}", async (
            Guid tenantId,
            Guid pageId,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.GetTenantPageByIdAsync(tenantId, pageId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Tenant CMS page lookup failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPost("/tenants/{tenantId:guid}/cms/pages", async (
            Guid tenantId,
            CreateCmsPageRequest request,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.CreateTenantPageAsync(tenantId, request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(title: "Tenant CMS page creation failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/superadmin/tenants/{tenantId}/cms/pages/{result.Value.Id}", result.Value);
        });

        group.MapPut("/tenants/{tenantId:guid}/cms/pages/{pageId:guid}", async (
            Guid tenantId,
            Guid pageId,
            SaveCmsPageDraftRequest request,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.SaveTenantPageDraftAsync(tenantId, pageId, request, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Tenant CMS page update failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPost("/tenants/{tenantId:guid}/cms/pages/{pageId:guid}/publish", async (
            Guid tenantId,
            Guid pageId,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.PublishTenantPageAsync(tenantId, pageId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Tenant CMS page publish failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPost("/tenants/{tenantId:guid}/cms/pages/{pageId:guid}/unpublish", async (
            Guid tenantId,
            Guid pageId,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.UnpublishTenantPageAsync(tenantId, pageId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Tenant CMS page unpublish failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapDelete("/tenants/{tenantId:guid}/cms/pages/{pageId:guid}", async (
            Guid tenantId,
            Guid pageId,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.DeleteTenantPageAsync(tenantId, pageId, cancellationToken);
            return result.Succeeded
                ? Results.NoContent()
                : Results.Problem(title: "Tenant CMS page delete failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/tenants/{tenantId:guid}/cms/navigation", async (
            Guid tenantId,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.GetTenantNavigationAsync(tenantId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Tenant CMS navigation lookup failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPut("/tenants/{tenantId:guid}/cms/navigation", async (
            Guid tenantId,
            UpdateSiteNavigationRequest request,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.SaveTenantNavigationDraftAsync(tenantId, request, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Tenant CMS navigation update failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapPost("/tenants/{tenantId:guid}/cms/navigation/publish", async (
            Guid tenantId,
            ICmsService cmsService,
            CancellationToken cancellationToken) =>
        {
            var result = await cmsService.PublishTenantNavigationAsync(tenantId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(title: "Tenant CMS navigation publish failed", detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        group.MapGet("/tenants/{tenantId:guid}/media", async (
            Guid tenantId,
            string? usageScope,
            string? mediaType,
            string? category,
            string? search,
            IGalleryMediaService galleryMediaService,
            CancellationToken cancellationToken) =>
        {
            var hasFilter = !string.IsNullOrWhiteSpace(usageScope)
                || !string.IsNullOrWhiteSpace(mediaType)
                || !string.IsNullOrWhiteSpace(category)
                || !string.IsNullOrWhiteSpace(search);

            var result = hasFilter
                ? await galleryMediaService.QueryTenantMediaAsync(
                    tenantId,
                    new MediaLibraryFilter(usageScope, mediaType, category, search),
                    cancellationToken)
                : await galleryMediaService.GetTenantGalleryAsync(tenantId, cancellationToken);

            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Tenant media lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPost("/tenants/{tenantId:guid}/media/embed", async (
            Guid tenantId,
            CreateVideoEmbedRequest request,
            IGalleryMediaService galleryMediaService,
            CancellationToken cancellationToken) =>
        {
            var result = await galleryMediaService.CreateTenantVideoEmbedAsync(tenantId, request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(
                    title: "Tenant video embed creation failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Created($"/api/superadmin/tenants/{tenantId}/media/{result.Value.Id}", result.Value);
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
            var sortOrder = int.TryParse(form["sortOrder"].FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSort)
                ? parsedSort
                : 0;
            var isPublished = !bool.TryParse(form["isPublished"].FirstOrDefault(), out var parsedPub) || parsedPub;
            var rawScope = form["usageScope"].FirstOrDefault();
            var usageScope = string.IsNullOrWhiteSpace(rawScope) ? MediaUsageScopes.Gallery : rawScope.Trim();
            var rawThumbnail = form["thumbnailUrl"].FirstOrDefault();
            var thumbnailUrl = string.IsNullOrWhiteSpace(rawThumbnail) ? null : rawThumbnail.Trim();

            var uploadRequest = new UploadGalleryMediaRequest(
                Title: title,
                Category: category,
                AltText: altText,
                FileName: file.FileName,
                ContentType: file.ContentType ?? string.Empty,
                FileSizeBytes: file.Length,
                SortOrder: sortOrder,
                IsPublished: isPublished,
                UsageScope: usageScope,
                ThumbnailUrl: thumbnailUrl);

            var posterFile = form.Files.GetFile("poster");
            GalleryResult<GalleryMediaItemResponse> result;

            await using var stream = file.OpenReadStream();
            if (posterFile is not null)
            {
                var posterRequest = new UploadMediaPosterRequest(
                    FileName: posterFile.FileName,
                    ContentType: posterFile.ContentType ?? string.Empty,
                    FileSizeBytes: posterFile.Length);

                await using var posterStream = posterFile.OpenReadStream();
                result = await galleryMediaService.UploadTenantMediaWithPosterAsync(
                    tenantId,
                    uploadRequest,
                    stream,
                    posterRequest,
                    posterStream,
                    cancellationToken);
            }
            else
            {
                result = await galleryMediaService.UploadTenantMediaAsync(
                    tenantId,
                    uploadRequest,
                    stream,
                    cancellationToken);
            }

            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(
                    title: "Tenant media upload failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Created($"/api/superadmin/tenants/{tenantId}/media/{result.Value.Id}", result.Value);
        })
        .WithMetadata(new RequestSizeLimitAttribute(MaxMultipartUploadBytes))
        .DisableAntiforgery();

        group.MapGet("/languages", async (
            IPlatformLanguageService languageService,
            CancellationToken cancellationToken) =>
        {
            var result = await languageService.GetLanguagesAsync(cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Language list failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPost("/languages", async (
            CreateSupportedLanguageRequest request,
            IPlatformLanguageService languageService,
            CancellationToken cancellationToken) =>
        {
            var result = await languageService.CreateLanguageAsync(request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(
                    title: "Language creation failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Created($"/api/superadmin/languages/{result.Value.Id}", result.Value);
        });

        group.MapPatch("/languages/{languageId:guid}/status", async (
            Guid languageId,
            SetLanguageStatusRequest request,
            IPlatformLanguageService languageService,
            CancellationToken cancellationToken) =>
        {
            var result = await languageService.SetLanguageStatusAsync(languageId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Language status update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapDelete("/languages/{languageId:guid}", async (
            Guid languageId,
            IPlatformLanguageService languageService,
            CancellationToken cancellationToken) =>
        {
            var result = await languageService.DeleteLanguageAsync(languageId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Language deletion failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.NoContent();
        });

        group.MapGet("/languages/{cultureCode}/strings", async (
            string cultureCode,
            IUiStringLocalizer uiStringLocalizer,
            CancellationToken cancellationToken) =>
        {
            var result = await uiStringLocalizer.GetUiStringsForCultureAsync(cultureCode, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "UI string lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPut("/languages/{cultureCode}/strings", async (
            string cultureCode,
            UpsertUiStringRequest request,
            IUiStringLocalizer uiStringLocalizer,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.StringKey) || request.StringKey.Trim().Length > 120)
            {
                return Results.Problem(
                    title: "Invalid UI string key",
                    detail: "StringKey is required and must be at most 120 characters.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            if (request.Value is not null && request.Value.Trim().Length > 1000)
            {
                return Results.Problem(
                    title: "Invalid UI string value",
                    detail: "Value must be at most 1000 characters.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var normalizedRequest = request with { CultureCode = cultureCode };
            var result = await uiStringLocalizer.UpsertUiStringAsync(normalizedRequest, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "UI string update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        return endpoints;
    }
}
