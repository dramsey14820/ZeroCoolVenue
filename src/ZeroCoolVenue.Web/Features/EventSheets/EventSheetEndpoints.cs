using Microsoft.AspNetCore.Http.Features;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public static class EventSheetEndpoints
{
    private const long MaxDiagramUploadBytes = 12L * 1024 * 1024;

    public static IEndpointRouteBuilder MapEventSheetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints.MapGroup("/api/admin/bookings/{reservationId:guid}/event-sheet")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints.MapGroup("/api/admin/bookings/{reservationId:guid}/event-sheet")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            Guid reservationId,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetVenueSheetByReservationAsync(reservationId, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/header", async (
            Guid reservationId,
            UpdateEventSheetHeaderRequest request,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateHeaderAsync(reservationId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/layout", async (
            Guid reservationId,
            UpdateEventSheetLayoutRequest request,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateLayoutAsync(reservationId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/final-guest-count", async (
            Guid reservationId,
            UpdateEventSheetFinalGuestCountRequest request,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateFinalGuestCountAsync(reservationId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/finalize", async (
            Guid reservationId,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SetFinalizedStateAsync(reservationId, finalized: true, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/unfinalize", async (
            Guid reservationId,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SetFinalizedStateAsync(reservationId, finalized: false, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/timeline", async (
            Guid reservationId,
            UpsertTimelineItemRequest request,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateTimelineItemAsync(reservationId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/timeline/{itemId:guid}", async (
            Guid reservationId,
            Guid itemId,
            UpsertTimelineItemRequest request,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateTimelineItemAsync(reservationId, itemId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/timeline/{itemId:guid}/duplicate", async (
            Guid reservationId,
            Guid itemId,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DuplicateTimelineItemAsync(reservationId, itemId, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/timeline/{itemId:guid}/reorder", async (
            Guid reservationId,
            Guid itemId,
            ReorderTimelineItemRequest request,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ReorderTimelineItemAsync(reservationId, itemId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapDelete("/timeline/{itemId:guid}", async (
            Guid reservationId,
            Guid itemId,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeleteTimelineItemAsync(reservationId, itemId, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/contacts", async (
            Guid reservationId,
            UpsertSheetContactRequest request,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpsertContactAsync(reservationId, null, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/contacts/{contactId:guid}", async (
            Guid reservationId,
            Guid contactId,
            UpsertSheetContactRequest request,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpsertContactAsync(reservationId, contactId, request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapDelete("/contacts/{contactId:guid}", async (
            Guid reservationId,
            Guid contactId,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeleteContactAsync(reservationId, contactId, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/diagrams", async (
            Guid reservationId,
            HttpRequest httpRequest,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            if (!httpRequest.HasFormContentType)
            {
                return Results.Problem(
                    detail: "Expected multipart/form-data upload.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            if (httpRequest.ContentLength is > MaxDiagramUploadBytes)
            {
                return Results.Problem(
                    detail: "Uploaded diagram exceeds maximum size limit (12 MB).",
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            var formFeature = new FormFeature(httpRequest, new FormOptions
            {
                MultipartBodyLengthLimit = MaxDiagramUploadBytes
            });
            IFormCollection form;
            try
            {
                form = await formFeature.ReadFormAsync(cancellationToken);
            }
            catch (InvalidDataException)
            {
                return Results.Problem(
                    detail: "Uploaded diagram exceeds maximum size limit (12 MB) or contains invalid multipart data.",
                    statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            var file = form.Files.GetFile("file");
            if (file is null || file.Length <= 0)
            {
                return Results.Problem(
                    detail: "A diagram image file is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var caption = form["caption"].ToString();
            var isPrimaryRaw = form["isPrimary"].ToString();
            var isPrimary = string.IsNullOrWhiteSpace(isPrimaryRaw)
                || !bool.TryParse(isPrimaryRaw, out var parsedPrimary)
                || parsedPrimary;

            await using var stream = file.OpenReadStream();
            var result = await service.UploadDiagramAsync(
                reservationId,
                new UploadSheetDiagramRequest(
                    FileName: file.FileName,
                    ContentType: file.ContentType ?? string.Empty,
                    FileSizeBytes: file.Length,
                    Caption: string.IsNullOrWhiteSpace(caption) ? null : caption.Trim(),
                    IsPrimary: isPrimary),
                stream,
                cancellationToken);

            return ToHttpResult(result);
        })
        .DisableAntiforgery();

        writeGroup.MapDelete("/diagrams/{mediaId:guid}", async (
            Guid reservationId,
            Guid mediaId,
            IEventSheetService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.RemoveDiagramAsync(reservationId, mediaId, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(EventSheetResult<T> result)
    {
        if (!result.Succeeded)
        {
            return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        }

        return result.StatusCode == StatusCodes.Status201Created
            ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
            : Results.Ok(result.Value);
    }

    private static IResult ToHttpResult(EventSheetResult result) =>
        result.Succeeded
            ? Results.NoContent()
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
