using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.Reviews;

/// <summary>
/// Purges expired/unsubmitted review requests and rejected reviews (including stored photo blobs)
/// older than <see cref="ReviewPolicyOptions.RetentionMonths"/> (default 12 months).
/// Approved reviews and customer opt-out records are strictly retained indefinitely.
/// </summary>
public sealed class ReviewRetentionService : IReviewRetentionService
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly IReviewPhotoStorageService _photoStorageService;
    private readonly ReviewPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;

    public ReviewRetentionService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        IReviewPhotoStorageService photoStorageService,
        IOptions<ReviewPolicyOptions> policyOptions,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(photoStorageService);
        ArgumentNullException.ThrowIfNull(policyOptions);

        _dbContextFactory = dbContextFactory;
        _photoStorageService = photoStorageService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ReviewRetentionPurgeResult> PurgeExpiredRecordsAsync(
        ReviewRetentionPurgeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var dryRun = options?.DryRun ?? false;
        var retentionMonths = Math.Max(1, _policyOptions.RetentionMonths);
        var utcNow = _timeProvider.GetUtcNow();
        var cutoffUtc = utcNow.AddMonths(-retentionMonths);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        // Protect any request referenced by a non-rejected review (e.g., Approved, Pending, Withdrawn).
        var protectedRequestIds = (await dbContext.Reviews
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.ReviewRequestId != null && r.Status != ReviewStatuses.Rejected)
                .Select(r => r.ReviewRequestId!.Value)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var candidateRequests = await dbContext.ReviewRequests
            .IgnoreQueryFilters()
            .Where(r => r.SubmittedAtUtc == null && r.Status != ReviewRequestStatuses.Submitted)
            .ToListAsync(cancellationToken);

        var eligibleRequests = candidateRequests
            .Where(r => !protectedRequestIds.Contains(r.Id))
            .Where(r =>
            {
                var referenceTimestamp = r.ExpiresAtUtc
                    ?? (r.UpdatedAtUtc != default ? r.UpdatedAtUtc : r.CreatedAtUtc);
                return referenceTimestamp < cutoffUtc;
            })
            .ToList();

        // Only Rejected reviews are eligible for retention purge; Approved reviews and ReviewOptOut rows are never purged.
        var candidateRejectedReviews = await dbContext.Reviews
            .IgnoreQueryFilters()
            .Include(r => r.Photos)
            .Where(r => r.Status == ReviewStatuses.Rejected)
            .ToListAsync(cancellationToken);

        var eligibleRejectedReviews = candidateRejectedReviews
            .Where(r =>
            {
                var referenceTimestamp = r.ModeratedAtUtc
                    ?? (r.UpdatedAtUtc != default ? r.UpdatedAtUtc : r.CreatedAtUtc);
                return referenceTimestamp < cutoffUtc;
            })
            .ToList();

        var affectedTenantIds = eligibleRequests
            .Select(r => r.TenantId)
            .Concat(eligibleRejectedReviews.Select(r => r.TenantId))
            .Distinct()
            .ToList();

        var totalPhotoCount = eligibleRejectedReviews.Sum(r => r.Photos.Count);

        if (affectedTenantIds.Count == 0 || dryRun)
        {
            return new ReviewRetentionPurgeResult(
                DryRun: dryRun,
                CutoffUtc: cutoffUtc,
                RetentionMonths: retentionMonths,
                TenantsAffected: affectedTenantIds.Count,
                PurgedRequestCount: eligibleRequests.Count,
                PurgedRejectedReviewCount: eligibleRejectedReviews.Count,
                DeletedPhotoBlobCount: totalPhotoCount);
        }

        var tenantsById = await dbContext.Tenants
            .AsNoTracking()
            .Where(t => affectedTenantIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, cancellationToken);

        var requestsByTenant = eligibleRequests.ToLookup(r => r.TenantId);
        var rejectedByTenant = eligibleRejectedReviews.ToLookup(r => r.TenantId);
        var photoBlobsByTenant = new Dictionary<Guid, List<ReviewPhotoBlobRef>>();

        foreach (var tenantId in affectedTenantIds)
        {
            var tenantRequests = requestsByTenant[tenantId].ToList();
            var tenantRejected = rejectedByTenant[tenantId].ToList();
            var tenantPhotos = tenantRejected.SelectMany(r => r.Photos).ToList();

            if (tenantPhotos.Count > 0)
            {
                photoBlobsByTenant[tenantId] = tenantPhotos
                    .Select(p => new ReviewPhotoBlobRef(p.StorageKey, p.ThumbnailStorageKey))
                    .ToList();
            }

            var metadataJson = JsonSerializer.Serialize(new
            {
                purgedRequestCount = tenantRequests.Count,
                purgedRejectedReviewCount = tenantRejected.Count,
                deletedPhotoCount = tenantPhotos.Count,
                retentionMonths,
                cutoffUtc
            });

            dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ActorUserId = null,
                ActorRole = "System",
                Action = ReviewAuditActions.RetentionPurged,
                Summary = $"Purged {tenantRequests.Count} expired/unsubmitted review request(s) and {tenantRejected.Count} rejected review(s) ({tenantPhotos.Count} photo(s)) older than {retentionMonths} month(s).",
                MetadataJson = metadataJson,
                CreatedAtUtc = utcNow
            });
        }

        var allEligiblePhotos = eligibleRejectedReviews.SelectMany(r => r.Photos).ToList();
        if (allEligiblePhotos.Count > 0)
        {
            dbContext.ReviewPhotos.RemoveRange(allEligiblePhotos);
        }

        if (eligibleRejectedReviews.Count > 0)
        {
            dbContext.Reviews.RemoveRange(eligibleRejectedReviews);
        }

        if (eligibleRequests.Count > 0)
        {
            dbContext.ReviewRequests.RemoveRange(eligibleRequests);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        foreach (var (tenantId, blobs) in photoBlobsByTenant)
        {
            tenantsById.TryGetValue(tenantId, out var tenant);
            await _photoStorageService.DeletePhotoBlobsAsync(tenant, blobs, cancellationToken);
        }

        return new ReviewRetentionPurgeResult(
            DryRun: false,
            CutoffUtc: cutoffUtc,
            RetentionMonths: retentionMonths,
            TenantsAffected: affectedTenantIds.Count,
            PurgedRequestCount: eligibleRequests.Count,
            PurgedRejectedReviewCount: eligibleRejectedReviews.Count,
            DeletedPhotoBlobCount: totalPhotoCount);
    }
}
