using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupGuidedMediaEndpoints
{
    public static IEndpointRouteBuilder MapSetupGuidedMediaEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/setup")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/setup")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet("/basics", async (
            ISetupGuidedMediaService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetVenueBasicsAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/basics", async (
            UpdateSetupVenueBasicsRequest request,
            ISetupGuidedMediaService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SaveVenueBasicsAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapGet("/photos", async (
            ISetupGuidedMediaService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetPhotosSummaryAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/photos", async (
            HttpRequest httpRequest,
            ISetupGuidedMediaService service,
            CancellationToken cancellationToken) =>
        {
            if (!httpRequest.HasFormContentType)
            {
                return Results.Problem(
                    detail: "Multipart form upload is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var form = await httpRequest.ReadFormAsync(cancellationToken);
            var file = form.Files.GetFile("file") ?? (form.Files.Count > 0 ? form.Files[0] : null);
            if (file is null || file.Length == 0)
            {
                return Results.Problem(
                    detail: "Please select an image file to upload.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var slot = form["mediaSlot"].ToString();
            var title = form["title"].ToString();
            var altText = form["altText"].ToString();
            var isSample = bool.TryParse(form["isSample"].ToString(), out var parsedSample) && parsedSample;

            await using var stream = file.OpenReadStream();
            var result = await service.UploadSetupPhotoAsync(
                new UploadSetupPhotoRequest(
                    MediaSlot: string.IsNullOrWhiteSpace(slot) ? SetupMediaSlots.Gallery : slot,
                    FileName: file.FileName,
                    ContentType: file.ContentType ?? "application/octet-stream",
                    FileSizeBytes: file.Length,
                    Title: title,
                    AltText: altText,
                    IsSample: isSample),
                stream,
                cancellationToken);

            return ToHttpResult(result);
        }).DisableAntiforgery();

        writeGroup.MapPut("/photos/{mediaId:guid}", async (
            Guid mediaId,
            UpdateSetupPhotoMetadataRequest request,
            ISetupGuidedMediaService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateSetupPhotoAsync(mediaId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/photos/{mediaId:guid}/confirm-stock", async (
            Guid mediaId,
            ISetupGuidedMediaService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ConfirmStockPhotoAsync(mediaId, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/photos/reorder", async (
            ReorderSetupPhotosRequest request,
            ISetupGuidedMediaService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ReorderGalleryPhotosAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapDelete("/photos/{mediaId:guid}", async (
            Guid mediaId,
            ISetupGuidedMediaService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeleteSetupPhotoAsync(mediaId, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(SetupResult<T> result)
    {
        if (result.Succeeded)
        {
            return Results.Json(result.Value, statusCode: result.StatusCode);
        }

        return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
    }
}
