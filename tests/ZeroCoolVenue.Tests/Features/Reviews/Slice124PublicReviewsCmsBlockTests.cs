using Bunit;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Cms.Blocks;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Reviews;

public sealed class Slice124PublicReviewsCmsBlockTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DisabledVenue_ReturnsIsEnabledFalse_WithZeroReviewsAndNullAggregate()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Oasis Grand Hall", FixedNow));
            setupDb.VenueReviewSettings.Add(CreateSettings(venueId, enabled: false, hideWhenEmpty: true, FixedNow));
            setupDb.Reviews.Add(CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Approved, 5, "Great!", FixedNow));
            await setupDb.SaveChangesAsync();
        }

        var tenantContext = CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall");
        var service = new PublicReviewsService(new SqliteDbContextFactory(options, tenantContext), tenantContext);

        // Act
        var result = await service.GetPublicReviewsAsync();

        // Assert
        result.Succeeded.Should().BeTrue();
        result.Value!.IsEnabled.Should().BeFalse();
        result.Value.Aggregate.Should().BeNull();
        result.Value.Items.Should().BeEmpty();
        result.Value.TotalDisplayedCount.Should().Be(0);
    }

    [Fact]
    public async Task EnabledVenue_ComputesConsistentVerifiedAggregateIncludingOneStar_ExcludesManualAndPending_AndPaginatesFeaturedFirst()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var featuredVerified = CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Approved, 4, "Featured review.", FixedNow.AddDays(-5), isFeatured: true);
        var recentOneStarVerified = CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Approved, 1, "Honest 1-star feedback.", FixedNow.AddHours(-1));
        var manualTestimonial = CreateReview(venueId, ReviewSources.Manual, ReviewStatuses.Approved, 5, "External Google quote.", FixedNow.AddDays(-2), manualSource: ManualTestimonialSources.Google);
        var pendingReview = CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Pending, 5, "Still pending.", FixedNow);
        var rejectedReview = CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Rejected, 5, "Rejected.", FixedNow);

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Oasis Grand Hall", FixedNow));
            setupDb.VenueReviewSettings.Add(CreateSettings(venueId, enabled: true, hideWhenEmpty: true, FixedNow));
            setupDb.Reviews.AddRange(featuredVerified, recentOneStarVerified, manualTestimonial, pendingReview, rejectedReview);
            await setupDb.SaveChangesAsync();
        }

        var tenantContext = CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall");
        var service = new PublicReviewsService(new SqliteDbContextFactory(options, tenantContext), tenantContext);

        // Act
        var page1 = await service.GetPublicReviewsAsync(page: 1, pageSize: 2);
        var page2 = await service.GetPublicReviewsAsync(page: 2, pageSize: 2);

        // Assert - Verified aggregate includes 4-star + 1-star = 2.5 avg (strictly excludes Manual 5-star, Pending, Rejected)
        page1.Succeeded.Should().BeTrue();
        var p1 = page1.Value!;
        p1.IsEnabled.Should().BeTrue();
        p1.Aggregate.Should().NotBeNull();
        p1.Aggregate!.VerifiedReviewCount.Should().Be(2);
        p1.Aggregate.AverageRating.Should().Be(2.5m);
        p1.Aggregate.Distribution.Should().HaveCount(5);
        p1.Aggregate.Distribution.Sum(b => b.Count).Should().Be(2);
        p1.Aggregate.Distribution.Single(b => b.Stars == 4).Count.Should().Be(1);
        p1.Aggregate.Distribution.Single(b => b.Stars == 1).Count.Should().Be(1);

        // Featured first, then newest submitted first across pages
        p1.TotalDisplayedCount.Should().Be(3);
        p1.TotalPages.Should().Be(2);
        p1.Items.Select(i => i.Id).Should().Equal(featuredVerified.Id, recentOneStarVerified.Id);

        page2.Value!.Items.Select(i => i.Id).Should().Equal(manualTestimonial.Id);
    }

    [Fact]
    public void CmsReviewsBlock_RespectsHideWhenEmpty_AndNeverShowsZeroPointZeroAggregate()
    {
        var block = new CmsBlockDto("rev-1", CmsBlockTypes.Reviews, 0);

        // 1. HideWhenEmpty = true -> renders nothing
        using (var hiddenCtx = new TestContext())
        {
            var svc = Substitute.For<IPublicReviewsService>();
            svc.GetPublicReviewsAsync(1, 6, Arg.Any<CancellationToken>())
                .Returns(ReviewResult.Ok(new PublicReviewsPageResponse(
                    IsEnabled: true,
                    HideWhenEmpty: true,
                    ShowAggregateRating: true,
                    ShowRatingDistribution: true,
                    Aggregate: null,
                    Items: [],
                    TotalDisplayedCount: 0,
                    Page: 1,
                    PageSize: 6,
                    TotalPages: 0)));
            hiddenCtx.Services.AddSingleton(svc);

            var hiddenCut = hiddenCtx.RenderComponent<CmsReviewsBlock>(p => p.Add(x => x.Block, block));
            hiddenCut.FindAll("[data-testid='cms-block-reviews']").Should().BeEmpty();
        }

        // 2. HideWhenEmpty = false -> renders honest empty state with zero stars and zero 0.0 aggregate
        using (var emptyCtx = new TestContext())
        {
            var svc = Substitute.For<IPublicReviewsService>();
            svc.GetPublicReviewsAsync(1, 6, Arg.Any<CancellationToken>())
                .Returns(ReviewResult.Ok(new PublicReviewsPageResponse(
                    IsEnabled: true,
                    HideWhenEmpty: false,
                    ShowAggregateRating: true,
                    ShowRatingDistribution: true,
                    Aggregate: null,
                    Items: [],
                    TotalDisplayedCount: 0,
                    Page: 1,
                    PageSize: 6,
                    TotalPages: 0)));
            emptyCtx.Services.AddSingleton(svc);

            var emptyCut = emptyCtx.RenderComponent<CmsReviewsBlock>(p => p.Add(x => x.Block, block));
            emptyCut.Find("[data-testid='cms-reviews-empty']").Should().NotBeNull();
            emptyCut.FindAll("[data-testid='cms-reviews-aggregate']").Should().BeEmpty();
            emptyCut.Markup.Should().NotContain("0.0");
        }
    }

    [Fact]
    public void CmsReviewsBlock_RendersLocalizedSpanishChrome_VerbatimLangTaggedText_BadgesAndPagination()
    {
        using var ctx = new TestContext();

        var langContext = Substitute.For<ILanguageContext>();
        langContext.CurrentCultureCode.Returns("es-US");

        var verifiedId = Guid.NewGuid();
        var manualId = Guid.NewGuid();
        var page2Id = Guid.NewGuid();

        var aggregate = new PublicReviewsAggregateDto(
            AverageRating: 4.5m,
            VerifiedReviewCount: 2,
            Distribution:
            [
                new(5, 1, 50m),
                new(4, 1, 50m),
                new(3, 0, 0m),
                new(2, 0, 0m),
                new(1, 0, 0m)
            ]);

        var page1Response = new PublicReviewsPageResponse(
            IsEnabled: true,
            HideWhenEmpty: true,
            ShowAggregateRating: true,
            ShowRatingDistribution: true,
            Aggregate: aggregate,
            Items:
            [
                new PublicReviewCardDto(verifiedId, ReviewSources.VerifiedBooking, null, 5, "Unforgettable English wedding review!", "Maria G.", "en-US", new DateOnly(2026, 10, 12), "Diamond Package", "Grand Ballroom", true, FixedNow),
                new PublicReviewCardDto(manualId, ReviewSources.Manual, ManualTestimonialSources.Google, 5, "Wonderful venue staff!", "Carlos R.", "en-US", new DateOnly(2026, 9, 5), null, null, false, FixedNow.AddDays(-1))
            ],
            TotalDisplayedCount: 3,
            Page: 1,
            PageSize: 6,
            TotalPages: 2);

        var page2Response = page1Response with
        {
            Page = 2,
            Items =
            [
                new PublicReviewCardDto(page2Id, ReviewSources.VerifiedBooking, null, 4, "Second page review.", "Ana M.", "es-US", new DateOnly(2026, 8, 2), "Gold Package", null, false, FixedNow.AddDays(-3))
            ]
        };

        var svc = Substitute.For<IPublicReviewsService>();
        svc.GetPublicReviewsAsync(1, 6, Arg.Any<CancellationToken>()).Returns(ReviewResult.Ok(page1Response));
        svc.GetPublicReviewsAsync(2, 6, Arg.Any<CancellationToken>()).Returns(ReviewResult.Ok(page2Response));

        ctx.Services.AddSingleton(langContext);
        ctx.Services.AddSingleton(svc);

        var blocks = new List<CmsBlockDto>
        {
            new("rev-block-1", CmsBlockTypes.Reviews, 0)
        };

        // Act
        var cut = ctx.RenderComponent<CmsBlockRenderer>(p => p.Add(x => x.Blocks, blocks));

        // Assert - Spanish chrome, verbatim English text with lang="en-US", verified vs manual badge distinction
        cut.Find("[data-testid='cms-reviews-aggregate']").TextContent.Should().Contain("4.5").And.Contain("2 reseñas verificadas");
        var verifiedCard = cut.Find($"[data-testid='cms-review-card-{verifiedId}']");
        verifiedCard.QuerySelector("[data-testid='cms-review-verified-badge']")!.TextContent.Trim().Should().Be("Reserva verificada");
        verifiedCard.QuerySelector("[data-testid='cms-review-manual-source']").Should().BeNull();
        var quote = verifiedCard.QuerySelector("blockquote")!;
        quote.GetAttribute("lang").Should().Be("en-US");
        quote.TextContent.Should().Be("Unforgettable English wedding review!");

        var manualCard = cut.Find($"[data-testid='cms-review-card-{manualId}']");
        manualCard.QuerySelector("[data-testid='cms-review-verified-badge']").Should().BeNull();
        manualCard.QuerySelector("[data-testid='cms-review-manual-source']")!.TextContent.Should().Contain("Fuente: Google");

        // Pagination clicks through to page 2
        cut.Find("[data-testid='cms-reviews-next']").Click();
        svc.Received(1).GetPublicReviewsAsync(2, 6, Arg.Any<CancellationToken>());
        cut.Find($"[data-testid='cms-review-card-{page2Id}']").Should().NotBeNull();
    }

    [Fact]
    public void TestimonialsPreset_UsesLiveReviewsBlock_WithZeroFakeHardcodedReviews()
    {
        var preset = CmsPresetPageCatalog.All.Single(p => p.Key == "testimonials");

        preset.Blocks.Should().Contain(b => b.Type == CmsBlockTypes.Reviews);
        preset.Blocks.Should().NotContain(b => b.Type == CmsBlockTypes.FeatureCards);
        preset.Blocks.SelectMany(b => b.Items ?? []).Should().BeEmpty();
    }

    private static TenantContext CreateTenantContext(Guid tenantId, string slug, string name)
    {
        var ctx = new TenantContext();
        ctx.SetTenant(new ResolvedTenant(
            tenantId,
            slug,
            name,
            "America/Chicago",
            true,
            new TenantThemeSnapshot(name, "Tagline", "#093d2f", "#faf7f2", "#a98754", "#141414", "serif", "sans-serif")));
        return ctx;
    }

    private static Tenant CreateTenant(Guid id, string slug, string name, DateTimeOffset now) =>
        new()
        {
            Id = id,
            Slug = slug,
            Name = name,
            IsActive = true,
            IsSitePublished = true,
            TimeZoneId = "America/Chicago",
            MaxAdminSeats = 5,
            CreatedAtUtc = now
        };

    private static VenueReviewSettings CreateSettings(Guid tenantId, bool enabled, bool hideWhenEmpty, DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Enabled = enabled,
            HideWhenEmpty = hideWhenEmpty,
            ShowAggregateRating = true,
            ShowRatingDistribution = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

    private static Review CreateReview(
        Guid tenantId,
        string source,
        string status,
        int? rating,
        string text,
        DateTimeOffset submittedAtUtc,
        bool isFeatured = false,
        string? manualSource = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SubjectType = ReviewSubjectTypes.Venue,
            SubjectId = tenantId,
            Source = source,
            ManualSourceLabel = manualSource,
            ManualPermissionAttested = string.Equals(source, ReviewSources.Manual, StringComparison.Ordinal),
            Rating = rating,
            ReviewText = text,
            AuthorDisplayName = "Guest Name",
            AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
            AuthorLocale = "en-US",
            EventDate = new DateOnly(2026, 11, 15),
            PackageNameSnapshot = "Gold Package",
            Status = status,
            IsFeatured = isFeatured,
            ConsentedAtUtc = submittedAtUtc,
            SubmittedAtUtc = submittedAtUtc,
            CreatedAtUtc = submittedAtUtc,
            UpdatedAtUtc = submittedAtUtc
        };

    private sealed class SqliteDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);
    }
}
