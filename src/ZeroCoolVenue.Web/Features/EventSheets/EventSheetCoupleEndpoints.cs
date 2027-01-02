using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public static class EventSheetCoupleEndpoints
{
    public static IEndpointRouteBuilder MapEventSheetCoupleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Authenticated VenueCustomer portal endpoints
        var portalGroup = endpoints.MapGroup("/api/portal/bookings/{reservationId:guid}/event-sheet")
            .RequireAuthorization(AppPolicies.RequireVenueCustomer);

        portalGroup.MapGet(string.Empty, async (
            Guid reservationId,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.GetAsCustomerAsync(reservationId, cancellationToken)));

        portalGroup.MapPost("/timeline", async (
            Guid reservationId,
            CoupleUpsertTimelineItemRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.CreateTimelineItemAsCustomerAsync(reservationId, request, cancellationToken)));

        portalGroup.MapPut("/timeline/{itemId:guid}", async (
            Guid reservationId,
            Guid itemId,
            CoupleUpsertTimelineItemRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpdateTimelineItemAsCustomerAsync(reservationId, itemId, request, cancellationToken)));

        portalGroup.MapDelete("/timeline/{itemId:guid}", async (
            Guid reservationId,
            Guid itemId,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.DeleteTimelineItemAsCustomerAsync(reservationId, itemId, cancellationToken)));

        portalGroup.MapPut("/layout-notes", async (
            Guid reservationId,
            CoupleUpdateLayoutNotesRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpdateLayoutNotesAsCustomerAsync(reservationId, request, cancellationToken)));

        portalGroup.MapPut("/final-guest-count", async (
            Guid reservationId,
            UpdateEventSheetFinalGuestCountRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpdateFinalGuestCountAsCustomerAsync(reservationId, request, cancellationToken)));

        portalGroup.MapPost("/contacts", async (
            Guid reservationId,
            CoupleUpsertContactRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpsertContactAsCustomerAsync(reservationId, null, request, cancellationToken)));

        portalGroup.MapPut("/contacts/{contactId:guid}", async (
            Guid reservationId,
            Guid contactId,
            CoupleUpsertContactRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpsertContactAsCustomerAsync(reservationId, contactId, request, cancellationToken)));

        portalGroup.MapDelete("/contacts/{contactId:guid}", async (
            Guid reservationId,
            Guid contactId,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.DeleteContactAsCustomerAsync(reservationId, contactId, cancellationToken)));

        // Signed CoupleEdit link endpoints (distinct from ReadOnly share links)
        var tokenGroup = endpoints.MapGroup("/api/event-sheet/couple/{token}");

        tokenGroup.MapGet(string.Empty, async (
            string token,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.GetByTokenAsync(token, cancellationToken)));

        tokenGroup.MapPost("/timeline", async (
            string token,
            CoupleUpsertTimelineItemRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.CreateTimelineItemByTokenAsync(token, request, cancellationToken)));

        tokenGroup.MapPut("/timeline/{itemId:guid}", async (
            string token,
            Guid itemId,
            CoupleUpsertTimelineItemRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpdateTimelineItemByTokenAsync(token, itemId, request, cancellationToken)));

        tokenGroup.MapDelete("/timeline/{itemId:guid}", async (
            string token,
            Guid itemId,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.DeleteTimelineItemByTokenAsync(token, itemId, cancellationToken)));

        tokenGroup.MapPut("/layout-notes", async (
            string token,
            CoupleUpdateLayoutNotesRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpdateLayoutNotesByTokenAsync(token, request, cancellationToken)));

        tokenGroup.MapPut("/final-guest-count", async (
            string token,
            UpdateEventSheetFinalGuestCountRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpdateFinalGuestCountByTokenAsync(token, request, cancellationToken)));

        tokenGroup.MapPost("/contacts", async (
            string token,
            CoupleUpsertContactRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpsertContactByTokenAsync(token, null, request, cancellationToken)));

        tokenGroup.MapPut("/contacts/{contactId:guid}", async (
            string token,
            Guid contactId,
            CoupleUpsertContactRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.UpsertContactByTokenAsync(token, contactId, request, cancellationToken)));

        tokenGroup.MapDelete("/contacts/{contactId:guid}", async (
            string token,
            Guid contactId,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.DeleteContactByTokenAsync(token, contactId, cancellationToken)));

        // Venue Admin CoupleEdit link management
        var adminReadGroup = endpoints.MapGroup("/api/admin/bookings/{reservationId:guid}/event-sheet/couple-links")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminWriteGroup = endpoints.MapGroup("/api/admin/bookings/{reservationId:guid}/event-sheet/couple-links")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        adminReadGroup.MapGet(string.Empty, async (
            Guid reservationId,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.GetCoupleEditLinksAsync(reservationId, cancellationToken)));

        adminWriteGroup.MapPost(string.Empty, async (
            Guid reservationId,
            CreateCoupleEditLinkRequest request,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.CreateCoupleEditLinkAsync(reservationId, request, cancellationToken)));

        adminWriteGroup.MapDelete("/{linkId:guid}", async (
            Guid reservationId,
            Guid linkId,
            IEventSheetCoupleService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.RevokeCoupleEditLinkAsync(reservationId, linkId, cancellationToken)));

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
