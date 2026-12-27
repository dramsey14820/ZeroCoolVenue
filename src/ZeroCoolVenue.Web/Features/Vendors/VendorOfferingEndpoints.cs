using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VendorOfferingEndpoints
{
    public static IEndpointRouteBuilder MapVendorOfferingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readAdminGroup = endpoints.MapGroup("/api/admin/vendor-offerings")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/vendor-offerings")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readAdminGroup.MapGet("/", async (
            Guid? venueVendorId,
            bool? includeInactive,
            IVendorOfferingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAdminOfferingsAsync(
                venueVendorId,
                includeInactive ?? true,
                cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/vendor/{venueVendorId:guid}", async (
            Guid venueVendorId,
            bool? visibleOnStorefront,
            UpsertVendorOfferingRequest request,
            IVendorOfferingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateOfferingAsAdminAsync(
                venueVendorId,
                request,
                visibleOnStorefront ?? false,
                cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/vendor-offerings/{result.Value!.Id}", result.Value);
        });

        adminGroup.MapPut("/{offeringId:guid}", async (
            Guid offeringId,
            bool? visibleOnStorefront,
            UpsertVendorOfferingRequest request,
            IVendorOfferingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateOfferingAsAdminAsync(
                offeringId,
                request,
                visibleOnStorefront,
                cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPut("/{offeringId:guid}/visibility", async (
            Guid offeringId,
            SetOfferingVisibilityRequest request,
            IVendorOfferingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SetOfferingVisibilityAsync(offeringId, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapDelete("/{offeringId:guid}", async (
            Guid offeringId,
            IVendorOfferingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ArchiveOfferingAsAdminAsync(offeringId, cancellationToken);
            return result.Succeeded
                ? Results.Ok()
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        var vendorGroup = endpoints.MapGroup("/api/vendor/offerings")
            .RequireAuthorization(AppPolicies.RequireVendor);

        vendorGroup.MapGet("/", async (
            bool? includeInactive,
            IVendorOfferingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetMyOfferingsAsync(includeInactive ?? true, cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapPost("/", async (
            UpsertVendorOfferingRequest request,
            IVendorOfferingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateMyOfferingAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/vendor/offerings/{result.Value!.Id}", result.Value);
        });

        vendorGroup.MapPut("/{offeringId:guid}", async (
            Guid offeringId,
            UpsertVendorOfferingRequest request,
            IVendorOfferingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateMyOfferingAsync(offeringId, request, cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapDelete("/{offeringId:guid}", async (
            Guid offeringId,
            IVendorOfferingService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ArchiveMyOfferingAsync(offeringId, cancellationToken);
            return result.Succeeded
                ? Results.Ok()
                : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
