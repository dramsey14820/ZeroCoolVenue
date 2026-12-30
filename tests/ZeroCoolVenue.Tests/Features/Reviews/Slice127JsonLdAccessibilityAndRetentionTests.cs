using System.Globalization;
using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Cms.Blocks;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Reviews;

public sealed class Slice127JsonLdAccessibilityAndRetentionTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StorefrontSeoHead_WithVerifiedAndManualReviews_EmitsMatchingAggregateRatingAndVerifiedReviewsOnly()
    {
        using var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var profile = CreateProfile();
        var reviewsData = new PublicReviewsPageResponse(
            IsEnabled: true,
            HideWhenEmpty: true,
            ShowAggregateRating: true,
            ShowRatingDistribution: true,
            Aggregate: new PublicReviewsAggregateDto(
                AverageRating: 4.0m,
                VerifiedReviewCount: 2,
                Distribution:
                [
                    new PublicRatingBucketDto(5, 1, 50m),
                    new PublicRatingBucketDto(4, 0, 0m),
                    new PublicRatingBucketDto(3, 1, 50m),
                    new PublicRatingBucketDto(2, 0, 0m),
                    new PublicRatingBucketDto(1, 0, 0m)
                ]),
            Items:
            [
                new PublicReviewCardDto(
                    Id: Guid.NewGuid(),
                    Source: ReviewSources.VerifiedBooking,
                    ManualSourceLabel: null,
                    Rating: 5,
                    ReviewText: "Incredible venue </script><script>alert(1)</script>!",
                    AuthorDisplayName: "Ana R.",
                    AuthorLocale: "en-US",
                    EventDate: new DateOnly(2026, 10, 12),
                    PackageName: "Grand Gala",
                    SpaceLabel: "Main Ballroom",
                    IsFeatured: true,
                    SubmittedAtUtc: new DateTimeOffset(2026, 10, 15, 14, 0, 0, TimeSpan.Zero)),
                new PublicReviewCardDto(
                    Id: Guid.NewGuid(),
                    Source: ReviewSources.Manual,
                    ManualSourceLabel: ManualTestimonialSources.Google,
                    Rating: 5,
                    ReviewText: "External Google testimonial that must NOT appear in JSON-LD.",
                    AuthorDisplayName: "Manual Guest",
                    AuthorLocale: "en-US",
                    EventDate: null,
                    PackageName: null,
                    SpaceLabel: null,
                    IsFeatured: true,
                    SubmittedAtUtc: new DateTimeOffset(2026, 10, 14, 10, 0, 0, TimeSpan.Zero)),
                new PublicReviewCardDto(
                    Id: Guid.NewGuid(),
                    Source: ReviewSources.VerifiedBooking,
                    ManualSourceLabel: null,
                    Rating: 3,
                    ReviewText: "Good hall, parking was tight.",
                    AuthorDisplayName: "Carlos M.",
                    AuthorLocale: "es-US",
                    EventDate: new DateOnly(2026, 10, 1),
                    PackageName: "Reception",
                    SpaceLabel: "Main Ballroom",
                    IsFeatured: false,
                    SubmittedAtUtc: new DateTimeOffset(2026, 10, 5, 18, 0, 0, TimeSpan.Zero))
            ],
            TotalDisplayedCount: 3,
            Page: 1,
            PageSize: 6,
            TotalPages: 1);

        var cut = ctx.Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<StorefrontSeoHead>(1);
            builder.AddAttribute(2, nameof(StorefrontSeoHead.Title), "Reviews | Oasis Grand Hall");
            builder.AddAttribute(3, nameof(StorefrontSeoHead.Description), "Verified client reviews.");
            builder.AddAttribute(4, nameof(StorefrontSeoHead.CanonicalPath), "/testimonials");
            builder.AddAttribute(5, nameof(StorefrontSeoHead.VenueProfile), profile);
            builder.AddAttribute(6, nameof(StorefrontSeoHead.IncludeEventVenueJsonLd), true);
            builder.AddAttribute(7, nameof(StorefrontSeoHead.ReviewsStructuredData), reviewsData);
            builder.CloseComponent();
        });

        var scriptText = cut.Find("script[type='application/ld+json']").TextContent;
        scriptText.Should().NotContain("</script>");

        using var doc = JsonDocument.Parse(scriptText);
        var root = doc.RootElement;
        root.GetProperty("@type").GetString().Should().Be("EventVenue");

        var aggregate = root.GetProperty("aggregateRating");
        aggregate.GetProperty("@type").GetString().Should().Be("AggregateRating");
        aggregate.GetProperty("ratingValue").GetDecimal().Should().Be(4.0m);
        aggregate.GetProperty("reviewCount").GetInt32().Should().Be(2);
        aggregate.GetProperty("bestRating").GetInt32().Should().Be(5);
        aggregate.GetProperty("worstRating").GetInt32().Should().Be(1);

        var reviews = root.GetProperty("review").EnumerateArray().ToList();
        reviews.Should().HaveCount(2);
        reviews[0].GetProperty("@type").GetString().Should().Be("Review");
        reviews[0].GetProperty("author").GetProperty("name").GetString().Should().Be("Ana R.");
        reviews[0].GetProperty("reviewRating").GetProperty("ratingValue").GetInt32().Should().Be(5);
        reviews[0].GetProperty("datePublished").GetString().Should().Be("2026-10-15");

        reviews[1].GetProperty("author").GetProperty("name").GetString().Should().Be("Carlos M.");
        reviews[1].GetProperty("reviewRating").GetProperty("ratingValue").GetInt32().Should().Be(3);
        reviews[1].GetProperty("datePublished").GetString().Should().Be("2026-10-05");

        scriptText.Should().NotContain("Manual Guest");
        scriptText.Should().NotContain("External Google testimonial");
    }

    [Fact]
    public void StorefrontSeoHead_WithZeroVerifiedReviewsEvenWhenManualTestimonialsExist_OmitsAggregateRatingAndReview()
    {
        using var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var reviewsData = new PublicReviewsPageResponse(
            IsEnabled: true,
            HideWhenEmpty: false,
            ShowAggregateRating: true,
            ShowRatingDistribution: true,
            Aggregate: null,
            Items:
            [
                new PublicReviewCardDto(
                    Id: Guid.NewGuid(),
                    Source: ReviewSources.Manual,
                    ManualSourceLabel: ManualTestimonialSources.Email,
                    Rating: 5,
                    ReviewText: "Manual testimonial only.",
                    AuthorDisplayName: "Manual Only",
                    AuthorLocale: "en-US",
                    EventDate: null,
                    PackageName: null,
                    SpaceLabel: null,
                    IsFeatured: false,
                    SubmittedAtUtc: FixedNow)
            ],
            TotalDisplayedCount: 1,
            Page: 1,
            PageSize: 6,
            TotalPages: 1);

        var cut = ctx.Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<StorefrontSeoHead>(1);
            builder.AddAttribute(2, nameof(StorefrontSeoHead.Title), "Reviews");
            builder.AddAttribute(3, nameof(StorefrontSeoHead.Description), "Reviews page");
            builder.AddAttribute(4, nameof(StorefrontSeoHead.CanonicalPath), "/testimonials");
            builder.AddAttribute(5, nameof(StorefrontSeoHead.VenueProfile), CreateProfile());
            builder.AddAttribute(6, nameof(StorefrontSeoHead.IncludeEventVenueJsonLd), true);
            builder.AddAttribute(7, nameof(StorefrontSeoHead.ReviewsStructuredData), reviewsData);
            builder.CloseComponent();
        });

        var scriptText = cut.Find("script[type='application/ld+json']").TextContent;
        using var doc = JsonDocument.Parse(scriptText);
        doc.RootElement.TryGetProperty("aggregateRating", out _).Should().BeFalse();
        doc.RootElement.TryGetProperty("review", out _).Should().BeFalse();
    }

    [Fact]
    public void StorefrontSeoHead_WhenReviewsDisabled_OmitsAggregateRatingAndReview()
    {
        using var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var reviewsData = new PublicReviewsPageResponse(
            IsEnabled: false,
            HideWhenEmpty: true,
            ShowAggregateRating: true,
            ShowRatingDistribution: true,
            Aggregate: new PublicReviewsAggregateDto(5.0m, 1, [new PublicRatingBucketDto(5, 1, 100m)]),
            Items:
            [
                new PublicReviewCardDto(
                    Id: Guid.NewGuid(),
                    Source: ReviewSources.VerifiedBooking,
                    ManualSourceLabel: null,
                    Rating: 5,
                    ReviewText: "Should not emit when disabled.",
                    AuthorDisplayName: "Guest A.",
                    AuthorLocale: "en-US",
                    EventDate: null,
                    PackageName: null,
                    SpaceLabel: null,
                    IsFeatured: false,
                    SubmittedAtUtc: FixedNow)
            ],
            TotalDisplayedCount: 1,
            Page: 1,
            PageSize: 6,
            TotalPages: 1);

        var cut = ctx.Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<StorefrontSeoHead>(1);
            builder.AddAttribute(2, nameof(StorefrontSeoHead.Title), "About");
            builder.AddAttribute(3, nameof(StorefrontSeoHead.Description), "About venue");
            builder.AddAttribute(4, nameof(StorefrontSeoHead.CanonicalPath), "/about");
            builder.AddAttribute(5, nameof(StorefrontSeoHead.VenueProfile), CreateProfile());
            builder.AddAttribute(6, nameof(StorefrontSeoHead.IncludeEventVenueJsonLd), true);
            builder.AddAttribute(7, nameof(StorefrontSeoHead.ReviewsStructuredData), reviewsData);
            builder.CloseComponent();
        });

        var scriptText = cut.Find("script[type='application/ld+json']").TextContent;
        using var doc = JsonDocument.Parse(scriptText);
        doc.RootElement.TryGetProperty("aggregateRating", out _).Should().BeFalse();
        doc.RootElement.TryGetProperty("review", out _).Should().BeFalse();
    }

    [Fact]
    public void StorefrontSeoHead_WhenShowAggregateRatingIsFalse_OmitsAggregateRatingButKeepsVerifiedReviews()
    {
        using var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var reviewsData = new PublicReviewsPageResponse(
            IsEnabled: true,
            HideWhenEmpty: true,
            ShowAggregateRating: false,
            ShowRatingDistribution: false,
            Aggregate: new PublicReviewsAggregateDto(5.0m, 1, [new PublicRatingBucketDto(5, 1, 100m)]),
            Items:
            [
                new PublicReviewCardDto(
                    Id: Guid.NewGuid(),
                    Source: ReviewSources.VerifiedBooking,
                    ManualSourceLabel: null,
                    Rating: 5,
                    ReviewText: "Wonderful celebration!",
                    AuthorDisplayName: "Priya N.",
                    AuthorLocale: "en-US",
                    EventDate: new DateOnly(2026, 9, 10),
                    PackageName: null,
                    SpaceLabel: null,
                    IsFeatured: false,
                    SubmittedAtUtc: new DateTimeOffset(2026, 9, 14, 12, 0, 0, TimeSpan.Zero))
            ],
            TotalDisplayedCount: 1,
            Page: 1,
            PageSize: 6,
            TotalPages: 1);

        var cut = ctx.Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<StorefrontSeoHead>(1);
            builder.AddAttribute(2, nameof(StorefrontSeoHead.Title), "Testimonials");
            builder.AddAttribute(3, nameof(StorefrontSeoHead.Description), "Testimonials");
            builder.AddAttribute(4, nameof(StorefrontSeoHead.CanonicalPath), "/testimonials");
            builder.AddAttribute(5, nameof(StorefrontSeoHead.VenueProfile), CreateProfile());
            builder.AddAttribute(6, nameof(StorefrontSeoHead.IncludeEventVenueJsonLd), true);
            builder.AddAttribute(7, nameof(StorefrontSeoHead.ReviewsStructuredData), reviewsData);
            builder.CloseComponent();
        });

        var scriptText = cut.Find("script[type='application/ld+json']").TextContent;
        using var doc = JsonDocument.Parse(scriptText);
        doc.RootElement.TryGetProperty("aggregateRating", out _).Should().BeFalse();
        doc.RootElement.GetProperty("review").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public void CmsPageView_WithReviewsBlock_EmitsVerifiedJsonLd_AndWithoutReviewsBlock_DoesNotQueryOrAttachReviews()
    {
        using var ctx = new TestContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var cmsService = Substitute.For<ICmsService>();
        var catalogService = Substitute.For<IStorefrontCatalogService>();
        var themeService = Substitute.For<ITenantThemeService>();
        var authService = Substitute.For<IAuthorizationService>();
        var publicReviewsService = Substitute.For<IPublicReviewsService>();

        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(new TenantThemeSnapshot(
                VenueName: "Oasis Grand Hall",
                Tagline: "Premier Event Venue",
                PrimaryColor: "#1B365D",
                SecondaryColor: "#F9F7F4",
                AccentColor: "#C5A059",
                TextColor: "#1E1E1E",
                HeadingFont: "Cormorant Garamond",
                BodyFont: "Inter",
                IsPlatformRoot: false));

        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(new StorefrontSnapshotResponse(
                Profile: CreateProfile(),
                Spaces: [],
                Packages: [],
                FeaturedGallery: [])));

        var testimonialsPage = new PublicCmsPageResponse(
            Id: Guid.NewGuid(),
            Slug: "testimonials",
            Title: "Client Testimonials",
            MetaDescription: "Verified client reviews.",
            IsBuiltIn: false,
            IsPreview: false,
            Blocks:
            [
                new CmsBlockDto(
                    Id: "rev-block-1",
                    Type: CmsBlockTypes.Reviews,
                    SortOrder: 0,
                    Eyebrow: "Guest Voices",
                    Heading: "Client Reviews")
            ],
            PublishedAtUtc: FixedNow);

        var aboutPage = new PublicCmsPageResponse(
            Id: Guid.NewGuid(),
            Slug: "about",
            Title: "About",
            MetaDescription: "About our venue.",
            IsBuiltIn: true,
            IsPreview: false,
            Blocks:
            [
                new CmsBlockDto(
                    Id: "hero-1",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "About",
                    Heading: "About Oasis",
                    Body: "Welcome")
            ],
            PublishedAtUtc: FixedNow);

        cmsService.GetPublicPageBySlugAsync("testimonials", false, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(testimonialsPage));
        cmsService.GetPublicPageBySlugAsync("about", false, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(aboutPage));

        publicReviewsService.GetPublicReviewsAsync(1, 6, Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(new PublicReviewsPageResponse(
                IsEnabled: true,
                HideWhenEmpty: true,
                ShowAggregateRating: true,
                ShowRatingDistribution: true,
                Aggregate: new PublicReviewsAggregateDto(4.5m, 2, [new PublicRatingBucketDto(5, 1, 50m), new PublicRatingBucketDto(4, 1, 50m)]),
                Items:
                [
                    new PublicReviewCardDto(
                        Id: Guid.NewGuid(),
                        Source: ReviewSources.VerifiedBooking,
                        ManualSourceLabel: null,
                        Rating: 5,
                        ReviewText: "Flawless wedding evening.",
                        AuthorDisplayName: "Sofia L.",
                        AuthorLocale: "en-US",
                        EventDate: new DateOnly(2026, 11, 2),
                        PackageName: "Grand Ballroom",
                        SpaceLabel: null,
                        IsFeatured: false,
                        SubmittedAtUtc: new DateTimeOffset(2026, 11, 5, 12, 0, 0, TimeSpan.Zero))
                ],
                TotalDisplayedCount: 1,
                Page: 1,
                PageSize: 6,
                TotalPages: 1)));

        ctx.Services.AddSingleton(cmsService);
        ctx.Services.AddSingleton(catalogService);
        ctx.Services.AddSingleton(themeService);
        ctx.Services.AddSingleton(authService);
        ctx.Services.AddSingleton(publicReviewsService);

        // Act 1: Page WITH Reviews block emits EventVenue JSON-LD with aggregateRating & review even when IncludeEventVenueJsonLd defaults to false.
        var testimonialsCut = ctx.Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<CmsPageView>(1);
            builder.AddAttribute(2, nameof(CmsPageView.Slug), "testimonials");
            builder.AddAttribute(3, nameof(CmsPageView.IncludeEventVenueJsonLd), false);
            builder.CloseComponent();
        });

        var testimonialsJson = testimonialsCut.Find("script[type='application/ld+json']").TextContent;
        using (var doc = JsonDocument.Parse(testimonialsJson))
        {
            doc.RootElement.GetProperty("aggregateRating").GetProperty("ratingValue").GetDecimal().Should().Be(4.5m);
            doc.RootElement.GetProperty("aggregateRating").GetProperty("reviewCount").GetInt32().Should().Be(2);
            doc.RootElement.GetProperty("review").GetArrayLength().Should().Be(1);
        }

        publicReviewsService.ClearReceivedCalls();

        // Act 2: Page WITHOUT Reviews block (like /about) in a fresh TestContext (single HeadOutlet per context)
        // does not query IPublicReviewsService or attach aggregateRating/review.
        using var aboutCtx = new TestContext();
        aboutCtx.JSInterop.Mode = JSRuntimeMode.Loose;
        aboutCtx.Services.AddSingleton(cmsService);
        aboutCtx.Services.AddSingleton(catalogService);
        aboutCtx.Services.AddSingleton(themeService);
        aboutCtx.Services.AddSingleton(authService);
        aboutCtx.Services.AddSingleton(publicReviewsService);

        var aboutCut = aboutCtx.Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<CmsPageView>(1);
            builder.AddAttribute(2, nameof(CmsPageView.Slug), "about");
            builder.AddAttribute(3, nameof(CmsPageView.IncludeEventVenueJsonLd), true);
            builder.CloseComponent();
        });

        publicReviewsService.DidNotReceiveWithAnyArgs().GetPublicReviewsAsync(default, default, default);
        var aboutJson = aboutCut.Find("script[type='application/ld+json']").TextContent;
        using var aboutDoc = JsonDocument.Parse(aboutJson);
        aboutDoc.RootElement.GetProperty("@type").GetString().Should().Be("EventVenue");
        aboutDoc.RootElement.TryGetProperty("aggregateRating", out _).Should().BeFalse();
        aboutDoc.RootElement.TryGetProperty("review", out _).Should().BeFalse();
    }

    [Fact]
    public void VenueAdminReviewSettings_RendersSelfServingJsonLdCaveatAndAriaDescribedByHints()
    {
        using var ctx = new TestContext();
        var settingsService = Substitute.For<IReviewSettingsService>();
        settingsService.GetSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(new VenueReviewSettingsResponse(
                TenantId: Guid.NewGuid(),
                IsPersisted: true,
                Enabled: true,
                RequestDelayDays: 2,
                ReminderEnabled: true,
                ReminderDelayDays: 7,
                TokenExpiryDays: 30,
                AutoPublish: false,
                PhotosAllowed: false,
                HideWhenEmpty: true,
                ShowAggregateRating: true,
                ShowRatingDistribution: true,
                MinRequestDelayDays: 0,
                MaxRequestDelayDays: 14,
                MinTokenExpiryDays: 7,
                MaxTokenExpiryDays: 90,
                RetentionMonths: 12,
                UpdatedAtUtc: FixedNow)));

        ctx.Services.AddSingleton(settingsService);

        var cut = ctx.RenderComponent<VenueAdminReviewSettings>();

        var caveat = cut.Find("[data-testid='reviews-jsonld-caveat']");
        caveat.TextContent.Should().Contain("self-serving");
        caveat.TextContent.Should().Contain("do not guarantee");

        cut.Find("#rev-request-delay").GetAttribute("aria-describedby").Should().Be("rev-request-delay-hint");
        cut.Find("#rev-reminder-delay").GetAttribute("aria-describedby").Should().Be("rev-reminder-delay-hint");
        cut.Find("#rev-token-expiry").GetAttribute("aria-describedby").Should().Be("rev-token-expiry-hint");
    }

    [Fact]
    public async Task ReviewRetentionService_PurgesExpiredUnsubmittedRequestsAndOldRejectedReviewsWithPhotoBlobs_PreservingApprovedAndOptOuts()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var tenantId = Guid.NewGuid();
        var reservationOldExpiredId = Guid.NewGuid();
        var reservationRecentExpiredId = Guid.NewGuid();
        var reservationOldSubmittedId = Guid.NewGuid();
        await SeedTenantAndReservationsAsync(
            options,
            tenantId,
            "oasis-grand-hall",
            [reservationOldExpiredId, reservationRecentExpiredId, reservationOldSubmittedId]);

        var oldExpiredRequestId = Guid.NewGuid();
        var oldSkippedRequestId = Guid.NewGuid();
        var recentExpiredRequestId = Guid.NewGuid();
        var oldSubmittedRequestId = Guid.NewGuid();
        var oldRejectedReviewId = Guid.NewGuid();
        var recentRejectedReviewId = Guid.NewGuid();
        var oldApprovedReviewId = Guid.NewGuid();
        var oldOptOutId = Guid.NewGuid();

        await using (var seedDb = new AppDbContext(options, CreateTenantContext(tenantId, "oasis-grand-hall")))
        {
            // Eligible: expired unsubmitted request older than 12 months
            seedDb.ReviewRequests.Add(new ReviewRequest
            {
                Id = oldExpiredRequestId,
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                ReservationId = reservationOldExpiredId,
                CustomerEmailSnapshot = "expired@example.com",
                CustomerEmailHash = "hash-expired",
                Locale = "en-US",
                TokenHash = "tok-old-expired",
                Status = ReviewRequestStatuses.Expired,
                ExpiresAtUtc = FixedNow.AddMonths(-13),
                CreatedAtUtc = FixedNow.AddMonths(-14),
                UpdatedAtUtc = FixedNow.AddMonths(-13)
            });

            // Eligible: skipped request older than 12 months (null ExpiresAtUtc, old UpdatedAtUtc)
            seedDb.ReviewRequests.Add(new ReviewRequest
            {
                Id = oldSkippedRequestId,
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                ReservationId = reservationOldExpiredId,
                CustomerEmailSnapshot = "skipped@example.com",
                CustomerEmailHash = "hash-skipped",
                Locale = "en-US",
                Status = ReviewRequestStatuses.Skipped,
                SkipReason = ReviewRequestSkipReasons.BookingCancelled,
                ExpiresAtUtc = null,
                CreatedAtUtc = FixedNow.AddMonths(-15),
                UpdatedAtUtc = FixedNow.AddMonths(-15)
            });

            // Retain: recent expired request (< 12 months)
            seedDb.ReviewRequests.Add(new ReviewRequest
            {
                Id = recentExpiredRequestId,
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                ReservationId = reservationRecentExpiredId,
                CustomerEmailSnapshot = "recent@example.com",
                CustomerEmailHash = "hash-recent",
                Locale = "en-US",
                TokenHash = "tok-recent",
                Status = ReviewRequestStatuses.Expired,
                ExpiresAtUtc = FixedNow.AddMonths(-6),
                CreatedAtUtc = FixedNow.AddMonths(-7),
                UpdatedAtUtc = FixedNow.AddMonths(-6)
            });

            // Retain: old SUBMITTED request (linked to an approved review)
            seedDb.ReviewRequests.Add(new ReviewRequest
            {
                Id = oldSubmittedRequestId,
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                ReservationId = reservationOldSubmittedId,
                CustomerEmailSnapshot = "approved@example.com",
                CustomerEmailHash = "hash-approved",
                Locale = "en-US",
                TokenHash = "tok-submitted",
                Status = ReviewRequestStatuses.Submitted,
                ExpiresAtUtc = FixedNow.AddMonths(-18),
                SubmittedAtUtc = FixedNow.AddMonths(-18),
                CreatedAtUtc = FixedNow.AddMonths(-19),
                UpdatedAtUtc = FixedNow.AddMonths(-18)
            });

            // Eligible: Rejected review older than 12 months WITH stored photo
            seedDb.Reviews.Add(new Review
            {
                Id = oldRejectedReviewId,
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                Source = ReviewSources.VerifiedBooking,
                Rating = 1,
                ReviewText = "Spam review rejected 14 months ago.",
                AuthorDisplayName = "Spam Bot",
                AuthorDisplayMode = ReviewDisplayNameModes.Anonymous,
                Status = ReviewStatuses.Rejected,
                InternalRejectionReason = ReviewRejectionReasons.Spam,
                SubmittedAtUtc = FixedNow.AddMonths(-14),
                ModeratedAtUtc = FixedNow.AddMonths(-14),
                CreatedAtUtc = FixedNow.AddMonths(-14),
                UpdatedAtUtc = FixedNow.AddMonths(-14),
                Photos =
                [
                    new ReviewPhoto
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ReviewId = oldRejectedReviewId,
                        StorageProvider = "LocalDisk",
                        StorageKey = $"tenants/oasis-grand-hall/reviews/{oldRejectedReviewId:N}/photo1.jpg",
                        ThumbnailStorageKey = $"tenants/oasis-grand-hall/reviews/{oldRejectedReviewId:N}/photo1-thumb.jpg",
                        PublicUrl = "/uploads/photo1.jpg",
                        ThumbnailUrl = "/uploads/photo1-thumb.jpg",
                        ContentType = "image/jpeg",
                        FileSizeBytes = 12345,
                        SortOrder = 0,
                        ExifStripped = true,
                        CreatedAtUtc = FixedNow.AddMonths(-14)
                    }
                ]
            });

            // Retain: Rejected review younger than 12 months
            seedDb.Reviews.Add(new Review
            {
                Id = recentRejectedReviewId,
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                Source = ReviewSources.VerifiedBooking,
                Rating = 2,
                ReviewText = "Recent rejected review.",
                AuthorDisplayName = "Recent Guest",
                AuthorDisplayMode = ReviewDisplayNameModes.Anonymous,
                Status = ReviewStatuses.Rejected,
                InternalRejectionReason = ReviewRejectionReasons.NotAboutThisVenue,
                SubmittedAtUtc = FixedNow.AddMonths(-3),
                ModeratedAtUtc = FixedNow.AddMonths(-3),
                CreatedAtUtc = FixedNow.AddMonths(-3),
                UpdatedAtUtc = FixedNow.AddMonths(-3)
            });

            // Retain: Approved review older than 18 months (retained indefinitely!)
            seedDb.Reviews.Add(new Review
            {
                Id = oldApprovedReviewId,
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                ReservationId = reservationOldSubmittedId,
                ReviewRequestId = oldSubmittedRequestId,
                Source = ReviewSources.VerifiedBooking,
                Rating = 5,
                ReviewText = "Approved review from 18 months ago stays forever.",
                AuthorDisplayName = "Loyal Guest",
                AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
                Status = ReviewStatuses.Approved,
                SubmittedAtUtc = FixedNow.AddMonths(-18),
                ModeratedAtUtc = FixedNow.AddMonths(-18),
                CreatedAtUtc = FixedNow.AddMonths(-18),
                UpdatedAtUtc = FixedNow.AddMonths(-18)
            });

            // Retain: ReviewOptOut older than 24 months (retained indefinitely!)
            seedDb.ReviewOptOuts.Add(new ReviewOptOut
            {
                Id = oldOptOutId,
                TenantId = tenantId,
                EmailHash = "hash-opted-out-forever",
                Source = ReviewOptOutSources.EmailLink,
                OptedOutAtUtc = FixedNow.AddMonths(-24)
            });

            await seedDb.SaveChangesAsync();
        }

        var photoStorage = Substitute.For<IReviewPhotoStorageService>();
        var deletedRefs = new List<ReviewPhotoBlobRef>();
        photoStorage.DeletePhotoBlobsAsync(
                Arg.Any<Tenant?>(),
                Arg.Do<IEnumerable<ReviewPhotoBlobRef>>(blobs => deletedRefs.AddRange(blobs)),
                Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var retentionService = new ReviewRetentionService(
            new TestDbContextFactory(options),
            photoStorage,
            Options.Create(new ReviewPolicyOptions { RetentionMonths = 12 }),
            new FixedTimeProvider(FixedNow));

        // Act
        var result = await retentionService.PurgeExpiredRecordsAsync(new ReviewRetentionPurgeOptions(DryRun: false));

        // Assert
        result.DryRun.Should().BeFalse();
        result.RetentionMonths.Should().Be(12);
        result.CutoffUtc.Should().Be(FixedNow.AddMonths(-12));
        result.TenantsAffected.Should().Be(1);
        result.PurgedRequestCount.Should().Be(2);
        result.PurgedRejectedReviewCount.Should().Be(1);
        result.DeletedPhotoBlobCount.Should().Be(1);

        deletedRefs.Should().ContainSingle(b =>
            b.StorageKey == $"tenants/oasis-grand-hall/reviews/{oldRejectedReviewId:N}/photo1.jpg"
            && b.ThumbnailStorageKey == $"tenants/oasis-grand-hall/reviews/{oldRejectedReviewId:N}/photo1-thumb.jpg");

        await using var verifyDb = new AppDbContext(options, CreateTenantContext(tenantId, "oasis-grand-hall"));
        (await verifyDb.ReviewRequests.AnyAsync(r => r.Id == oldExpiredRequestId)).Should().BeFalse();
        (await verifyDb.ReviewRequests.AnyAsync(r => r.Id == oldSkippedRequestId)).Should().BeFalse();
        (await verifyDb.ReviewRequests.AnyAsync(r => r.Id == recentExpiredRequestId)).Should().BeTrue();
        (await verifyDb.ReviewRequests.AnyAsync(r => r.Id == oldSubmittedRequestId)).Should().BeTrue();

        (await verifyDb.Reviews.AnyAsync(r => r.Id == oldRejectedReviewId)).Should().BeFalse();
        (await verifyDb.ReviewPhotos.AnyAsync(p => p.ReviewId == oldRejectedReviewId)).Should().BeFalse();
        (await verifyDb.Reviews.AnyAsync(r => r.Id == recentRejectedReviewId)).Should().BeTrue();
        (await verifyDb.Reviews.AnyAsync(r => r.Id == oldApprovedReviewId)).Should().BeTrue();

        (await verifyDb.ReviewOptOuts.AnyAsync(o => o.Id == oldOptOutId)).Should().BeTrue();

        var audit = await verifyDb.ReviewAuditEntries.SingleAsync(a => a.Action == ReviewAuditActions.RetentionPurged);
        audit.ActorRole.Should().Be("System");
        audit.ActorUserId.Should().BeNull();
        audit.MetadataJson.Should().Contain("\"purgedRequestCount\":2");
        audit.MetadataJson.Should().Contain("\"purgedRejectedReviewCount\":1");
        audit.MetadataJson.Should().Contain("\"deletedPhotoCount\":1");
    }

    [Fact]
    public async Task ReviewRetentionService_DryRun_ReportsCountsWithoutDeletingRowsBlobsOrWritingAuditEntries()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var tenantId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        await SeedTenantAndReservationsAsync(options, tenantId, "oasis-grand-hall", [reservationId]);

        var oldRequestId = Guid.NewGuid();
        var oldRejectedId = Guid.NewGuid();
        await using (var seedDb = new AppDbContext(options, CreateTenantContext(tenantId, "oasis-grand-hall")))
        {
            seedDb.ReviewRequests.Add(new ReviewRequest
            {
                Id = oldRequestId,
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                ReservationId = reservationId,
                CustomerEmailSnapshot = "old@example.com",
                CustomerEmailHash = "hash-old",
                Locale = "en-US",
                TokenHash = "tok-old",
                Status = ReviewRequestStatuses.Expired,
                ExpiresAtUtc = FixedNow.AddMonths(-15),
                CreatedAtUtc = FixedNow.AddMonths(-16),
                UpdatedAtUtc = FixedNow.AddMonths(-15)
            });

            seedDb.Reviews.Add(new Review
            {
                Id = oldRejectedId,
                TenantId = tenantId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = tenantId,
                Source = ReviewSources.VerifiedBooking,
                Rating = 1,
                ReviewText = "Rejected old review",
                AuthorDisplayName = "Guest",
                AuthorDisplayMode = ReviewDisplayNameModes.Anonymous,
                Status = ReviewStatuses.Rejected,
                SubmittedAtUtc = FixedNow.AddMonths(-15),
                ModeratedAtUtc = FixedNow.AddMonths(-15),
                CreatedAtUtc = FixedNow.AddMonths(-15),
                UpdatedAtUtc = FixedNow.AddMonths(-15),
                Photos =
                [
                    new ReviewPhoto
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        ReviewId = oldRejectedId,
                        StorageProvider = "LocalDisk",
                        StorageKey = $"tenants/oasis-grand-hall/reviews/{oldRejectedId:N}/p.jpg",
                        ThumbnailStorageKey = $"tenants/oasis-grand-hall/reviews/{oldRejectedId:N}/p-thumb.jpg",
                        PublicUrl = "/uploads/p.jpg",
                        ThumbnailUrl = "/uploads/p-thumb.jpg",
                        ContentType = "image/jpeg",
                        FileSizeBytes = 1000,
                        SortOrder = 0,
                        ExifStripped = true,
                        CreatedAtUtc = FixedNow.AddMonths(-15)
                    }
                ]
            });

            await seedDb.SaveChangesAsync();
        }

        var photoStorage = Substitute.For<IReviewPhotoStorageService>();
        var retentionService = new ReviewRetentionService(
            new TestDbContextFactory(options),
            photoStorage,
            Options.Create(new ReviewPolicyOptions { RetentionMonths = 12 }),
            new FixedTimeProvider(FixedNow));

        // Act
        var result = await retentionService.PurgeExpiredRecordsAsync(new ReviewRetentionPurgeOptions(DryRun: true));

        // Assert
        result.DryRun.Should().BeTrue();
        result.TenantsAffected.Should().Be(1);
        result.PurgedRequestCount.Should().Be(1);
        result.PurgedRejectedReviewCount.Should().Be(1);
        result.DeletedPhotoBlobCount.Should().Be(1);

        await photoStorage.DidNotReceiveWithAnyArgs().DeletePhotoBlobsAsync(default, default!, default);

        await using var verifyDb = new AppDbContext(options, CreateTenantContext(tenantId, "oasis-grand-hall"));
        (await verifyDb.ReviewRequests.AnyAsync(r => r.Id == oldRequestId)).Should().BeTrue();
        (await verifyDb.Reviews.AnyAsync(r => r.Id == oldRejectedId)).Should().BeTrue();
        (await verifyDb.ReviewAuditEntries.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task PublicReviewForm_ExposesAriaRequiredAndUpdatesAriaInvalidAndDescribedByOnValidationError()
    {
        using var ctx = new TestContext();
        var submissionService = Substitute.For<IReviewSubmissionService>();
        submissionService.GetFormByTokenAsync("valid-token", Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(new ReviewFormContextResponse(
                State: ReviewTokenLookupStates.Valid,
                VenueName: "Oasis Grand Hall",
                Locale: "en-US",
                EventDate: new DateOnly(2026, 11, 20),
                PackageName: "Grand Gala",
                SpaceLabel: "Main Ballroom",
                FirstAndLastInitialPreview: "Elena R.",
                FullNamePreview: "Elena Ramirez",
                MaxReviewTextLength: 4000,
                CaptchaEnabled: false,
                AutoPublish: false,
                PhotosAllowed: false,
                MaxPhotosPerReview: 4,
                MaxPhotoSizeBytes: 5 * 1024 * 1024)));

        ctx.Services.AddSingleton(submissionService);

        var cut = ctx.RenderComponent<PublicReviewForm>(parameters => parameters
            .Add(p => p.Token, "valid-token"));

        cut.Find("#rev-text").GetAttribute("aria-required").Should().Be("true");
        cut.Find("#rev-text").GetAttribute("aria-describedby").Should().Contain("rev-text-counter");
        cut.Find("#rev-consent").GetAttribute("aria-required").Should().Be("true");
        cut.Find(".rev-stars").GetAttribute("aria-required").Should().Be("true");

        // Submit without selecting a rating -> rating group becomes aria-invalid="true" linked to rev-error-banner.
        await cut.InvokeAsync(() => cut.Find("form").Submit());
        cut.Find("#rev-error-banner").GetAttribute("role").Should().Be("alert");
        cut.Find(".rev-stars").GetAttribute("aria-invalid").Should().Be("true");
        cut.Find(".rev-stars").GetAttribute("aria-describedby").Should().Be("rev-error-banner");

        // Select rating, submit with empty review text -> textarea becomes aria-invalid="true" linked to rev-error-banner.
        cut.Find("[data-testid='review-star-5']").Change("5");
        await cut.InvokeAsync(() => cut.Find("form").Submit());
        cut.Find("#rev-text").GetAttribute("aria-invalid").Should().Be("true");
        cut.Find("#rev-text").GetAttribute("aria-describedby").Should().Contain("rev-error-banner");
    }

    [Fact]
    public void CmsReviewsBlock_ExposesProgressAriaLabelsAndLivePaginationIndicator()
    {
        using var ctx = new TestContext();
        var publicReviewsService = Substitute.For<IPublicReviewsService>();
        publicReviewsService.GetPublicReviewsAsync(1, 6, Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(new PublicReviewsPageResponse(
                IsEnabled: true,
                HideWhenEmpty: false,
                ShowAggregateRating: true,
                ShowRatingDistribution: true,
                Aggregate: new PublicReviewsAggregateDto(
                    AverageRating: 4.8m,
                    VerifiedReviewCount: 10,
                    Distribution:
                    [
                        new PublicRatingBucketDto(5, 8, 80m),
                        new PublicRatingBucketDto(4, 2, 20m),
                        new PublicRatingBucketDto(3, 0, 0m),
                        new PublicRatingBucketDto(2, 0, 0m),
                        new PublicRatingBucketDto(1, 0, 0m)
                    ]),
                Items:
                [
                    new PublicReviewCardDto(
                        Id: Guid.NewGuid(),
                        Source: ReviewSources.VerifiedBooking,
                        ManualSourceLabel: null,
                        Rating: 5,
                        ReviewText: "Gorgeous venue.",
                        AuthorDisplayName: "Amina K.",
                        AuthorLocale: "en-US",
                        EventDate: new DateOnly(2026, 10, 1),
                        PackageName: "Reception",
                        SpaceLabel: null,
                        IsFeatured: false,
                        SubmittedAtUtc: FixedNow)
                ],
                TotalDisplayedCount: 10,
                Page: 1,
                PageSize: 6,
                TotalPages: 2)));

        ctx.Services.AddSingleton(publicReviewsService);

        var cut = ctx.RenderComponent<CmsReviewsBlock>(parameters => parameters
            .Add(p => p.Block, new CmsBlockDto(
                Id: "reviews-a11y",
                Type: CmsBlockTypes.Reviews,
                SortOrder: 0)));

        var progressBars = cut.FindAll("progress.cms-reviews__bar").ToList();
        progressBars.Should().HaveCount(5);
        progressBars[0].GetAttribute("aria-label").Should().NotBeNullOrWhiteSpace();
        progressBars[0].GetAttribute("aria-label").Should().Contain("80");

        cut.Find("[data-testid='cms-reviews-page-info']").GetAttribute("aria-live").Should().Be("polite");
    }

    [Fact]
    public void VenueAdminReviews_ExposesAriaPressedFilterStatesAndAriaControlsOnManualToggle()
    {
        using var ctx = new TestContext();
        var moderationService = Substitute.For<IReviewModerationService>();
        moderationService.GetModerationQueueAsync(Arg.Any<ReviewModerationFilterRequest>(), Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(new ReviewModerationQueueResponse(
                Stats: new ReviewHeaderStatsDto(0, 0, null, 0, 0, 0, 0, 0, 0, null),
                Items: [],
                RecentAuditEntries: [],
                CanModerate: true)));

        ctx.Services.AddSingleton(moderationService);

        var cut = ctx.RenderComponent<VenueAdminReviews>();

        cut.Find("[data-testid='toggle-manual-testimonial-btn']")
            .GetAttribute("aria-controls")
            .Should().Be("manual-testimonial-panel");

        cut.Find("[data-testid='reviews-filter-all']").GetAttribute("aria-pressed").Should().Be("true");
        cut.Find("[data-testid='reviews-filter-pending']").GetAttribute("aria-pressed").Should().Be("false");
        cut.Find("[data-testid='reviews-source-filter-all']").GetAttribute("aria-pressed").Should().Be("true");
        cut.Find("[data-testid='reviews-source-filter-manual']").GetAttribute("aria-pressed").Should().Be("false");
    }

    private static StorefrontVenueProfileResponse CreateProfile() =>
        new(
            VenueName: "Oasis Grand Hall",
            Slug: "oasis-grand-hall",
            Tagline: "Premier Event Venue",
            PrimaryHost: "oasisgrandhall.com",
            TimeZoneId: "America/Chicago",
            ContactPhone: "(405) 555-0100",
            ContactEmail: "events@oasisgrandhall.com",
            AddressLine: "6009 Northwest Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            DepositAmountCents: 100000,
            DepositNonRefundable: true,
            BalanceDueDaysBeforeEvent: 30,
            TourHoursSummary: "Monday–Saturday");

    private static TenantContext CreateTenantContext(Guid tenantId, string slug)
    {
        var context = new TenantContext();
        context.SetTenant(new ResolvedTenant(
            tenantId,
            slug,
            "Oasis Grand Hall",
            "America/Chicago",
            true,
            new TenantThemeSnapshot("Oasis Grand Hall", "Premier Event Venue", "#093d2f", "#faf7f2", "#a98754", "#141414", "serif", "sans-serif")));
        return context;
    }

    private static async Task SeedTenantAndReservationsAsync(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        string slug,
        IReadOnlyList<Guid> reservationIds)
    {
        await using var db = new AppDbContext(options, CreateTenantContext(tenantId, slug));
        await db.Database.EnsureCreatedAsync();

        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Slug = slug,
            Name = "Oasis Grand Hall",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            IsSitePublished = true,
            MaxAdminSeats = 5,
            CreatedAtUtc = FixedNow.AddYears(-2)
        });

        var leadId = Guid.NewGuid();
        db.Leads.Add(new Lead
        {
            Id = leadId,
            TenantId = tenantId,
            FullName = "Test Guest",
            Email = "guest@example.com",
            Phone = "405-555-0199",
            Status = "Booked",
            CreatedAtUtc = FixedNow.AddYears(-2)
        });

        foreach (var reservationId in reservationIds)
        {
            db.EventReservations.Add(new EventReservation
            {
                Id = reservationId,
                TenantId = tenantId,
                LeadId = leadId,
                EventDate = new DateOnly(2025, 6, 1),
                Status = ReservationStatuses.Completed,
                TotalContractCents = 250000,
                DepositPaidCents = 100000,
                CreatedAtUtc = FixedNow.AddYears(-2)
            });
        }

        await db.SaveChangesAsync();
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, new TenantContext());
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
