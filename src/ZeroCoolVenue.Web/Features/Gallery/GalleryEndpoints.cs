using System.Globalization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Web.Features.Gallery;

public static class GalleryEndpoints
{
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

        var adminGroup = endpoints.MapGroup("/api/admin/gallery")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        adminGroup.MapGet(string.Empty, async (
            IGalleryMediaService galleryService,
            CancellationToken cancellationToken) =>
        {
            var result = await galleryService.GetAdminGalleryAsync(cancellationToken);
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

            var uploadRequest = new UploadGalleryMediaRequest(
                Title: title,
                Category: category,
                AltText: altText,
                FileName: file.FileName,
                ContentType: file.ContentType,
                FileSizeBytes: file.Length,
                SortOrder: sortOrder,
                IsPublished: isPublished);

            await using var stream = file.OpenReadStream();
            var result = await galleryService.UploadMediaAsync(uploadRequest, stream, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/gallery/{result.Value!.Id}", result.Value);
        })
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

        adminGroup.MapGet("/storage-config", async (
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
