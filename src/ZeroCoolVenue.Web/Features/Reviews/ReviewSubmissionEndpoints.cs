using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Reviews;

namespace ZeroCoolVenue.Web.Features.Reviews;

public static class ReviewSubmissionEndpoints
{
    public static IEndpointRouteBuilder MapReviewSubmissionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup("/api/reviews")
            .AllowAnonymous();

        group.MapGet("/submit/{token}", async (
            string token,
            HttpContext httpContext,
            IReviewSubmissionService submissionService,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store, private";
            var result = await submissionService.GetFormByTokenAsync(token, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review link lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        })
        .RequireRateLimiting(ReviewRateLimitPolicies.PublicRead);

        group.MapPost("/submit/{token}", async (
            string token,
            HttpContext httpContext,
            IReviewSubmissionService submissionService,
            IOptions<ReviewPolicyOptions> policyOptions,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "no-store, private";
            var policy = policyOptions.Value;

            SubmitPublicReviewRequest? request;
            if (httpContext.Request.HasFormContentType)
            {
                var parseResult = await TryParseMultipartRequestAsync(httpContext.Request, policy, cancellationToken);
                if (!parseResult.Succeeded)
                {
                    return Results.Problem(
                        title: "Review submission failed",
                        detail: parseResult.ErrorMessage,
                        statusCode: parseResult.StatusCode);
                }

                request = parseResult.Value;
            }
            else
            {
                try
                {
                    request = await httpContext.Request.ReadFromJsonAsync<SubmitPublicReviewRequest>(cancellationToken);
                }
                catch (JsonException)
                {
                    return Results.Problem(
                        title: "Review submission failed",
                        detail: "Invalid JSON payload.",
                        statusCode: StatusCodes.Status400BadRequest);
                }
            }

            if (request is null)
            {
                return Results.Problem(
                    title: "Review submission failed",
                    detail: "Review submission payload is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
            var result = await submissionService.SubmitByTokenAsync(token, request, remoteIp, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review submission failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Json(result.Value, statusCode: result.StatusCode);
        })
        .RequireRateLimiting(ReviewRateLimitPolicies.PublicSubmit);

        return endpoints;
    }

    private static async Task<ReviewResult<SubmitPublicReviewRequest>> TryParseMultipartRequestAsync(
        HttpRequest httpRequest,
        ReviewPolicyOptions policy,
        CancellationToken cancellationToken)
    {
        var maxAllowedFiles = Math.Max(1, policy.MaxPhotosPerReview);
        var maxBytes = policy.MaxPhotoSizeBytes > 0 ? policy.MaxPhotoSizeBytes : 5L * 1024 * 1024;
        var formOptions = new FormOptions
        {
            ValueCountLimit = 64,
            MultipartBodyLengthLimit = ((maxAllowedFiles + 1L) * maxBytes) + (256 * 1024)
        };

        IFormCollection form;
        try
        {
            form = await httpRequest.ReadFormAsync(formOptions, cancellationToken);
        }
        catch (InvalidDataException)
        {
            return ReviewResult.Fail<SubmitPublicReviewRequest>(
                StatusCodes.Status400BadRequest,
                "Multipart review payload is invalid or exceeds the allowed upload size.");
        }

        if (!int.TryParse(form["rating"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rating))
        {
            rating = 0;
        }

        var reviewText = form["reviewText"].ToString();
        var authorDisplayMode = form["authorDisplayMode"].ToString();
        var consentRaw = form["consentAccepted"].ToString();
        var consentAccepted = string.Equals(consentRaw, "true", StringComparison.OrdinalIgnoreCase)
                              || string.Equals(consentRaw, "on", StringComparison.OrdinalIgnoreCase)
                              || string.Equals(consentRaw, "1", StringComparison.Ordinal);

        var authorLocale = NormalizeOptional(form["authorLocale"].ToString());
        var websiteHoneypot = NormalizeOptional(form["websiteHoneypot"].ToString());
        var captchaToken = NormalizeOptional(form["captchaToken"].ToString());

        var photoFiles = form.Files.GetFiles("photos");
        if (photoFiles.Count == 0 && form.Files.Count > 0)
        {
            photoFiles = form.Files;
        }

        if (photoFiles.Count > maxAllowedFiles)
        {
            return ReviewResult.Fail<SubmitPublicReviewRequest>(
                StatusCodes.Status400BadRequest,
                $"You can attach up to {maxAllowedFiles} photos per review.");
        }

        var photos = new List<ReviewPhotoUploadInput>(photoFiles.Count);

        foreach (var file in photoFiles)
        {
            if (file.Length <= 0)
            {
                return ReviewResult.Fail<SubmitPublicReviewRequest>(
                    StatusCodes.Status400BadRequest,
                    "Uploaded photo cannot be empty.");
            }

            if (file.Length > maxBytes)
            {
                var maxMb = Math.Max(1, (int)Math.Ceiling(maxBytes / (1024.0 * 1024.0)));
                return ReviewResult.Fail<SubmitPublicReviewRequest>(
                    StatusCodes.Status400BadRequest,
                    $"Each photo must be {maxMb} MB or smaller.");
            }

            var bytes = await ReadBoundedBytesAsync(file, maxBytes, cancellationToken);
            if (bytes is null)
            {
                var maxMb = Math.Max(1, (int)Math.Ceiling(maxBytes / (1024.0 * 1024.0)));
                return ReviewResult.Fail<SubmitPublicReviewRequest>(
                    StatusCodes.Status400BadRequest,
                    $"Each photo must be {maxMb} MB or smaller.");
            }

            photos.Add(new ReviewPhotoUploadInput(
                FileName: file.FileName,
                ContentType: file.ContentType ?? string.Empty,
                Content: bytes));
        }

        return ReviewResult.Ok(new SubmitPublicReviewRequest(
            Rating: rating,
            ReviewText: reviewText,
            AuthorDisplayMode: authorDisplayMode,
            ConsentAccepted: consentAccepted,
            AuthorLocale: authorLocale,
            WebsiteHoneypot: websiteHoneypot,
            CaptchaToken: captchaToken,
            Photos: photos));
    }

    private static async Task<byte[]?> ReadBoundedBytesAsync(
        IFormFile file,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        await using var source = file.OpenReadStream();
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        long total = 0;

        while (true)
        {
            var read = await source.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
