using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Web.Features.Gallery;

public static class GalleryEndpoints
{
    private const long MaxMultipartUploadBytes = 65L * 1024 * 1024;
    private const long MaxPosterUploadBytes = 12L * 1024 * 1024;

    public static IEndpointRouteBuilder MapGalleryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/gallery", async (
            string? category,
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            var result = await galleryService.GetPublishedGalleryAsync(category, cancellationToken);
            return ToHttpResult(result);
        })
        .AllowAnonymous();

        var readGroup = endpoints.MapGroup("/api/admin/gallery")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/gallery")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            string? usageScope,
            string? mediaType,
            string? category,
            string? search,
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            var hasFilter = !string.IsNullOrWhiteSpace(usageScope)
                || !string.IsNullOrWhiteSpace(mediaType)
                || !string.IsNullOrWhiteSpace(category)
                || !string.IsNullOrWhiteSpace(search);

            var result = hasFilter
                ? await galleryService.QueryAdminMediaAsync(
                    new MediaLibraryFilter(usageScope, mediaType, category, search),
                    cancellationToken)
                : await galleryService.GetAdminGalleryAsync(cancellationToken);

            return ToHttpResult(result);
        });

        adminGroup.MapPost(string.Empty, async (
            HttpRequest httpRequest,
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            if (!httpRequest.HasFormContentType)
            {
                return Results.Problem(
                    detail: "Expected multipart/form-data upload.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var form = await httpRequest.ReadFormAsync(cancellationToken);
            var file = form.Files.GetFile("file");
            if (file is null)
            {
                return Results.Problem(
                    detail: "A media file is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var title = form["title"].ToString();
            var category = form["category"].ToString();
            var altText = form["altText"].ToString();
            var sortOrder = int.TryParse(form["sortOrder"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSort)
                ? parsedSort
                : 0;
            var isPublished = !bool.TryParse(form["isPublished"].ToString(), out var parsedPublished) || parsedPublished;
            var rawScope = form["usageScope"].ToString();
            var usageScope = string.IsNullOrWhiteSpace(rawScope) ? MediaUsageScopes.Gallery : rawScope.Trim();
            var rawThumbnail = form["thumbnailUrl"].ToString();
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
                result = await galleryService.UploadMediaWithPosterAsync(
                    uploadRequest,
                    stream,
                    posterRequest,
                    posterStream,
                    cancellationToken);
            }
            else
            {
                result = await galleryService.UploadMediaAsync(uploadRequest, stream, cancellationToken);
            }

            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/gallery/{result.Value!.Id}", result.Value);
        })
        .WithMetadata(new RequestSizeLimitAttribute(MaxMultipartUploadBytes))
        .DisableAntiforgery();

        adminGroup.MapPost("/embeds", async (
            CreateVideoEmbedRequest request,
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            var result = await galleryService.CreateVideoEmbedAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/gallery/{result.Value!.Id}", result.Value);
        });

        adminGroup.MapPut("/{id:guid}/poster", async (
            Guid id,
            HttpRequest httpRequest,
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            if (!httpRequest.HasFormContentType)
            {
                return Results.Problem(
                    detail: "Expected multipart/form-data poster image upload.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var form = await httpRequest.ReadFormAsync(cancellationToken);
            var file = form.Files.GetFile("file") ?? form.Files.GetFile("poster");
            if (file is null)
            {
                return Results.Problem(
                    detail: "A poster image file is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var posterRequest = new UploadMediaPosterRequest(
                FileName: file.FileName,
                ContentType: file.ContentType ?? string.Empty,
                FileSizeBytes: file.Length);

            await using var stream = file.OpenReadStream();
            var result = await galleryService.UploadVideoPosterAsync(id, posterRequest, stream, cancellationToken);
            return ToHttpResult(result);
        })
        .WithMetadata(new RequestSizeLimitAttribute(MaxPosterUploadBytes))
        .DisableAntiforgery();

        adminGroup.MapPut("/{id:guid}", async (
            Guid id,
            UpdateGalleryMediaRequest request,
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            var result = await galleryService.UpdateMediaAsync(id, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapDelete("/{id:guid}", async (
            Guid id,
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            var result = await galleryService.DeleteMediaAsync(id, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.NoContent();
        });

        readGroup.MapGet("/storage-config", async (
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            var result = await galleryService.GetStorageConfigAsync(cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPut("/storage-config", async (
            UpdateStorageProviderConfigRequest request,
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            var result = await galleryService.UpdateStorageConfigAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(GalleryResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
