using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Reviews;

namespace ZeroCoolVenue.Web.Features.Reviews;

/// <summary>
/// Moderation queue & audit API endpoints.
/// Intentionally exposes ZERO PUT/PATCH endpoints for editing customer review ratings, text, or photos.
/// </summary>
public static class ReviewModerationEndpoints
{
    public static IEndpointRouteBuilder MapReviewModerationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var readGroup = endpoints
            .MapGroup("/api/admin/reviews")
            .RequireAuthorization(AppPolicies.RequireVenueReadOnly);

        var writeGroup = endpoints
            .MapGroup("/api/admin/reviews")
            .RequireAuthorization(AppPolicies.RequireVenueAdmin);

        readGroup.MapGet(string.Empty, async (
            string? status,
            string? source,
            bool? spamOnly,
            IReviewModerationService moderationService,
            CancellationToken cancellationToken) =>
        {
            var result = await moderationService.GetModerationQueueAsync(
                new ReviewModerationFilterRequest(status, source, spamOnly ?? false),
                cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review queue lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        readGroup.MapGet("/audit", async (
            Guid? reviewId,
            int? take,
            IReviewModerationService moderationService,
            CancellationToken cancellationToken) =>
        {
            var result = await moderationService.GetReviewAuditLogAsync(reviewId, take ?? 50, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review audit log lookup failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        writeGroup.MapPost("/manual", async (
            CreateManualTestimonialRequest request,
            IReviewModerationService moderationService,
            CancellationToken cancellationToken) =>
        {
            var result = await moderationService.AddManualTestimonialAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Manual testimonial creation failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Created($"/api/admin/reviews/{result.Value!.Id}", result.Value);
        });

        writeGroup.MapPost("/{reviewId:guid}/approve", async (
            Guid reviewId,
            IReviewModerationService moderationService,
            CancellationToken cancellationToken) =>
        {
            var result = await moderationService.ApproveReviewAsync(reviewId, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review approval failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        writeGroup.MapPost("/{reviewId:guid}/reject", async (
            Guid reviewId,
            RejectReviewRequest request,
            IReviewModerationService moderationService,
            CancellationToken cancellationToken) =>
        {
            var result = await moderationService.RejectReviewAsync(reviewId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review rejection failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        writeGroup.MapPost("/{reviewId:guid}/feature", async (
            Guid reviewId,
            SetReviewFeaturedRequest request,
            IReviewModerationService moderationService,
            CancellationToken cancellationToken) =>
        {
            var result = await moderationService.SetFeaturedAsync(reviewId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review feature update failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        writeGroup.MapPost("/{reviewId:guid}/withdraw", async (
            Guid reviewId,
            WithdrawReviewRequest? request,
            IReviewModerationService moderationService,
            CancellationToken cancellationToken) =>
        {
            var result = await moderationService.WithdrawReviewAsync(reviewId, request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review withdrawal failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.Value);
        });

        writeGroup.MapDelete("/{reviewId:guid}", async (
            Guid reviewId,
            IReviewModerationService moderationService,
            CancellationToken cancellationToken) =>
        {
            var result = await moderationService.DeleteReviewAsync(reviewId, null, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Review deletion failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.NoContent();
        });

        return endpoints;
    }
}
