using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupLanguagesEndpoints
{
    public static IEndpointRouteBuilder MapSetupLanguagesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/setup/languages")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/setup/languages")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            ISetupLanguagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetOverviewAsync(cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapGet("/editor", async (
            string entityType,
            Guid entityId,
            string cultureCode,
            ISetupLanguagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAreaTranslationEditorAsync(entityType, entityId, cultureCode, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/enabled", async (
            UpdateSetupLanguagesRequest request,
            ISetupLanguagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateEnabledLanguagesAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost("/single-language", async (
            ConfirmSingleLanguageRequest? request,
            ISetupLanguagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ConfirmSingleLanguageAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/flags", async (
            UpdateTranslationFlagRequest request,
            ISetupLanguagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.UpdateTranslationFlagAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPut("/editor", async (
            SaveSetupAreaTranslationRequest request,
            ISetupLanguagesService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SaveAreaTranslationAsync(request, cancellationToken);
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
