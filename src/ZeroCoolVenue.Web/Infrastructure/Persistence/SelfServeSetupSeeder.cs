using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public static class SelfServeSetupSeeder
{
    private sealed record StepSeed(
        string StepKey,
        string TitleKey,
        string DescriptionKey,
        int EstimatedMinutes,
        string Classification,
        int SortOrder,
        string DependencyFeature);

    private static readonly IReadOnlyList<StepSeed> DefaultSteps =
    [
        new(SetupStepKeys.VenueBasics, "setup.step.venue_basics.title", "setup.step.venue_basics.description", 5, SetupStepClassifications.Required, 10, SetupDependencyFeatures.None),
        new(SetupStepKeys.StartingDesign, "setup.step.starting_design.title", "setup.step.starting_design.description", 5, SetupStepClassifications.Required, 20, SetupDependencyFeatures.Presets),
        new(SetupStepKeys.PhotosHero, "setup.step.photos_hero.title", "setup.step.photos_hero.description", 5, SetupStepClassifications.Required, 30, SetupDependencyFeatures.None),
        new(SetupStepKeys.PhotosGallery, "setup.step.photos_gallery.title", "setup.step.photos_gallery.description", 10, SetupStepClassifications.Recommended, 35, SetupDependencyFeatures.None),
        new(SetupStepKeys.PhotosLogo, "setup.step.photos_logo.title", "setup.step.photos_logo.description", 3, SetupStepClassifications.Optional, 38, SetupDependencyFeatures.None),
        new(SetupStepKeys.Packages, "setup.step.packages.title", "setup.step.packages.description", 10, SetupStepClassifications.Required, 40, SetupDependencyFeatures.None),
        new(SetupStepKeys.AddOns, "setup.step.addons.title", "setup.step.addons.description", 5, SetupStepClassifications.Recommended, 50, SetupDependencyFeatures.None),
        new(SetupStepKeys.Contract, "setup.step.contract.title", "setup.step.contract.description", 5, SetupStepClassifications.Recommended, 60, SetupDependencyFeatures.None),
        new(SetupStepKeys.Vendors, "setup.step.vendors.title", "setup.step.vendors.description", 10, SetupStepClassifications.Recommended, 70, SetupDependencyFeatures.Marketplace),
        new(SetupStepKeys.Languages, "setup.step.languages.title", "setup.step.languages.description", 10, SetupStepClassifications.Recommended, 80, SetupDependencyFeatures.None),
        new(SetupStepKeys.Payments, "setup.step.payments.title", "setup.step.payments.description", 10, SetupStepClassifications.Required, 90, SetupDependencyFeatures.None),
        new(SetupStepKeys.ReviewGoLive, "setup.step.review_go_live.title", "setup.step.review_go_live.description", 5, SetupStepClassifications.Required, 100, SetupDependencyFeatures.None)
    ];

    public static async Task<int> SeedDefaultStepDefinitionsAsync(
        AppDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var existingKeys = await dbContext.SetupStepDefinitions
            .AsNoTracking()
            .Select(d => d.StepKey)
            .ToListAsync(cancellationToken);

        var existingSet = new HashSet<string>(existingKeys, StringComparer.OrdinalIgnoreCase);
        var nowUtc = timeProvider.GetUtcNow();
        var added = 0;

        foreach (var seed in DefaultSteps)
        {
            if (existingSet.Contains(seed.StepKey))
            {
                continue;
            }

            dbContext.SetupStepDefinitions.Add(new SetupStepDefinition
            {
                Id = Guid.NewGuid(),
                StepKey = seed.StepKey,
                TitleKey = seed.TitleKey,
                DescriptionKey = seed.DescriptionKey,
                EstimatedMinutes = seed.EstimatedMinutes,
                Classification = seed.Classification,
                SortOrder = seed.SortOrder,
                DependencyFeature = seed.DependencyFeature,
                IsActive = true,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            });
            added++;
        }

        if (added > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return added;
    }

    public static async Task<int> BackfillExistingLiveVenuesAsync(
        AppDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var existingTenantIds = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(p => p.TenantId)
            .ToListAsync(cancellationToken);

        var existingSet = new HashSet<Guid>(existingTenantIds);

        var liveTenants = await dbContext.Tenants
            .AsNoTracking()
            .Where(t => t.IsSitePublished)
            .Select(t => new { t.Id, t.CreatedAtUtc, t.SitePublishedAtUtc })
            .ToListAsync(cancellationToken);

        var nowUtc = timeProvider.GetUtcNow();
        var added = 0;

        foreach (var tenant in liveTenants)
        {
            if (existingSet.Contains(tenant.Id))
            {
                continue;
            }

            var goLiveUtc = tenant.SitePublishedAtUtc ?? tenant.CreatedAtUtc;
            dbContext.VenueSetupProgress.Add(new VenueSetupProgress
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                State = SetupProgressStates.Live,
                ProgressPercent = 100,
                HasActiveDoneForYou = false,
                GateModeApplied = GoLiveGateModes.AutoApprove,
                StartedAtUtc = tenant.CreatedAtUtc,
                LastActivityAtUtc = goLiveUtc,
                GoLiveAtUtc = goLiveUtc,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            });
            added++;
        }

        if (added > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return added;
    }
}
