using Microsoft.AspNetCore.Http;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public static class SetupContractEndpoints
{
    public static IEndpointRouteBuilder MapSetupContractEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/setup/contract")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/setup/contract")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            ISetupContractService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetOverviewAsync(cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapPost(string.Empty, async (
            HttpRequest httpRequest,
            ISetupContractService service,
            CancellationToken cancellationToken) =>
        {
            if (!httpRequest.HasFormContentType)
            {
                return Results.Problem(
                    detail: "Expected multipart/form-data contract template upload.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var form = await httpRequest.ReadFormAsync(cancellationToken);
            var file = form.Files.GetFile("file") ?? (form.Files.Count > 0 ? form.Files[0] : null);
            if (file is null || file.Length == 0)
            {
                return Results.Problem(
                    detail: "A PDF or DOCX contract template file is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            if (file.Length > SetupContractCopy.MaxContractBytes)
            {
                return Results.Problem(
                    detail: "Contract template exceeds the 10 MB size limit.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            await using var ms = new MemoryStream((int)file.Length);
            await file.CopyToAsync(ms, cancellationToken);

            var result = await service.UploadContractTemplateAsync(
                new UploadContractTemplateRequest(
                    OriginalFileName: file.FileName,
                    ContentType: file.ContentType,
                    FileBytes: ms.ToArray()),
                cancellationToken);

            return ToHttpResult(result);
        }).DisableAntiforgery();

        writeGroup.MapPost("/defer", async (
            DeferContractTemplateRequest? request,
            ISetupContractService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DeferContractAsync(request, cancellationToken);
            return ToHttpResult(result);
        });

        writeGroup.MapDelete("/defer", async (
            ISetupContractService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ClearDeferralAsync(cancellationToken);
            return ToHttpResult(result);
        });

        readGroup.MapGet("/{templateId:guid}/download", async (
            Guid templateId,
            HttpContext httpContext,
            ISetupContractService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DownloadVersionAsync(templateId, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
            httpContext.Response.Headers["Cache-Control"] = "no-store";
            return Results.File(
                result.Value.FileBytes,
                contentType: result.Value.ContentType,
                fileDownloadName: result.Value.FileName);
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
