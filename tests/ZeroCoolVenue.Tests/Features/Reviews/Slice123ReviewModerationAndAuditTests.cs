using Bunit;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Reviews;

public sealed class Slice123ReviewModerationAndAuditTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 29, 19, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ModerationQueue_OrdersPendingFirst_ComputesHonestVerifiedStats_AndExcludesManualFromAverage()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var leadId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Oasis Grand Hall", FixedNow));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Guest", "guest@example.com", FixedNow));

            for (var i = 0; i < 4; i++)
            {
                var resId = Guid.NewGuid();
                setupDb.EventReservations.Add(CreateReservation(resId, venueId, leadId, new DateOnly(2026, 12, 10 + i), FixedNow));
                setupDb.ReviewRequests.Add(new ReviewRequest
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueId,
                    SubjectType = ReviewSubjectTypes.Venue,
                    SubjectId = venueId,
                    ReservationId = resId,
                    CustomerEmailSnapshot = "guest@example.com",
                    CustomerEmailHash = ReviewTokenUtility.HashEmail("guest@example.com"),
                    Locale = "en-US",
                    Status = ReviewRequestStatuses.Sent,
                    SentAtUtc = FixedNow.AddDays(-5),
                    CreatedAtUtc = FixedNow.AddDays(-5),
                    UpdatedAtUtc = FixedNow.AddDays(-5)
                });
            }

            setupDb.Reviews.AddRange(
                CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Approved, 5, "Wonderful space!", FixedNow.AddHours(-1)),
                CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Approved, 3, "Good overall.", FixedNow.AddHours(-2)),
                CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Pending, 2, "Sound was too loud.", FixedNow.AddHours(-4)),
                CreateReview(venueId, ReviewSources.Manual, ReviewStatuses.Approved, 5, "External Google quote.", FixedNow.AddHours(-3), manualSource: ManualTestimonialSources.Google));

            await setupDb.SaveChangesAsync();
        }

        var service = CreateModerationService(options, venueId, managerId, VenueMembershipRoles.Manager);

        // Act
        var result = await service.GetModerationQueueAsync();

        // Assert
        result.Succeeded.Should().BeTrue();
        var queue = result.Value!;
        queue.CanModerate.Should().BeTrue();

        // Pending appears FIRST even though it was submitted earlier than Approved items
        queue.Items.Should().HaveCount(4);
        queue.Items[0].Status.Should().Be(ReviewStatuses.Pending);
        queue.Items[0].Rating.Should().Be(2);
        queue.Items[0].NeedsLowRatingFollowUp.Should().BeTrue();

        // Verified average is (5 + 3) / 2 = 4.0 (strictly excludes Manual 5-star and Pending 2-star!)
        queue.Stats.PendingCount.Should().Be(1);
        queue.Stats.ApprovedVerifiedCount.Should().Be(2);
        queue.Stats.AverageVerifiedRating.Should().Be(4.0m);
        queue.Stats.LowRatingFollowUpCount.Should().Be(1);
        queue.Stats.TotalRequestsSent.Should().Be(4);
        queue.Stats.TotalVerifiedSubmitted.Should().Be(3);
        queue.Stats.ResponseRatePercent.Should().Be(75.0m);
    }

    [Fact]
    public async Task ModerationActions_ApproveRejectFeatureWithdrawDelete_ValidateInputsAndWriteFullAuditTrail()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var pendingReview = CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Pending, 4, "Lovely hall.", FixedNow.AddHours(-2));
        var secondReview = CreateReview(venueId, ReviewSources.VerifiedBooking, ReviewStatuses.Approved, 5, "Delete target.", FixedNow.AddHours(-1));

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Oasis Grand Hall", FixedNow));
            setupDb.Reviews.AddRange(pendingReview, secondReview);
            await setupDb.SaveChangesAsync();
        }

        var service = CreateModerationService(options, venueId, managerId, VenueMembershipRoles.Manager);

        // Featuring a Pending review is rejected (400)
        (await service.SetFeaturedAsync(pendingReview.Id, new SetReviewFeaturedRequest(true))).StatusCode.Should().Be(400);

        // Invalid rejection reason is rejected (400)
        (await service.RejectReviewAsync(pendingReview.Id, new RejectReviewRequest("InvalidReason"))).StatusCode.Should().Be(400);

        // Valid sequence: Approve -> Feature -> Unfeature -> Reject(Spam) -> Withdraw -> Delete(secondReview)
        var approved = await service.ApproveReviewAsync(pendingReview.Id);
        approved.Succeeded.Should().BeTrue();
        approved.Value!.Status.Should().Be(ReviewStatuses.Approved);

        var featured = await service.SetFeaturedAsync(pendingReview.Id, new SetReviewFeaturedRequest(true));
        featured.Succeeded.Should().BeTrue();
        featured.Value!.IsFeatured.Should().BeTrue();

        var unfeatured = await service.SetFeaturedAsync(pendingReview.Id, new SetReviewFeaturedRequest(false));
        unfeatured.Succeeded.Should().BeTrue();
        unfeatured.Value!.IsFeatured.Should().BeFalse();

        var rejected = await service.RejectReviewAsync(pendingReview.Id, new RejectReviewRequest(ReviewRejectionReasons.Spam, "Bot pattern"));
        rejected.Succeeded.Should().BeTrue();
        rejected.Value!.Status.Should().Be(ReviewStatuses.Rejected);
        rejected.Value.InternalRejectionReason.Should().Be(ReviewRejectionReasons.Spam);

        var withdrawn = await service.WithdrawReviewAsync(pendingReview.Id, new WithdrawReviewRequest("Guest requested removal"));
        withdrawn.Succeeded.Should().BeTrue();
        withdrawn.Value!.Status.Should().Be(ReviewStatuses.Withdrawn);

        var deleted = await service.DeleteReviewAsync(secondReview.Id, new DeleteReviewRequest("Duplicate entry"));
        deleted.Succeeded.Should().BeTrue();

        var auditResult = await service.GetReviewAuditLogAsync();
        auditResult.Succeeded.Should().BeTrue();
        var actions = auditResult.Value!.Select(a => a.Action).ToList();
        actions.Should().Contain(ReviewAuditActions.ReviewApproved);
        actions.Should().Contain(ReviewAuditActions.ReviewFeatured);
        actions.Should().Contain(ReviewAuditActions.ReviewUnfeatured);
        actions.Should().Contain(ReviewAuditActions.ReviewRejected);
        actions.Should().Contain(ReviewAuditActions.ReviewWithdrawn);
        actions.Should().Contain(ReviewAuditActions.ReviewDeleted);
        auditResult.Value.Should().OnlyContain(a => a.ActorUserId == managerId && a.ActorRole == VenueMembershipRoles.Manager);

        await using var verifyDb = new AppDbContext(options, CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall"));
        (await verifyDb.Reviews.CountAsync(r => r.Id == secondReview.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Authorization_EnforcesRolesAndTenantIsolation_AndExposesZeroEditMethods()
    {
        // Hard honesty contract check: ZERO edit/update methods on IReviewModerationService
        var methodNames = typeof(IReviewModerationService).GetMethods().Select(m => m.Name).ToList();
        methodNames.Should().NotContain(n =>
            n.Contains("Edit", StringComparison.OrdinalIgnoreCase)
            || n.Contains("UpdateText", StringComparison.OrdinalIgnoreCase)
            || n.Contains("UpdateRating", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Modify", StringComparison.OrdinalIgnoreCase));

        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();
        var reviewA = CreateReview(venueAId, ReviewSources.VerifiedBooking, ReviewStatuses.Pending, 5, "Great!", FixedNow);

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.AddRange(
                CreateTenant(venueAId, "venue-a", "Venue A", FixedNow),
                CreateTenant(venueBId, "venue-b", "Venue B", FixedNow));
            setupDb.Reviews.Add(reviewA);
            await setupDb.SaveChangesAsync();
        }

        // ReadOnly can read queue (CanModerate=false), but cannot mutate (403)
        var readOnlyService = CreateModerationService(options, venueAId, Guid.NewGuid(), VenueMembershipRoles.ReadOnly);
        var readResult = await readOnlyService.GetModerationQueueAsync();
        readResult.Succeeded.Should().BeTrue();
        readResult.Value!.CanModerate.Should().BeFalse();
        (await readOnlyService.ApproveReviewAsync(reviewA.Id)).StatusCode.Should().Be(403);
        (await readOnlyService.RejectReviewAsync(reviewA.Id, new RejectReviewRequest(ReviewRejectionReasons.Spam))).StatusCode.Should().Be(403);
        (await readOnlyService.WithdrawReviewAsync(reviewA.Id)).StatusCode.Should().Be(403);
        (await readOnlyService.DeleteReviewAsync(reviewA.Id)).StatusCode.Should().Be(403);

        // Vendor and VenueCustomer blocked (403)
        var vendorUser = Substitute.For<ICurrentUserService>();
        vendorUser.IsAuthenticated.Returns(true);
        vendorUser.UserId.Returns(Guid.NewGuid());
        vendorUser.IsInRole(AppRoles.Vendor).Returns(true);
        var vendorService = new ReviewModerationService(
            new SqliteDbContextFactory(options, CreateTenantContext(venueAId, "venue-a", "Venue A")),
            CreateTenantContext(venueAId, "venue-a", "Venue A"),
            vendorUser,
            Substitute.For<IVenueMembershipService>(),
            new FixedTimeProvider(FixedNow));
        (await vendorService.GetModerationQueueAsync()).StatusCode.Should().Be(403);

        // Venue B Manager targeting Venue A blocked (403 — no membership in Venue A)
        var venueBManagerId = Guid.NewGuid();
        var crossTenantUser = Substitute.For<ICurrentUserService>();
        crossTenantUser.IsAuthenticated.Returns(true);
        crossTenantUser.UserId.Returns(venueBManagerId);
        var crossMembership = Substitute.For<IVenueMembershipService>();
        crossMembership.GetMembershipAsync(venueBManagerId, venueAId, Arg.Any<CancellationToken>())
            .Returns((VenueMembershipDto?)null);
        var crossService = new ReviewModerationService(
            new SqliteDbContextFactory(options, CreateTenantContext(venueAId, "venue-a", "Venue A")),
            CreateTenantContext(venueAId, "venue-a", "Venue A"),
            crossTenantUser,
            crossMembership,
            new FixedTimeProvider(FixedNow));
        (await crossService.GetModerationQueueAsync()).StatusCode.Should().Be(403);
        (await crossService.ApproveReviewAsync(reviewA.Id)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task NewPendingLowRatingReviewSubmission_SendsOwnerNotificationWithNonPressuringFollowUpNotice()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var rawToken = ReviewTokenUtility.GenerateSecureToken();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            var tenant = CreateTenant(venueId, "oasis", "Oasis Grand Hall", FixedNow);
            tenant.ContactEmail = "owner@oasisgrandhall.com";
            setupDb.Tenants.Add(tenant);
            setupDb.VenueReviewSettings.Add(new VenueReviewSettings
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                Enabled = true,
                AutoPublish = false,
                CreatedAtUtc = FixedNow,
                UpdatedAtUtc = FixedNow
            });
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Maria Garcia", "maria@example.com", FixedNow));
            setupDb.EventReservations.Add(CreateReservation(reservationId, venueId, leadId, new DateOnly(2026, 12, 20), FixedNow));
            setupDb.ReviewRequests.Add(new ReviewRequest
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = reservationId,
                CustomerEmailSnapshot = "maria@example.com",
                CustomerEmailHash = ReviewTokenUtility.HashEmail("maria@example.com"),
                Locale = "en-US",
                TokenHash = ReviewTokenUtility.HashToken(rawToken),
                Status = ReviewRequestStatuses.Sent,
                ExpiresAtUtc = FixedNow.AddDays(20),
                CreatedAtUtc = FixedNow,
                UpdatedAtUtc = FixedNow
            });
            await setupDb.SaveChangesAsync();
        }

        SendTemplatedEmailRequest? capturedEmail = null;
        RenderedNotificationTemplate? capturedRendered = null;
        var renderer = new NotificationTemplateRenderer();
        var notifications = Substitute.For<INotificationService>();
        notifications.SendTemplatedEmailForTenantAsync(
                Arg.Any<Guid>(),
                Arg.Any<SendTemplatedEmailRequest>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                capturedEmail = call.ArgAt<SendTemplatedEmailRequest>(1);
                capturedRendered = renderer.Render(capturedEmail.TemplateType, "Oasis Grand Hall", capturedEmail.Tokens);
                return NotificationResult.Ok(new NotificationDispatchResponse(
                    Guid.NewGuid(), NotificationChannels.Email, EmailProviders.Stub, capturedEmail.TemplateType, capturedEmail.ToEmail, "Sent", "id", null, FixedNow));
            });

        var tenantContext = CreateTenantContext(venueId, "oasis", "Oasis Grand Hall");
        var submissionService = new ReviewSubmissionService(
            new SqliteDbContextFactory(options, tenantContext),
            tenantContext,
            new NoOpReviewCaptchaVerifier(Options.Create(new ReviewPolicyOptions())),
            Options.Create(new ReviewPolicyOptions()),
            new FixedTimeProvider(FixedNow),
            NullLogger<ReviewSubmissionService>.Instance,
            notificationService: notifications,
            tenancyOptions: Options.Create(new TenancyOptions()));

        // Act - Submit a 2-star review (lands in Pending)
        var result = await submissionService.SubmitByTokenAsync(
            rawToken,
            new SubmitPublicReviewRequest(2, "Parking signage was confusing.", ReviewDisplayNameModes.FirstAndLastInitial, true));

        // Assert
        result.Succeeded.Should().BeTrue();
        capturedEmail.Should().NotBeNull();
        capturedEmail!.ToEmail.Should().Be("owner@oasisgrandhall.com");
        capturedEmail.TemplateType.Should().Be(NotificationTemplates.NewPendingReview);
        capturedEmail.Tokens["NeedsLowRatingFollowUp"].Should().Be("true");
        capturedEmail.Tokens["QueueUrl"].Should().EndWith("/admin/reviews");

        capturedRendered.Should().NotBeNull();
        capturedRendered!.PlainTextBody.Should().Contain("without pressuring them to change or remove their review");
        capturedRendered.PlainTextBody.Should().Contain("never editable");
    }

    [Fact]
    public void VenueAdminReviewsUi_RendersStatsPendingFirstBadgesAuditAndZeroEditControls()
    {
        using var ctx = new TestContext();

        var pendingId = Guid.NewGuid();
        var approvedId = Guid.NewGuid();
        var moderationService = Substitute.For<IReviewModerationService>();

        var queue = new ReviewModerationQueueResponse(
            Stats: new ReviewHeaderStatsDto(
                PendingCount: 1,
                ApprovedVerifiedCount: 1,
                AverageVerifiedRating: 5.0m,
                RejectedCount: 0,
                WithdrawnCount: 0,
                SpamFlaggedPendingCount: 0,
                LowRatingFollowUpCount: 1,
                TotalRequestsSent: 2,
                TotalVerifiedSubmitted: 2,
                ResponseRatePercent: 100.0m),
            Items:
            [
                new ModerationReviewItemDto(pendingId, ReviewSources.VerifiedBooking, null, 2, "Needs better AC.", "Ana M.", ReviewDisplayNameModes.FirstAndLastInitial, "es-US", new DateOnly(2026, 12, 20), "Gold", null, ReviewStatuses.Pending, false, false, null, true, null, null, FixedNow, FixedNow, null),
                new ModerationReviewItemDto(approvedId, ReviewSources.VerifiedBooking, null, 5, "Amazing wedding!", "Luis R.", ReviewDisplayNameModes.FirstAndLastInitial, "en-US", new DateOnly(2026, 12, 15), "Diamond", null, ReviewStatuses.Approved, false, false, null, false, null, null, FixedNow, FixedNow, FixedNow)
            ],
            RecentAuditEntries:
            [
                new ReviewAuditEntryDto(Guid.NewGuid(), pendingId, null, null, "Customer", ReviewAuditActions.ReviewSubmitted, "Sent", "Pending", null, "Customer submitted verified 2-star review.", FixedNow)
            ],
            CanModerate: true);

        moderationService.GetModerationQueueAsync(Arg.Any<ReviewModerationFilterRequest?>(), Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(queue));
        moderationService.ApproveReviewAsync(pendingId, Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(queue.Items[0] with { Status = ReviewStatuses.Approved }));

        ctx.Services.AddSingleton(moderationService);

        // Act
        var cut = ctx.RenderComponent<VenueAdminReviews>();

        // Assert - Header stats, Pending-first card, <=2 star follow-up badge, verbatim blockquote, audit log
        cut.Find("[data-testid='reviews-stat-pending']").TextContent.Should().Contain("1");
        cut.Find("[data-testid='reviews-stat-average']").TextContent.Should().Contain("5.0 ★");
        cut.Find("[data-testid='reviews-stat-response-rate']").TextContent.Should().Contain("100.0%");

        var cards = cut.FindAll("[data-testid^='review-card-']").ToList();
        cards.Should().HaveCount(2);
        cards[0].GetAttribute("data-testid").Should().Be($"review-card-{pendingId}");
        cut.Find($"[data-testid='review-followup-badge-{pendingId}']").Should().NotBeNull();
        cut.Find("[data-testid='reviews-audit-log']").TextContent.Should().Contain(ReviewAuditActions.ReviewSubmitted);

        // Hard honesty guardrail: ZERO textarea or text input to edit customer review words/rating
        cut.FindAll("[data-testid='reviews-queue-list'] textarea").Should().BeEmpty();
        cut.FindAll("[data-testid='reviews-queue-list'] input[type='text']").Should().BeEmpty();
        cut.FindAll("[data-testid='reviews-queue-list'] button")
            .Select(b => b.TextContent.Trim())
            .Should().NotContain(t => t.Contains("Edit", StringComparison.OrdinalIgnoreCase));

        // Clicking Approve calls ApproveReviewAsync
        cut.Find($"[data-testid='review-approve-btn-{pendingId}']").Click();
        moderationService.Received(1).ApproveReviewAsync(pendingId, Arg.Any<CancellationToken>());
    }

    private static ReviewModerationService CreateModerationService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        Guid userId,
        string role)
    {
        var tenantContext = CreateTenantContext(tenantId, "venue-a", "Oasis Grand Hall");
        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns(userId);

        var membership = Substitute.For<IVenueMembershipService>();
        membership.GetMembershipAsync(userId, tenantId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(Guid.NewGuid(), userId, "staff@example.com", "Staff", tenantId, "venue-a", "Oasis Grand Hall", role, false, true, FixedNow, FixedNow));

        return new ReviewModerationService(
            new SqliteDbContextFactory(options, tenantContext),
            tenantContext,
            currentUser,
            membership,
            new FixedTimeProvider(FixedNow));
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

    private static Lead CreateLead(Guid id, Guid tenantId, string fullName, string email, DateTimeOffset now) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            FullName = fullName,
            Email = email,
            EventType = "Wedding",
            Source = "Storefront",
            Status = "Booked",
            CreatedAtUtc = now
        };

    private static EventReservation CreateReservation(Guid id, Guid tenantId, Guid leadId, DateOnly eventDate, DateTimeOffset now) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            LeadId = leadId,
            EventDate = eventDate,
            Status = ReservationStatuses.Completed,
            PackageName = "Gold",
            SelectedSpaceIdsJson = "[]",
            CreatedAtUtc = now
        };

    private static Review CreateReview(
        Guid tenantId,
        string source,
        string status,
        int? rating,
        string text,
        DateTimeOffset submittedAtUtc,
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
            AuthorDisplayName = "Test Guest",
            AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
            Status = status,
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

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
