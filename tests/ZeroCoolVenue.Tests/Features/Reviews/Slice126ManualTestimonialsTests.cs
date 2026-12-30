using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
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

public sealed class Slice126ManualTestimonialsTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AddManualTestimonial_ValidAttestedRequest_PersistsReviewAndAuditEntry()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await SeedVenueAsync(options, venueId, enabled: true);

        var service = CreateModerationService(options, venueId, managerId, VenueMembershipRoles.Manager);

        // Act
        var result = await service.AddManualTestimonialAsync(new CreateManualTestimonialRequest(
            ReviewText: "The ballroom lighting and staff were extraordinary!",
            AuthorDisplayName: "Maria G.",
            ManualSourceLabel: ManualTestimonialSources.Google,
            PermissionAttested: true,
            Rating: 5,
            DateReceived: new DateOnly(2026, 12, 15),
            AuthorLocale: "es-US",
            PublishImmediately: true));

        // Assert
        result.Succeeded.Should().BeTrue();
        var item = result.Value!;
        item.Source.Should().Be(ReviewSources.Manual);
        item.ManualSourceLabel.Should().Be(ManualTestimonialSources.Google);
        item.ManualPermissionAttested.Should().BeTrue();
        item.Status.Should().Be(ReviewStatuses.Approved);
        item.Rating.Should().Be(5);
        item.AuthorDisplayName.Should().Be("Maria G.");
        item.AuthorLocale.Should().Be("es-US");
        item.SubmittedAtUtc.Should().Be(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero));
        item.ModeratedAtUtc.Should().Be(FixedNow);

        await using var verifyDb = new AppDbContext(options, CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall"));
        var persisted = await verifyDb.Reviews.SingleAsync(r => r.Id == item.Id);
        persisted.TenantId.Should().Be(venueId);
        persisted.SubjectType.Should().Be(ReviewSubjectTypes.Venue);
        persisted.SubjectId.Should().Be(venueId);
        persisted.ReservationId.Should().BeNull();
        persisted.ReviewRequestId.Should().BeNull();
        persisted.ManualPermissionAttested.Should().BeTrue();
        persisted.CreatedByUserId.Should().Be(managerId);
        persisted.ConsentedAtUtc.Should().Be(FixedNow);

        var audit = await verifyDb.ReviewAuditEntries.SingleAsync(a => a.ReviewId == item.Id);
        audit.Action.Should().Be(ReviewAuditActions.ManualTestimonialAdded);
        audit.ActorUserId.Should().Be(managerId);
        audit.ActorRole.Should().Be(VenueMembershipRoles.Manager);
        audit.FromStatus.Should().BeNull();
        audit.ToStatus.Should().Be(ReviewStatuses.Approved);
    }

    [Theory]
    [InlineData(false, "Google", "Great venue!", "Jane D.", 5, 0)]
    [InlineData(true, "Yelp", "Great venue!", "Jane D.", 5, 0)]
    [InlineData(true, "Email", "   ", "Jane D.", 5, 0)]
    [InlineData(true, "Email", "Great venue!", "   ", 5, 0)]
    [InlineData(true, "InPerson", "Great venue!", "Jane D.", 6, 0)]
    [InlineData(true, "Facebook", "Great venue!", "Jane D.", 0, 0)]
    [InlineData(true, "Other", "Great venue!", "Jane D.", 4, 10)]
    public async Task AddManualTestimonial_InvalidInputs_Returns400AndPersistsNothing(
        bool permissionAttested,
        string sourceLabel,
        string reviewText,
        string authorDisplayName,
        int rating,
        int futureDaysOffset)
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await SeedVenueAsync(options, venueId, enabled: true);

        var service = CreateModerationService(options, venueId, managerId, VenueMembershipRoles.Manager);
        DateOnly? dateReceived = futureDaysOffset > 0
            ? DateOnly.FromDateTime(FixedNow.UtcDateTime).AddDays(futureDaysOffset)
            : new DateOnly(2026, 12, 20);

        // Act
        var result = await service.AddManualTestimonialAsync(new CreateManualTestimonialRequest(
            ReviewText: reviewText,
            AuthorDisplayName: authorDisplayName,
            ManualSourceLabel: sourceLabel,
            PermissionAttested: permissionAttested,
            Rating: rating,
            DateReceived: dateReceived));

        // Assert
        result.Succeeded.Should().BeFalse();
        result.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        await using var verifyDb = new AppDbContext(options, CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall"));
        (await verifyDb.Reviews.CountAsync()).Should().Be(0);
        (await verifyDb.ReviewAuditEntries.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("ReadOnly")]
    [InlineData("Vendor")]
    [InlineData("VenueCustomer")]
    public async Task AddManualTestimonial_NonAdminRoles_AreForbiddenWith403(string roleScenario)
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        await SeedVenueAsync(options, venueId, enabled: true);

        var service = roleScenario switch
        {
            "ReadOnly" => CreateModerationService(options, venueId, userId, VenueMembershipRoles.ReadOnly),
            "Vendor" => CreateModerationService(options, venueId, userId, VenueMembershipRoles.Owner, appRole: AppRoles.Vendor),
            _ => CreateModerationService(options, venueId, userId, VenueMembershipRoles.Owner, appRole: AppRoles.VenueCustomer)
        };

        // Act
        var result = await service.AddManualTestimonialAsync(new CreateManualTestimonialRequest(
            ReviewText: "Unauthorized testimonial.",
            AuthorDisplayName: "Blocked User",
            ManualSourceLabel: ManualTestimonialSources.Email,
            PermissionAttested: true));

        // Assert
        result.Succeeded.Should().BeFalse();
        result.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        await using var verifyDb = new AppDbContext(options, CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall"));
        (await verifyDb.Reviews.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ApprovedManualTestimonials_StrictlyExcludedFromVerifiedAggregateCountDistributionAndAdminStats()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await SeedVenueAsync(options, venueId, enabled: true);

        var moderationService = CreateModerationService(options, venueId, managerId, VenueMembershipRoles.Manager);
        var tenantContext = CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall");
        var publicService = new PublicReviewsService(new SqliteDbContextFactory(options, tenantContext), tenantContext);

        // Step 1: Add an approved 5-star manual testimonial when zero verified reviews exist
        var addResult = await moderationService.AddManualTestimonialAsync(new CreateManualTestimonialRequest(
            ReviewText: "Wonderful email testimonial from our corporate gala.",
            AuthorDisplayName: "Priya S.",
            ManualSourceLabel: ManualTestimonialSources.Email,
            PermissionAttested: true,
            Rating: 5,
            PublishImmediately: true));
        addResult.Succeeded.Should().BeTrue();

        var publicOnlyManual = await publicService.GetPublicReviewsAsync();
        publicOnlyManual.Succeeded.Should().BeTrue();
        publicOnlyManual.Value!.Aggregate.Should().BeNull("manual testimonials must never produce or inflate a verified aggregate");
        publicOnlyManual.Value.TotalDisplayedCount.Should().Be(1);
        publicOnlyManual.Value.Items.Should().ContainSingle(c =>
            c.Source == ReviewSources.Manual
            && c.ManualSourceLabel == ManualTestimonialSources.Email);

        var queueOnlyManual = await moderationService.GetModerationQueueAsync();
        queueOnlyManual.Succeeded.Should().BeTrue();
        queueOnlyManual.Value!.Stats.ApprovedVerifiedCount.Should().Be(0);
        queueOnlyManual.Value.Stats.AverageVerifiedRating.Should().BeNull();
        queueOnlyManual.Value.Stats.TotalVerifiedSubmitted.Should().Be(0);

        // Step 2: Add one 3-star Approved VerifiedBooking review; aggregate must stay strictly 3.0 (1 verified)
        await using (var db = new AppDbContext(options, new TenantContext()))
        {
            db.Reviews.Add(new Review
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                Source = ReviewSources.VerifiedBooking,
                Rating = 3,
                ReviewText = "Good venue, parking was tight.",
                AuthorDisplayName = "Alex R.",
                AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
                AuthorLocale = "en-US",
                Status = ReviewStatuses.Approved,
                SubmittedAtUtc = FixedNow.AddHours(-1),
                CreatedAtUtc = FixedNow.AddHours(-1),
                UpdatedAtUtc = FixedNow.AddHours(-1)
            });
            await db.SaveChangesAsync();
        }

        var publicMixed = await publicService.GetPublicReviewsAsync();
        publicMixed.Succeeded.Should().BeTrue();
        publicMixed.Value!.TotalDisplayedCount.Should().Be(2);
        publicMixed.Value.Aggregate.Should().NotBeNull();
        publicMixed.Value.Aggregate!.VerifiedReviewCount.Should().Be(1);
        publicMixed.Value.Aggregate.AverageRating.Should().Be(3.0m);
        publicMixed.Value.Aggregate.Distribution.Single(b => b.Stars == 3).Count.Should().Be(1);
        publicMixed.Value.Aggregate.Distribution.Single(b => b.Stars == 3).Percentage.Should().Be(100.0m);
        publicMixed.Value.Aggregate.Distribution.Single(b => b.Stars == 5).Count.Should().Be(0);

        var queueMixed = await moderationService.GetModerationQueueAsync(
            new ReviewModerationFilterRequest(Source: ReviewSources.Manual));
        queueMixed.Succeeded.Should().BeTrue();
        queueMixed.Value!.Items.Should().ContainSingle(i => i.Source == ReviewSources.Manual);
        queueMixed.Value.Stats.ApprovedVerifiedCount.Should().Be(1);
        queueMixed.Value.Stats.AverageVerifiedRating.Should().Be(3.0m);
    }

    [Fact]
    public async Task ZeroPostSaveEditCapability_DeleteAndReAddPreservesFullAuditTrail()
    {
        // Guardrail reflection check: zero Update/Edit methods on IReviewModerationService
        var forbiddenMethods = typeof(IReviewModerationService)
            .GetMethods()
            .Where(m => m.Name.Contains("Edit", StringComparison.OrdinalIgnoreCase)
                        || m.Name.Contains("Update", StringComparison.OrdinalIgnoreCase))
            .ToList();
        forbiddenMethods.Should().BeEmpty("review text, rating, and manual testimonials must never be editable after saving");

        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        await SeedVenueAsync(options, venueId, enabled: true);

        var service = CreateModerationService(options, venueId, managerId, VenueMembershipRoles.Manager);

        var first = await service.AddManualTestimonialAsync(new CreateManualTestimonialRequest(
            ReviewText: "Typo in original quote.",
            AuthorDisplayName: "Sam T.",
            ManualSourceLabel: ManualTestimonialSources.InPerson,
            PermissionAttested: true));
        first.Succeeded.Should().BeTrue();

        var deleteResult = await service.DeleteReviewAsync(first.Value!.Id, new DeleteReviewRequest("Re-entering verbatim quote"));
        deleteResult.Succeeded.Should().BeTrue();

        var replacement = await service.AddManualTestimonialAsync(new CreateManualTestimonialRequest(
            ReviewText: "Exact verbatim quote from guest card.",
            AuthorDisplayName: "Sam T.",
            ManualSourceLabel: ManualTestimonialSources.InPerson,
            PermissionAttested: true));
        replacement.Succeeded.Should().BeTrue();

        var auditResult = await service.GetReviewAuditLogAsync();
        auditResult.Succeeded.Should().BeTrue();
        auditResult.Value!.Select(a => a.Action).Should().ContainInOrder(
            ReviewAuditActions.ManualTestimonialAdded,
            ReviewAuditActions.ReviewDeleted,
            ReviewAuditActions.ManualTestimonialAdded);
    }

    [Fact]
    public void VenueAdminReviews_Bunit_SubmitsAttestedManualTestimonial_HasZeroEditControls_AndCmsBlockShowsSourceWithoutVerifiedBadge()
    {
        using var ctx = new TestContext();

        var capturedRequest = default(CreateManualTestimonialRequest);
        var manualId = Guid.NewGuid();
        var moderationService = Substitute.For<IReviewModerationService>();
        moderationService.GetModerationQueueAsync(Arg.Any<ReviewModerationFilterRequest?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ReviewResult.Ok(new ReviewModerationQueueResponse(
                Stats: new ReviewHeaderStatsDto(0, 0, null, 0, 0, 0, 0, 0, 0, null),
                Items:
                [
                    new ModerationReviewItemDto(
                        Id: manualId,
                        Source: ReviewSources.Manual,
                        ManualSourceLabel: ManualTestimonialSources.Google,
                        Rating: 5,
                        ReviewText: "Memorable anniversary dinner.",
                        AuthorDisplayName: "Elena M.",
                        AuthorDisplayMode: ReviewDisplayNameModes.FullName,
                        AuthorLocale: "en-US",
                        EventDate: null,
                        PackageNameSnapshot: null,
                        SpaceLabelSnapshot: null,
                        Status: ReviewStatuses.Approved,
                        IsFeatured: false,
                        IsSpamFlagged: false,
                        SpamSignalSummary: null,
                        NeedsLowRatingFollowUp: false,
                        InternalRejectionReason: null,
                        InternalRejectionNote: null,
                        ConsentedAtUtc: FixedNow,
                        SubmittedAtUtc: FixedNow,
                        ModeratedAtUtc: FixedNow,
                        Photos: [],
                        ManualPermissionAttested: true)
                ],
                RecentAuditEntries: [],
                CanModerate: true))));

        moderationService.AddManualTestimonialAsync(Arg.Any<CreateManualTestimonialRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedRequest = callInfo.Arg<CreateManualTestimonialRequest>();
                return Task.FromResult(ReviewResult.Ok(new ModerationReviewItemDto(
                    Id: Guid.NewGuid(),
                    Source: ReviewSources.Manual,
                    ManualSourceLabel: capturedRequest.ManualSourceLabel,
                    Rating: capturedRequest.Rating,
                    ReviewText: capturedRequest.ReviewText,
                    AuthorDisplayName: capturedRequest.AuthorDisplayName,
                    AuthorDisplayMode: ReviewDisplayNameModes.FullName,
                    AuthorLocale: "en-US",
                    EventDate: null,
                    PackageNameSnapshot: null,
                    SpaceLabelSnapshot: null,
                    Status: ReviewStatuses.Approved,
                    IsFeatured: false,
                    IsSpamFlagged: false,
                    SpamSignalSummary: null,
                    NeedsLowRatingFollowUp: false,
                    InternalRejectionReason: null,
                    InternalRejectionNote: null,
                    ConsentedAtUtc: FixedNow,
                    SubmittedAtUtc: FixedNow,
                    ModeratedAtUtc: FixedNow,
                    Photos: [],
                    ManualPermissionAttested: true)));
            });

        var publicService = Substitute.For<IPublicReviewsService>();
        publicService.GetPublicReviewsAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ReviewResult.Ok(new PublicReviewsPageResponse(
                IsEnabled: true,
                HideWhenEmpty: false,
                ShowAggregateRating: true,
                ShowRatingDistribution: true,
                Aggregate: null,
                Items:
                [
                    new PublicReviewCardDto(
                        Id: manualId,
                        Source: ReviewSources.Manual,
                        ManualSourceLabel: ManualTestimonialSources.Google,
                        Rating: 5,
                        ReviewText: "Memorable anniversary dinner.",
                        AuthorDisplayName: "Elena M.",
                        AuthorLocale: "en-US",
                        EventDate: null,
                        PackageName: null,
                        SpaceLabel: null,
                        IsFeatured: false,
                        SubmittedAtUtc: FixedNow,
                        Photos: [])
                ],
                TotalDisplayedCount: 1,
                Page: 1,
                PageSize: 6,
                TotalPages: 1))));

        var languageContext = Substitute.For<ILanguageContext>();
        languageContext.CurrentCultureCode.Returns("en-US");

        ctx.Services.AddSingleton(moderationService);
        ctx.Services.AddSingleton(publicService);
        ctx.Services.AddSingleton(languageContext);

        // Part 1: VenueAdminReviews form + permission attestation + zero edit buttons on cards
        var adminCut = ctx.RenderComponent<VenueAdminReviews>();
        adminCut.Find($"[data-testid='review-permission-attested-badge-{manualId}']").TextContent
            .Should().Contain("Permission attested");
        adminCut.FindAll("button").Where(b => b.TextContent.Contains("Edit", StringComparison.OrdinalIgnoreCase))
            .Should().BeEmpty("review cards must never expose an Edit button");

        adminCut.Find("[data-testid='toggle-manual-testimonial-btn']").Click();
        adminCut.Find("[data-testid='manual-testimonial-panel']").TextContent
            .Should().Contain("cannot be edited after saving");

        var permissionBox = adminCut.Find("[data-testid='manual-permission-checkbox']");
        permissionBox.HasAttribute("checked").Should().BeFalse("permission checkbox must start unchecked");

        adminCut.Find("[data-testid='manual-author-input']").Change("Carlos P.");
        adminCut.Find("[data-testid='manual-source-select']").Change(ManualTestimonialSources.Facebook);
        adminCut.Find("[data-testid='manual-rating-select']").Change("4");
        adminCut.Find("[data-testid='manual-text-input']").Change("Awesome venue for our reunion.");
        permissionBox.Change(true);
        adminCut.Find("form.rmod-manual-form").Submit();

        capturedRequest.Should().NotBeNull();
        capturedRequest!.AuthorDisplayName.Should().Be("Carlos P.");
        capturedRequest.ManualSourceLabel.Should().Be(ManualTestimonialSources.Facebook);
        capturedRequest.Rating.Should().Be(4);
        capturedRequest.PermissionAttested.Should().BeTrue();
        capturedRequest.ReviewText.Should().Be("Awesome venue for our reunion.");

        // Part 2: CmsReviewsBlock renders manual source label and NEVER Verified Booking badge or fake aggregate
        var block = new CmsBlockDto("reviews-manual-test", CmsBlockTypes.Reviews, 0);

        var publicCut = ctx.RenderComponent<CmsReviewsBlock>(parameters => parameters.Add(p => p.Block, block));
        publicCut.Find("[data-testid='cms-review-manual-source']").TextContent.Should().Contain("Google");
        publicCut.FindAll("[data-testid='cms-review-verified-badge']").Should().BeEmpty();
        publicCut.FindAll("[data-testid='cms-reviews-aggregate']").Should().BeEmpty();
    }

    private static async Task SeedVenueAsync(DbContextOptions<AppDbContext> options, Guid venueId, bool enabled)
    {
        await using var setupDb = new AppDbContext(options, new TenantContext());
        await setupDb.Database.EnsureCreatedAsync();
        setupDb.Tenants.Add(new Tenant
        {
            Id = venueId,
            Slug = "venue-a",
            Name = "Oasis Grand Hall",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            IsSitePublished = true,
            MaxAdminSeats = 5,
            CreatedAtUtc = FixedNow
        });
        setupDb.VenueReviewSettings.Add(new VenueReviewSettings
        {
            Id = Guid.NewGuid(),
            TenantId = venueId,
            Enabled = enabled,
            HideWhenEmpty = true,
            ShowAggregateRating = true,
            ShowRatingDistribution = true,
            CreatedAtUtc = FixedNow,
            UpdatedAtUtc = FixedNow
        });
        await setupDb.SaveChangesAsync();
    }

    private static ReviewModerationService CreateModerationService(
        DbContextOptions<AppDbContext> options,
        Guid venueId,
        Guid userId,
        string membershipRole,
        string? appRole = null)
    {
        var tenantContext = CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall");
        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns(userId);
        currentUser.IsAdministrator.Returns(false);
        currentUser.IsInRole(Arg.Any<string>()).Returns(callInfo =>
            appRole is not null && string.Equals(callInfo.Arg<string>(), appRole, StringComparison.Ordinal));

        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetMembershipAsync(userId, venueId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<VenueMembershipDto?>(new VenueMembershipDto(
                Guid.NewGuid(),
                userId,
                "staff@example.com",
                "Staff",
                venueId,
                "venue-a",
                "Oasis Grand Hall",
                membershipRole,
                false,
                true,
                FixedNow,
                FixedNow)));

        return new ReviewModerationService(
            new SqliteDbContextFactory(options, tenantContext),
            tenantContext,
            currentUser,
            membershipService,
            new FixedTimeProvider(FixedNow),
            photoStorageService: null,
            policyOptions: Options.Create(new ReviewPolicyOptions()));
    }

    private static TenantContext CreateTenantContext(Guid tenantId, string slug, string name)
    {
        var tc = new TenantContext();
        tc.SetTenant(new ResolvedTenant(
            tenantId,
            slug,
            name,
            "America/Chicago",
            true,
            new TenantThemeSnapshot(name, "Tagline", "#093d2f", "#faf7f2", "#a98754", "#141414", "serif", "sans-serif")));
        return tc;
    }

    private sealed class SqliteDbContextFactory(DbContextOptions<AppDbContext> options, TenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppDbContext(options, tenantContext));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
