using System.Globalization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Vendors;

public static class VendorComplianceEndpoints
{
    public static IEndpointRouteBuilder MapVendorComplianceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var vendorGroup = endpoints.MapGroup("/api/vendor")
            .RequireAuthorization(AppPolicies.RequireVendor);

        vendorGroup.MapGet("/compliance", async (
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetMyComplianceOverviewAsync(cancellationToken);
            return ToHttpResult(result);
        });

        vendorGroup.MapPost("/documents", async (
            HttpRequest httpRequest,
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var parsed = await ParseUploadFormAsync(httpRequest, cancellationToken);
            if (!parsed.Succeeded)
            {
                return Results.Problem(detail: parsed.ErrorMessage, statusCode: parsed.StatusCode);
            }

            var result = await service.UploadMyDocumentAsync(parsed.Value!, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/vendor-documents/{result.Value!.Id}/download", result.Value);
        }).DisableAntiforgery();

        vendorGroup.MapPost("/roster", async (
            UpsertVendorRosterPersonRequest request,
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AddMyRosterPersonAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/vendor/roster/{result.Value!.Id}", result.Value);
        });

        // Authorized private compliance document download (owning Vendor OR VenueAdmin for resolved tenant)
        endpoints.MapGet("/api/vendor-documents/{documentId:guid}/download", async (
            Guid documentId,
            HttpContext httpContext,
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.DownloadDocumentAsync(documentId, cancellationToken);
            if (!result.Succeeded || result.Value is null)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
            httpContext.Response.Headers["Cache-Control"] = "no-store";
            return Results.File(
                result.Value.FileBytes,
                contentType: result.Value.ContentType,
                fileDownloadName: result.Value.OriginalFileName);
        }).RequireAuthorization();

        var readAdminGroup = endpoints.MapGroup("/api/admin")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var adminGroup = endpoints.MapGroup("/api/admin")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readAdminGroup.MapGet("/vendors/compliance", async (
            Guid? venueVendorId,
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetAdminComplianceOverviewAsync(venueVendorId, cancellationToken);
            return ToHttpResult(result);
        });

        readAdminGroup.MapGet("/vendors/compliance/upcoming", async (
            bool? incompleteOnly,
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GetUpcomingIncompleteEventsAsync(incompleteOnly ?? false, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/vendors/compliance/send-reminders", async (
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SendDueRemindersForCurrentTenantAsync(cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/vendors/{venueVendorId:guid}/documents", async (
            Guid venueVendorId,
            HttpRequest httpRequest,
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var parsed = await ParseUploadFormAsync(httpRequest, cancellationToken);
            if (!parsed.Succeeded)
            {
                return Results.Problem(detail: parsed.ErrorMessage, statusCode: parsed.StatusCode);
            }

            var result = await service.UploadDocumentAsAdminAsync(venueVendorId, parsed.Value!, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/vendor-documents/{result.Value!.Id}/download", result.Value);
        }).DisableAntiforgery();

        adminGroup.MapPost("/vendor-documents/{documentId:guid}/verify", async (
            Guid documentId,
            VerifyVendorDocumentRequest request,
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.VerifyDocumentAsAdminAsync(documentId, request, cancellationToken);
            return ToHttpResult(result);
        });

        adminGroup.MapPost("/vendors/{venueVendorId:guid}/roster", async (
            Guid venueVendorId,
            UpsertVendorRosterPersonRequest request,
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AddRosterPersonAsAdminAsync(venueVendorId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/vendors/{venueVendorId}/roster/{result.Value!.Id}", result.Value);
        });

        adminGroup.MapPost("/vendors/{venueVendorId:guid}/roster/{personId:guid}/verify", async (
            Guid venueVendorId,
            Guid personId,
            VerifyRosterPersonRequest request,
            IVendorComplianceService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.VerifyRosterPersonAsAdminAsync(venueVendorId, personId, request, cancellationToken);
            return ToHttpResult(result);
        });

        return endpoints;
    }

    private static async Task<VendorResult<UploadVendorDocumentRequest>> ParseUploadFormAsync(
        HttpRequest httpRequest,
        CancellationToken cancellationToken)
    {
        if (!httpRequest.HasFormContentType)
        {
            return VendorResult.Fail<UploadVendorDocumentRequest>(
                StatusCodes.Status400BadRequest,
                "Expected multipart/form-data document upload.");
        }

        var form = await httpRequest.ReadFormAsync(cancellationToken);
        var file = form.Files.GetFile("file") ?? (form.Files.Count > 0 ? form.Files[0] : null);
        if (file is null || file.Length == 0)
        {
            return VendorResult.Fail<UploadVendorDocumentRequest>(
                StatusCodes.Status400BadRequest,
                "A compliance document file is required.");
        }

        if (file.Length > VendorDocumentComplianceEvaluator.MaxDocumentBytes)
        {
            return VendorResult.Fail<UploadVendorDocumentRequest>(
                StatusCodes.Status400BadRequest,
                "Compliance document exceeds the 10 MB size limit.");
        }

        await using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms, cancellationToken);

        var documentType = form["documentType"].ToString();
        if (string.IsNullOrWhiteSpace(documentType))
        {
            documentType = VendorDocumentTypes.CertificateOfInsurance;
        }

        var customLabel = form["customTypeLabel"].ToString();
        Guid? rosterPersonId = Guid.TryParse(form["vendorRosterPersonId"].ToString(), out var parsedId)
            ? parsedId
            : null;
        DateOnly? expiresOn = DateOnly.TryParseExact(
            form["expiresOn"].ToString(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsedDate)
            ? parsedDate
            : null;

        return VendorResult.Ok(new UploadVendorDocumentRequest(
            DocumentType: documentType,
            CustomTypeLabel: string.IsNullOrWhiteSpace(customLabel) ? null : customLabel,
            VendorRosterPersonId: rosterPersonId,
            ExpiresOn: expiresOn,
            OriginalFileName: file.FileName,
            ContentType: file.ContentType ?? "application/octet-stream",
            FileBytes: ms.ToArray()));
    }

    private static IResult ToHttpResult<T>(VendorResult<T> result) =>
        result.Succeeded
            ? Results.Ok(result.Value)
            : Results.Problem(detail: result.ErrorMessage, statusCode: result.StatusCode);
}
