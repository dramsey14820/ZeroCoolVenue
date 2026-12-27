using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VenueRequirementRuleEndpoints
{
    public static IEndpointRouteBuilder MapVenueRequirementRuleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readRulesGroup = endpoints.MapGroup("/api/admin/vendor-rules")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin/vendor-rules")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readRulesGroup.MapGet("/", async (
            bool? includeInactive,
            IVenueRequirementRuleService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetRulesAsync(includeInactive ?? true, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/", async (
            UpsertVenueRequirementRuleRequest request,
            IVenueRequirementRuleService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateRuleAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/vendor-rules/{result.Value!.Id}", result.Value);
        });

        adminGroup.MapPut("/{ruleId:guid}", async (
            Guid ruleId,
            UpsertVenueRequirementRuleRequest request,
            IVenueRequirementRuleService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateRuleAsync(ruleId, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/{ruleId:guid}/active", async (
            Guid ruleId,
            bool isActive,
            IVenueRequirementRuleService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SetRuleActiveAsync(ruleId, isActive, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/seed-alcohol-template", async (
            IVenueRequirementRuleService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SeedOklahomaAlcoholTemplateAsync(cancellationToken);
            return ToHttpResult(result);
        });

        endpoints.MapPost("/api/vendors/rules/evaluate", async (
            EvaluateCheckoutRulesRequest request,
            IVenueRequirementRuleService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.EvaluateCheckoutAsync(request, cancellationToken);
            return ToHttpResult(result);
        }).AllowAnonymous();

        var readReservationAdminGroup = endpoints.MapGroup("/api/admin/reservations")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var reservationAdminGroup = endpoints.MapGroup("/api/admin/reservations")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readReservationAdminGroup.MapGet("/{reservationId:guid}/compliance", async (
            Guid reservationId,
            IVenueRequirementRuleService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.EvaluateReservationAsync(reservationId, persistStatus: true, cancellationToken);
            return ToHttpResult(result);
        });

        reservationAdminGroup.MapPost("/{reservationId:guid}/waivers", async (
            Guid reservationId,
            WaiveRequirementRequest request,
            IVenueRequirementRuleService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.WaiveRuleForReservationAsync(reservationId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/reservations/{reservationId}/compliance", result.Value);
        });

        return endpoints;
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
