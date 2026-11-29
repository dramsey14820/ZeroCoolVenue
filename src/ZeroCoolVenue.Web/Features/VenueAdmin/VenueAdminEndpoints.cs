using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Web.Features.VenueAdmin;

public static class VenueAdminEndpoints
{
    public static IEndpointRouteBuilder MapVenueAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup("/api/admin")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        group.MapGet("/settings", async (
            IVenueAdminService venueAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await venueAdminService.GetSettingsAsync(cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Settings lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPut("/settings", async (
            UpdateVenueSettingsRequest request,
            IVenueAdminService venueAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await venueAdminService.UpdateSettingsAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Settings update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapGet("/team", async (
            IVenueAdminService venueAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await venueAdminService.GetTeamAsync(cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Team lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        group.MapPost("/team", async (
            AddVenueAdminRequest request,
            IVenueAdminService venueAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await venueAdminService.AddTeamMemberAsync(request, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(
                    title: "Team member creation failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/team/{result.Value.UserId}", result.Value);
        });

        group.MapPatch("/team/{userId:guid}/status", async (
            Guid userId,
            SetVenueAdminStatusRequest request,
            IVenueAdminService venueAdminService,
            CancellationToken cancellationToken) =>
        {
            var result = await venueAdminService.SetTeamMemberStatusAsync(userId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Team member status update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        return endpoints;
    }
}
