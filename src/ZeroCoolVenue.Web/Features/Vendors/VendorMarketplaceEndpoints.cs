using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VendorMarketplaceEndpoints
{
    public static IEndpointRouteBuilder MapVendorMarketplaceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var publicGroup = endpoints.MapGroup("/api/marketplace").AllowAnonymous();

        publicGroup.MapPost("/register", async (
            VendorSelfRegisterRequest request,
            IVendorMarketplaceService marketplaceService,
            CancellationToken cancellationToken) =>
        {
            var result = await marketplaceService.RegisterVendorAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created("/api/marketplace/me", result.Value);
        });

        var vendorGroup = endpoints.MapGroup("/api/marketplace")
            .RequireAuthorization(AppPolicies.RequireVendorAccount);

        vendorGroup.MapGet("/me", async (
            IVendorMarketplaceService marketplaceService,
            CancellationToken cancellationToken) =>
        {
            var result = await marketplaceService.GetMyProfileAsync(cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapPut("/me", async (
            UpdateVendorMarketplaceProfileRequest request,
            IVendorMarketplaceService marketplaceService,
            CancellationToken cancellationToken) =>
        {
            var result = await marketplaceService.UpdateMyProfileAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapPost("/me/media", async (
            HttpRequest httpRequest,
            IVendorMarketplaceService marketplaceService,
            CancellationToken cancellationToken) =>
        {
            if (!httpRequest.HasFormContentType)
            {
                return Results.Problem(
                    detail: "Multipart form data is required for portfolio media uploads.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var form = await httpRequest.ReadFormAsync(cancellationToken);
            var file = form.Files.GetFile("file") ?? (form.Files.Count > 0 ? form.Files[0] : null);
            if (file is null || file.Length <= 0)
            {
                return Results.Problem(
                    detail: "A media file is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var title = form["title"].ToString();
            var caption = form["caption"].ToString();
            var isCover = string.Equals(form["isCover"].ToString(), "true", StringComparison.OrdinalIgnoreCase);

            await using var stream = file.OpenReadStream();
            var result = await marketplaceService.UploadPortfolioMediaAsync(
                new UploadVendorPortfolioMediaInput(
                    FileName: file.FileName,
                    ContentType: file.ContentType ?? string.Empty,
                    Length: file.Length,
                    Content: stream,
                    Title: string.IsNullOrWhiteSpace(title) ? null : title,
                    Caption: string.IsNullOrWhiteSpace(caption) ? null : caption,
                    IsCover: isCover),
                cancellationToken);

            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/marketplace/me/media/{result.Value!.Id}", result.Value);
        }).DisableAntiforgery();

        vendorGroup.MapDelete("/me/media/{mediaId:guid}", async (
            Guid mediaId,
            IVendorMarketplaceService marketplaceService,
            CancellationToken cancellationToken) =>
        {
            var result = await marketplaceService.DeletePortfolioMediaAsync(mediaId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.NoContent();
        });

        vendorGroup.MapGet("/venues", async (
            string? search,
            string? city,
            string? state,
            IVendorMarketplaceService marketplaceService,
            CancellationToken cancellationToken) =>
        {
            var result = await marketplaceService.BrowseActiveVenuesAsync(search, city, state, cancellationToken);
            return ToHttpResult(result);
        });

        var directoryGroup = endpoints.MapGroup("/api/marketplace")
            .RequireAuthorization();

        directoryGroup.MapGet("/vendors", async (
            string? category,
            string? search,
            string? city,
            string? state,
            IVendorMarketplaceService marketplaceService,
            CancellationToken cancellationToken) =>
        {
            var result = await marketplaceService.BrowseMarketplaceVendorsAsync(
                category,
                search,
                city,
                state,
                cancellationToken);
            return ToHttpResult(result);
        });

        directoryGroup.MapGet("/vendors/{vendorAccountId:guid}", async (
            Guid vendorAccountId,
            IVendorMarketplaceService marketplaceService,
            CancellationToken cancellationToken) =>
        {
            var result = await marketplaceService.GetMarketplaceVendorByIdAsync(vendorAccountId, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
