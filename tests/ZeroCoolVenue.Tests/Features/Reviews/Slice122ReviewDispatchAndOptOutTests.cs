using Bunit;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Features.Localization;
using ZeroCoolVenue.Web.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Reviews;

public sealed class Slice122ReviewDispatchAndOptOutTests
{
    [Fact]
    public async Task ScheduledDispatch_SendsLocalizedInitialAndSingleReminder_KeepsBothTokenHashesLive_AndStopsAfterOneReminder()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var eventDate = new DateOnly(2026, 12, 20);
        var tPlus2 = new DateTimeOffset(2026, 12, 22, 18, 0, 0, TimeSpan.Zero); // 12:00 PM America/Chicago
        var tPlus7 = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var tPlus8 = new DateTimeOffset(2026, 12, 28, 18, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(tPlus2);

        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var requestId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "oasis", "Oasis Grand Hall", tPlus2));
            setupDb.TenantDomains.Add(new TenantDomain
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                HostName = "oasisgrandhall.com",
                IsPrimary = true,
                SslVerified = true
            });
            setupDb.VenueReviewSettings.Add(CreateSettings(venueId, enabled: true, reminderEnabled: true, tPlus2));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Maria Garcia", "maria@example.com", tPlus2));
            setupDb.EventReservations.Add(CreateReservation(
                reservationId,
                venueId,
                leadId,
                eventDate,
                ReservationStatuses.Completed,
                "Diamond Wedding",
                "es-US",
                tPlus2));
            setupDb.ReviewRequests.Add(new ReviewRequest
            {
                Id = requestId,
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = reservationId,
                CustomerEmailSnapshot = "maria@example.com",
                CustomerEmailHash = ReviewTokenUtility.HashEmail("maria@example.com"),
                Locale = "es-US",
                Status = ReviewRequestStatuses.Created,
                ExpiresAtUtc = tPlus2.AddDays(28),
                CreatedAtUtc = tPlus2,
                UpdatedAtUtc = tPlus2
            });
            await setupDb.SaveChangesAsync();
        }

        var sentEmails = new List<(SendTemplatedEmailRequest Req, RenderedNotificationTemplate Rendered)>();
        var renderer = new NotificationTemplateRenderer();
        var notificationService = Substitute.For<INotificationService>();
        notificationService.SendTemplatedEmailForTenantAsync(
                Arg.Any<Guid>(),
                Arg.Any<SendTemplatedEmailRequest>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var req = call.ArgAt<SendTemplatedEmailRequest>(1);
                var rendered = renderer.Render(req.TemplateType, "Oasis Grand Hall", req.Tokens);
                sentEmails.Add((req, rendered));
                return NotificationResult.Ok(new NotificationDispatchResponse(
                    LogId: Guid.NewGuid(),
                    Channel: NotificationChannels.Email,
                    Provider: EmailProviders.Stub,
                    TemplateType: req.TemplateType,
                    Recipient: req.ToEmail,
                    Status: "Sent",
                    ExternalMessageId: "stub-1",
                    ErrorMessage: null,
                    CreatedAtUtc: clock.GetUtcNow()));
            });

        var tenantContext = CreateTenantContext(venueId, "oasis", "Oasis Grand Hall");
        var dispatchService = CreateDispatchService(options, tenantContext, notificationService, clock);

        // Act 1: Initial T+2 dispatch
        var run1 = await dispatchService.DispatchPendingAndRemindersAsync();

        // Act 2: T+7 single reminder dispatch
        clock.SetUtcNow(tPlus7);
        var run2 = await dispatchService.DispatchPendingAndRemindersAsync();

        // Act 3: T+8 silence (no second reminder)
        clock.SetUtcNow(tPlus8);
        var run3 = await dispatchService.DispatchPendingAndRemindersAsync();

        // Assert
        run1.InitialEmailsSent.Should().Be(1);
        run1.ReminderEmailsSent.Should().Be(0);
        run2.InitialEmailsSent.Should().Be(0);
        run2.ReminderEmailsSent.Should().Be(1);
        run3.InitialEmailsSent.Should().Be(0);
        run3.ReminderEmailsSent.Should().Be(0);

        sentEmails.Should().HaveCount(2);
        var initialEmail = sentEmails[0];
        var reminderEmail = sentEmails[1];

        initialEmail.Req.TemplateType.Should().Be(NotificationTemplates.ReviewRequest);
        initialEmail.Rendered.Subject.Should().Contain("Comparte tu experiencia en Oasis Grand Hall");
        initialEmail.Rendered.HtmlBody.Should().Contain("lang=\"es-US\"");
        initialEmail.Req.Tokens["ReviewUrl"].Should().StartWith("https://oasisgrandhall.com/reviews/submit/");
        initialEmail.Req.Tokens["ReviewUrl"].Should().NotContain("maria");
        initialEmail.Req.Tokens["OptOutUrl"].Should().StartWith("https://oasisgrandhall.com/reviews/opt-out/");
        initialEmail.Req.Tokens["OptOutUrl"].Should().NotContain("maria");

        reminderEmail.Req.TemplateType.Should().Be(NotificationTemplates.ReviewReminder);
        reminderEmail.Rendered.Subject.Should().Contain("Recordatorio:");
        reminderEmail.Rendered.PlainTextBody.Should().Contain("único recordatorio");

        var t2RawToken = ExtractLastSegment(initialEmail.Req.Tokens["ReviewUrl"]);
        var t7RawToken = ExtractLastSegment(reminderEmail.Req.Tokens["ReviewUrl"]);
        t2RawToken.Should().NotBe(t7RawToken);

        await using (var verifyDb = new AppDbContext(options, tenantContext))
        {
            var storedReq = await verifyDb.ReviewRequests.SingleAsync();
            storedReq.Status.Should().Be(ReviewRequestStatuses.Reminded);
            storedReq.TokenHash.Should().Be(ReviewTokenUtility.HashToken(t2RawToken));
            storedReq.ReminderTokenHash.Should().Be(ReviewTokenUtility.HashToken(t7RawToken));
            storedReq.TokenHash.Should().NotContain(t2RawToken);
            storedReq.ReminderTokenHash.Should().NotContain(t7RawToken);

            var audits = (await verifyDb.ReviewAuditEntries.ToListAsync())
                .OrderBy(a => a.CreatedAtUtc)
                .ToList();
            audits.Select(a => a.Action).Should().ContainInOrder(
                ReviewAuditActions.RequestSent,
                ReviewAuditActions.RequestReminded);
        }

        // Verify BOTH T+2 and T+7 raw tokens remain Valid in ReviewSubmissionService!
        var submissionService = new ReviewSubmissionService(
            new SqliteDbContextFactory(options, tenantContext),
            tenantContext,
            new NoOpReviewCaptchaVerifier(Options.Create(new ReviewPolicyOptions())),
            Options.Create(new ReviewPolicyOptions()),
            clock,
            NullLogger<ReviewSubmissionService>.Instance);

        (await submissionService.GetFormByTokenAsync(t2RawToken)).Value!.State.Should().Be(ReviewTokenLookupStates.Valid);
        (await submissionService.GetFormByTokenAsync(t7RawToken)).Value!.State.Should().Be(ReviewTokenLookupStates.Valid);
    }

    [Fact]
    public async Task SignedOptOut_WorksAfterReviewTokenExpiry_EnforcesTenantIsolation_AndIsIdempotent()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var now = new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);

        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var resExpiredId = Guid.NewGuid();
        var resLiveId = Guid.NewGuid();
        var rawOptOutToken = ReviewTokenUtility.GenerateSecureToken();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.AddRange(
                CreateTenant(venueAId, "venue-a", "Oasis Grand Hall", now),
                CreateTenant(venueBId, "venue-b", "Other Hall", now));
            setupDb.Leads.Add(CreateLead(leadId, venueAId, "Ana Perez", "ana@example.com", now));
            setupDb.EventReservations.AddRange(
                CreateReservation(resExpiredId, venueAId, leadId, new DateOnly(2026, 11, 1), ReservationStatuses.Completed, "Gold", "es-US", now),
                CreateReservation(resLiveId, venueAId, leadId, new DateOnly(2026, 12, 25), ReservationStatuses.Completed, "Silver", "es-US", now));
            setupDb.ReviewRequests.AddRange(
                new ReviewRequest
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueAId,
                    SubjectType = ReviewSubjectTypes.Venue,
                    SubjectId = venueAId,
                    ReservationId = resExpiredId,
                    CustomerEmailSnapshot = "ana@example.com",
                    CustomerEmailHash = ReviewTokenUtility.HashEmail("ana@example.com"),
                    Locale = "es-US",
                    TokenHash = ReviewTokenUtility.HashToken(ReviewTokenUtility.GenerateSecureToken()),
                    OptOutTokenHash = ReviewTokenUtility.HashToken(rawOptOutToken),
                    Status = ReviewRequestStatuses.Sent,
                    ExpiresAtUtc = now.AddDays(-5), // Expired review token!
                    CreatedAtUtc = now.AddDays(-35),
                    UpdatedAtUtc = now.AddDays(-35)
                },
                new ReviewRequest
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueAId,
                    SubjectType = ReviewSubjectTypes.Venue,
                    SubjectId = venueAId,
                    ReservationId = resLiveId,
                    CustomerEmailSnapshot = "ana@example.com",
                    CustomerEmailHash = ReviewTokenUtility.HashEmail("ana@example.com"),
                    Locale = "es-US",
                    Status = ReviewRequestStatuses.Created,
                    ExpiresAtUtc = now.AddDays(25),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });
            await setupDb.SaveChangesAsync();
        }

        var notifications = Substitute.For<INotificationService>();
        var venueBContext = CreateTenantContext(venueBId, "venue-b", "Other Hall");
        var venueBDispatch = CreateDispatchService(options, venueBContext, notifications, clock);

        // Cross-tenant attempt must fail cleanly with zero state mutation
        var crossTenant = await venueBDispatch.OptOutByTokenAsync(rawOptOutToken);
        crossTenant.Value!.State.Should().Be(ReviewOptOutStates.Invalid);

        // Venue A opt-out succeeds even though the review link expired 5 days ago
        var venueAContext = CreateTenantContext(venueAId, "venue-a", "Oasis Grand Hall");
        var venueADispatch = CreateDispatchService(options, venueAContext, notifications, clock);

        var firstOptOut = await venueADispatch.OptOutByTokenAsync(rawOptOutToken);
        var secondOptOut = await venueADispatch.OptOutByTokenAsync(rawOptOutToken);

        firstOptOut.Succeeded.Should().BeTrue();
        firstOptOut.Value!.State.Should().Be(ReviewOptOutStates.OptedOut);
        firstOptOut.Value.Locale.Should().Be("es-US");
        firstOptOut.Value.VenueName.Should().Be("Oasis Grand Hall");

        secondOptOut.Succeeded.Should().BeTrue();
        secondOptOut.Value!.State.Should().Be(ReviewOptOutStates.AlreadyOptedOut);

        await using var verifyDb = new AppDbContext(options, venueAContext);
        (await verifyDb.ReviewOptOuts.CountAsync()).Should().Be(1);
        var allRequests = await verifyDb.ReviewRequests.ToListAsync();
        allRequests.Should().OnlyContain(r => r.Status == ReviewRequestStatuses.OptedOut);
        (await verifyDb.ReviewAuditEntries.CountAsync(a => a.Action == ReviewAuditActions.OptOutRecorded)).Should().Be(1);
    }

    [Fact]
    public async Task ManualSendOrResend_EnforcesAuthorization_RespectsOptOut_AndTracksAuditAndHashes()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var now = new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var venueId = Guid.NewGuid();
        var managerUserId = Guid.NewGuid();
        var readOnlyUserId = Guid.NewGuid();
        var leadEligibleId = Guid.NewGuid();
        var leadOptedOutId = Guid.NewGuid();
        var resEligibleId = Guid.NewGuid();
        var resOptedOutId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Oasis Grand Hall", now));
            setupDb.VenueReviewSettings.Add(CreateSettings(venueId, enabled: true, reminderEnabled: true, now));
            setupDb.Leads.AddRange(
                CreateLead(leadEligibleId, venueId, "David Lee", "david@example.com", now),
                CreateLead(leadOptedOutId, venueId, "Opt Out Guest", "optout@example.com", now));
            setupDb.EventReservations.AddRange(
                CreateReservation(resEligibleId, venueId, leadEligibleId, new DateOnly(2026, 12, 25), ReservationStatuses.Completed, "Gold", "en-US", now),
                CreateReservation(resOptedOutId, venueId, leadOptedOutId, new DateOnly(2026, 12, 25), ReservationStatuses.Completed, "Gold", "en-US", now));
            setupDb.ReviewOptOuts.Add(new ReviewOptOut
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                EmailHash = ReviewTokenUtility.HashEmail("optout@example.com"),
                Source = ReviewOptOutSources.EmailLink,
                OptedOutAtUtc = now.AddDays(-1)
            });
            await setupDb.SaveChangesAsync();
        }

        var sentTemplates = new List<string>();
        var notifications = Substitute.For<INotificationService>();
        notifications.SendTemplatedEmailForTenantAsync(
                Arg.Any<Guid>(),
                Arg.Any<SendTemplatedEmailRequest>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var req = call.ArgAt<SendTemplatedEmailRequest>(1);
                sentTemplates.Add(req.TemplateType);
                return NotificationResult.Ok(new NotificationDispatchResponse(
                    Guid.NewGuid(), NotificationChannels.Email, EmailProviders.Stub, req.TemplateType, req.ToEmail, "Sent", "id", null, now));
            });

        var tenantContext = CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall");

        // 1. ReadOnly user is rejected (403)
        var readOnlyUser = Substitute.For<ICurrentUserService>();
        readOnlyUser.IsAuthenticated.Returns(true);
        readOnlyUser.UserId.Returns(readOnlyUserId);
        var readOnlyMembership = Substitute.For<IVenueMembershipService>();
        readOnlyMembership.GetMembershipAsync(readOnlyUserId, venueId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(Guid.NewGuid(), readOnlyUserId, "ro@example.com", "ReadOnly Staff", venueId, "venue-a", "Oasis Grand Hall", VenueMembershipRoles.ReadOnly, false, true, now, now));

        var readOnlyDispatch = CreateDispatchService(options, tenantContext, notifications, clock, readOnlyUser, readOnlyMembership);
        (await readOnlyDispatch.ManualSendOrResendAsync(resEligibleId)).StatusCode.Should().Be(403);

        // 2. Vendor role is rejected (403)
        var vendorUser = Substitute.For<ICurrentUserService>();
        vendorUser.IsAuthenticated.Returns(true);
        vendorUser.UserId.Returns(Guid.NewGuid());
        vendorUser.IsInRole(AppRoles.Vendor).Returns(true);
        var vendorDispatch = CreateDispatchService(options, tenantContext, notifications, clock, vendorUser);
        (await vendorDispatch.ManualSendOrResendAsync(resEligibleId)).StatusCode.Should().Be(403);

        // 3. Venue Manager: blocked on opted-out booking (409), succeeds on eligible booking twice (initial + reminder preserving TokenHash)
        var managerUser = Substitute.For<ICurrentUserService>();
        managerUser.IsAuthenticated.Returns(true);
        managerUser.UserId.Returns(managerUserId);
        var managerMembership = Substitute.For<IVenueMembershipService>();
        managerMembership.GetMembershipAsync(managerUserId, venueId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(Guid.NewGuid(), managerUserId, "mgr@example.com", "Venue Manager", venueId, "venue-a", "Oasis Grand Hall", VenueMembershipRoles.Manager, false, true, now, now));

        var managerDispatch = CreateDispatchService(options, tenantContext, notifications, clock, managerUser, managerMembership);

        var optOutSend = await managerDispatch.ManualSendOrResendAsync(resOptedOutId);
        optOutSend.Succeeded.Should().BeFalse();
        optOutSend.StatusCode.Should().Be(409);

        var firstSend = await managerDispatch.ManualSendOrResendAsync(resEligibleId);
        firstSend.Succeeded.Should().BeTrue();
        firstSend.Value!.Status.Should().Be(ReviewRequestStatuses.Sent);
        firstSend.Value.IsReminder.Should().BeFalse();

        string originalTokenHash;
        await using (var midDb = new AppDbContext(options, tenantContext))
        {
            var req = await midDb.ReviewRequests.SingleAsync();
            req.IsManualSend.Should().BeTrue();
            originalTokenHash = req.TokenHash!;
            originalTokenHash.Should().NotBeNullOrWhiteSpace();
        }

        var resend = await managerDispatch.ManualSendOrResendAsync(resEligibleId);
        resend.Succeeded.Should().BeTrue();
        resend.Value!.Status.Should().Be(ReviewRequestStatuses.Reminded);
        resend.Value.IsReminder.Should().BeTrue();

        sentTemplates.Should().Equal(NotificationTemplates.ReviewRequest, NotificationTemplates.ReviewReminder);

        await using var verifyDb = new AppDbContext(options, tenantContext);
        var finalReq = await verifyDb.ReviewRequests.SingleAsync();
        finalReq.TokenHash.Should().Be(originalTokenHash);
        finalReq.ReminderTokenHash.Should().NotBeNullOrWhiteSpace();
        finalReq.ReminderTokenHash.Should().NotBe(originalTokenHash);

        var audits = await verifyDb.ReviewAuditEntries.ToListAsync();
        audits.Should().HaveCount(2);
        audits.Should().OnlyContain(a => a.ActorUserId == managerUserId && a.ActorRole == VenueMembershipRoles.Manager);
    }

    [Fact]
    public void PublicReviewOptOut_AndVenueAdminPipeline_RenderLocalizedOptOutAndBookingControls()
    {
        using var ctx = new TestContext();

        var dispatchService = Substitute.For<IReviewDispatchService>();
        dispatchService.OptOutByTokenAsync("opt-es", Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(new ReviewOptOutResponse(ReviewOptOutStates.OptedOut, "Oasis Grand Hall", "es-US")));
        dispatchService.OptOutByTokenAsync("opt-bad", Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(new ReviewOptOutResponse(ReviewOptOutStates.Invalid, "Oasis Grand Hall", "en-US")));

        ctx.Services.AddSingleton(dispatchService);

        var optOutCut = ctx.RenderComponent<PublicReviewOptOut>(p => p.Add(x => x.Token, "opt-es"));
        var page = optOutCut.Find("[data-testid='public-review-optout-page']");
        page.GetAttribute("lang").Should().Be("es-US");
        optOutCut.Find("[data-testid='review-optout-state-confirmed']").TextContent
            .Should().Contain("Has cancelado las solicitudes de reseña")
            .And.Contain("Oasis Grand Hall");

        var invalidCut = ctx.RenderComponent<PublicReviewOptOut>(p => p.Add(x => x.Token, "opt-bad"));
        invalidCut.Find("[data-testid='review-optout-state-invalid']").Should().NotBeNull();

        // VenueAdminPipeline booking card controls
        var eligibleResId = Guid.NewGuid();
        var optedOutResId = Guid.NewGuid();
        var pipelineService = Substitute.For<IPipelineService>();
        pipelineService.GetLeadsAsync(null, Arg.Any<CancellationToken>())
            .Returns(PipelineResult.Ok<IReadOnlyList<AdminLeadResponse>>([]));
        pipelineService.GetReservationsAsync(null, Arg.Any<CancellationToken>())
            .Returns(PipelineResult.Ok<IReadOnlyList<AdminReservationResponse>>(
            [
                new AdminReservationResponse(eligibleResId, Guid.NewGuid(), null, "Maria Garcia", "maria@example.com", new DateOnly(2026, 12, 20), [], null, "Gold", [], ReservationStatuses.Completed, 500000, 50000, null, DateTimeOffset.UtcNow),
                new AdminReservationResponse(optedOutResId, Guid.NewGuid(), null, "Opted Guest", "opt@example.com", new DateOnly(2026, 12, 21), [], null, "Silver", [], ReservationStatuses.Completed, 300000, 50000, null, DateTimeOffset.UtcNow)
            ]));

        dispatchService.GetBookingReviewStatusesAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok<IReadOnlyDictionary<Guid, BookingReviewStatusResponse>>(
                new Dictionary<Guid, BookingReviewStatusResponse>
                {
                    [eligibleResId] = new(eligibleResId, "NotSent", IsOptedOut: false, ReviewsEnabled: true, CanManualSend: true, IsResend: false, null, null, null),
                    [optedOutResId] = new(optedOutResId, ReviewRequestStatuses.OptedOut, IsOptedOut: true, ReviewsEnabled: true, CanManualSend: false, IsResend: false, null, null, null)
                }));

        dispatchService.ManualSendOrResendAsync(eligibleResId, Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(new ManualSendReviewResponse(Guid.NewGuid(), eligibleResId, ReviewRequestStatuses.Sent, false, DateTimeOffset.UtcNow)));

        using var pipeCtx = new TestContext();
        pipeCtx.Services.AddSingleton(dispatchService);
        pipeCtx.Services.AddSingleton(pipelineService);

        var pipeCut = pipeCtx.RenderComponent<VenueAdminPipeline>();

        // Opted-out booking displays ONLY the "Opted out" badge and NO send button
        pipeCut.Find($"[data-testid='booking-review-opted-out-{optedOutResId}']").TextContent.Should().Be("Opted out");
        pipeCut.FindAll($"[data-testid='booking-review-send-btn-{optedOutResId}']").Should().BeEmpty();

        // Eligible booking displays Send Review Link button and invokes ManualSendOrResendAsync
        var sendBtn = pipeCut.Find($"[data-testid='booking-review-send-btn-{eligibleResId}']");
        sendBtn.TextContent.Should().Contain("Send Review Link");
        sendBtn.Click();

        dispatchService.Received(1).ManualSendOrResendAsync(eligibleResId, Arg.Any<CancellationToken>());
    }

    private static ReviewDispatchService CreateDispatchService(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenantContext,
        INotificationService notificationService,
        TimeProvider clock,
        ICurrentUserService? currentUser = null,
        IVenueMembershipService? membershipService = null)
    {
        var dbFactory = new SqliteDbContextFactory(options, tenantContext);
        var localizer = new UiStringLocalizer(
            dbFactory,
            new LanguageContext(),
            new MemoryCache(new MemoryCacheOptions()),
            clock);

        var user = currentUser ?? Substitute.For<ICurrentUserService>();
        var membership = membershipService ?? Substitute.For<IVenueMembershipService>();

        return new ReviewDispatchService(
            dbFactory,
            tenantContext,
            user,
            membership,
            notificationService,
            localizer,
            Options.Create(new ReviewPolicyOptions()),
            Options.Create(new TenancyOptions()),
            clock,
            NullLogger<ReviewDispatchService>.Instance);
    }

    private static string ExtractLastSegment(string url) =>
        url.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1];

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

    private static VenueReviewSettings CreateSettings(Guid tenantId, bool enabled, bool reminderEnabled, DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Enabled = enabled,
            RequestDelayDays = 2,
            ReminderEnabled = reminderEnabled,
            ReminderDelayDays = 7,
            TokenExpiryDays = 30,
            AutoPublish = false,
            PhotosAllowed = false,
            HideWhenEmpty = true,
            ShowAggregateRating = true,
            ShowRatingDistribution = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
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

    private static EventReservation CreateReservation(
        Guid id,
        Guid tenantId,
        Guid leadId,
        DateOnly eventDate,
        string status,
        string packageName,
        string? bookingLocale,
        DateTimeOffset now) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            LeadId = leadId,
            EventDate = eventDate,
            Status = status,
            PackageName = packageName,
            SelectedSpaceIdsJson = "[]",
            BookingLocale = bookingLocale,
            CreatedAtUtc = now
        };

    private sealed class SqliteDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;
        public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
