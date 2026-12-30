using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Reviews;

public sealed class PublicReviewsService : IPublicReviewsService
{
    private const int DefaultPageSize = 6;
    private const int MaxPageSize = 24;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;

    public PublicReviewsService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
    }

    public async Task<ReviewResult<PublicReviewsPageResponse>> GetPublicReviewsAsync(
        int page = 1,
        int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var clampedPageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        if (!_tenantContext.IsResolved || _tenantContext.IsPlatformRoot || !_tenantContext.TenantId.HasValue)
        {
            return ReviewResult.Ok(CreateDisabledResponse(clampedPageSize));
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var settings = await dbContext.VenueReviewSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);

        if (settings is null || !settings.Enabled)
        {
            return ReviewResult.Ok(CreateDisabledResponse(clampedPageSize));
        }

        // Load all approved reviews for this tenant in one query so aggregate, distribution,
        // and paginated cards are guaranteed 100% mathematically consistent.
        var approved = await dbContext.Reviews
            .AsNoTracking()
            .Include(r => r.Photos)
            .Where(r => r.TenantId == tenantId && r.Status == ReviewStatuses.Approved)
            .ToListAsync(cancellationToken);

        // Verified aggregate & distribution strictly include ONLY approved VerifiedBooking reviews
        // across ALL ratings (1-5 stars equally — zero minimum-rating suppression, manual excluded).
        var verifiedRated = approved
            .Where(r => string.Equals(r.Source, ReviewSources.VerifiedBooking, StringComparison.Ordinal)
                        && r.Rating.HasValue
                        && r.Rating.Value is >= 1 and <= 5)
            .ToList();

        PublicReviewsAggregateDto? aggregate = null;
        if (verifiedRated.Count > 0)
        {
            var avg = Math.Round(
                (decimal)verifiedRated.Average(r => r.Rating!.Value),
                2,
                MidpointRounding.AwayFromZero);

            var distribution = new List<PublicRatingBucketDto>(5);
            for (var star = 5; star >= 1; star--)
            {
                var count = verifiedRated.Count(r => r.Rating == star);
                var pct = Math.Round(count * 100m / verifiedRated.Count, 1, MidpointRounding.AwayFromZero);
                distribution.Add(new PublicRatingBucketDto(star, count, pct));
            }

            aggregate = new PublicReviewsAggregateDto(avg, verifiedRated.Count, distribution);
        }

        // Order featured first, then newest submitted first.
        var ordered = approved
            .OrderByDescending(r => r.IsFeatured)
            .ThenByDescending(r => r.SubmittedAtUtc)
            .ThenBy(r => r.Id)
            .ToList();

        var totalDisplayed = ordered.Count;
        var totalPages = totalDisplayed == 0
            ? 0
            : (int)Math.Ceiling(totalDisplayed / (double)clampedPageSize);
        var effectivePage = totalPages == 0 ? 1 : Math.Clamp(page, 1, totalPages);

        var pageItems = ordered
            .Skip((effectivePage - 1) * clampedPageSize)
            .Take(clampedPageSize)
            .Select(r => new PublicReviewCardDto(
                Id: r.Id,
                Source: r.Source,
                ManualSourceLabel: r.ManualSourceLabel,
                Rating: r.Rating,
                ReviewText: r.ReviewText,
                AuthorDisplayName: r.AuthorDisplayName,
                AuthorLocale: r.AuthorLocale,
                EventDate: r.EventDate,
                PackageName: r.PackageNameSnapshot,
                SpaceLabel: r.SpaceLabelSnapshot,
                IsFeatured: r.IsFeatured,
                SubmittedAtUtc: r.SubmittedAtUtc,
                Photos: r.Photos
                    .Where(p => p.ExifStripped)
                    .OrderBy(p => p.SortOrder)
                    .ThenBy(p => p.Id)
                    .Select(p => new ReviewPhotoDto(
                        Id: p.Id,
                        PublicUrl: p.PublicUrl,
                        ThumbnailUrl: p.ThumbnailUrl,
                        ContentType: p.ContentType,
                        FileSizeBytes: p.FileSizeBytes,
                        SortOrder: p.SortOrder,
                        ExifStripped: p.ExifStripped))
                    .ToList()))
            .ToList();

        return ReviewResult.Ok(new PublicReviewsPageResponse(
            IsEnabled: true,
            HideWhenEmpty: settings.HideWhenEmpty,
            ShowAggregateRating: settings.ShowAggregateRating,
            ShowRatingDistribution: settings.ShowRatingDistribution,
            Aggregate: aggregate,
            Items: pageItems,
            TotalDisplayedCount: totalDisplayed,
            Page: effectivePage,
            PageSize: clampedPageSize,
            TotalPages: totalPages));
    }

    private static PublicReviewsPageResponse CreateDisabledResponse(int pageSize) =>
        new(
            IsEnabled: false,
            HideWhenEmpty: true,
            ShowAggregateRating: false,
            ShowRatingDistribution: false,
            Aggregate: null,
            Items: [],
            TotalDisplayedCount: 0,
            Page: 1,
            PageSize: pageSize,
            TotalPages: 0);
}
