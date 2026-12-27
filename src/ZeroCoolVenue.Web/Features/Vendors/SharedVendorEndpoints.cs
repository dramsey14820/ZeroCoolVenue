using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class SharedVendorEndpoints
{
    public static IEndpointRouteBuilder MapSharedVendorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints.MapGroup("/api/admin/vendors")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints.MapGroup("/api/admin/vendors")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet("/sibling-candidates", async (
            ISharedVendorRelationshipService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetSiblingApprovedVendorsAsync(cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        writeGroup.MapPost("/approve-from-sibling", async (
            ApproveSiblingVendorRequest request,
            ISharedVendorRelationshipService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.LinkOrApproveFromSiblingVenueAsync(request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/vendors/{result.Value.VenueVendor.Id}", result.Value);
        });

        readGroup.MapGet("/{venueVendorId:guid}/shared-documents", async (
            Guid venueVendorId,
            ISharedVendorRelationshipService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetSharedVendorDocumentsAsync(venueVendorId, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.Value)
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        return endpoints;
    }
}
