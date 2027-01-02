using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public static class EventSheetShareEndpoints
{
    public static IEndpointRouteBuilder MapEventSheetShareEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Public anonymous read-only event sheet endpoint
        endpoints.MapGet("/api/event-sheet/share/{token}", async (
            string token,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.GetReadOnlySheetByTokenAsync(token, cancellationToken)));

        // Venue Admin Read-Only share link management
        var adminReadGroup = endpoints.MapGroup("/api/admin/bookings/{reservationId:guid}/event-sheet/share-links")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminWriteGroup = endpoints.MapGroup("/api/admin/bookings/{reservationId:guid}/event-sheet/share-links")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        adminReadGroup.MapGet(string.Empty, async (
            Guid reservationId,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.GetVenueReadOnlyLinksAsync(reservationId, cancellationToken)));

        adminWriteGroup.MapPost(string.Empty, async (
            Guid reservationId,
            CreateReadOnlyShareLinkRequest request,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.CreateVenueReadOnlyLinkAsync(reservationId, request, cancellationToken)));

        adminWriteGroup.MapDelete("/{linkId:guid}", async (
            Guid reservationId,
            Guid linkId,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.RevokeVenueReadOnlyLinkAsync(reservationId, linkId, cancellationToken)));

        adminWriteGroup.MapPost("/{linkId:guid}/regenerate", async (
            Guid reservationId,
            Guid linkId,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.RegenerateVenueReadOnlyLinkAsync(reservationId, linkId, cancellationToken)));

        // Authenticated VenueCustomer Read-Only share link management (own links only)
        var portalGroup = endpoints.MapGroup("/api/portal/bookings/{reservationId:guid}/event-sheet/share-links")
            .RequireAuthorization(AppPolicies.RequireVenueCustomer);

        portalGroup.MapGet(string.Empty, async (
            Guid reservationId,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.GetCoupleReadOnlyLinksAsCustomerAsync(reservationId, cancellationToken)));

        portalGroup.MapPost(string.Empty, async (
            Guid reservationId,
            CreateReadOnlyShareLinkRequest request,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.CreateCoupleReadOnlyLinkAsCustomerAsync(reservationId, request, cancellationToken)));

        portalGroup.MapDelete("/{linkId:guid}", async (
            Guid reservationId,
            Guid linkId,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.RevokeCoupleReadOnlyLinkAsCustomerAsync(reservationId, linkId, cancellationToken)));

        portalGroup.MapPost("/{linkId:guid}/regenerate", async (
            Guid reservationId,
            Guid linkId,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.RegenerateCoupleReadOnlyLinkAsCustomerAsync(reservationId, linkId, cancellationToken)));

        // Signed CoupleEdit token Read-Only share link management (own links only)
        var coupleTokenGroup = endpoints.MapGroup("/api/event-sheet/couple/{token}/share-links");

        coupleTokenGroup.MapGet(string.Empty, async (
            string token,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.GetCoupleReadOnlyLinksByTokenAsync(token, cancellationToken)));

        coupleTokenGroup.MapPost(string.Empty, async (
            string token,
            CreateReadOnlyShareLinkRequest request,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.CreateCoupleReadOnlyLinkByTokenAsync(token, request, cancellationToken)));

        coupleTokenGroup.MapDelete("/{linkId:guid}", async (
            string token,
            Guid linkId,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.RevokeCoupleReadOnlyLinkByTokenAsync(token, linkId, cancellationToken)));

        coupleTokenGroup.MapPost("/{linkId:guid}/regenerate", async (
            string token,
            Guid linkId,
            IEventSheetShareService service,
            CancellationToken cancellationToken) =>
            ToHttpResult(await service.RegenerateCoupleReadOnlyLinkByTokenAsync(token, linkId, cancellationToken)));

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
