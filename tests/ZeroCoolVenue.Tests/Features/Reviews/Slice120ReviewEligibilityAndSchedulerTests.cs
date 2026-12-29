using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Features.Payments;
using ZeroCoolVenue.Web.Features.Pipeline;
using ZeroCoolVenue.Web.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Reviews;

public sealed class Slice120ReviewEligibilityAndSchedulerTests
{
    [Fact]
    public async Task CheckoutAndPipeline_CaptureBookingLocaleInvisibly_AndAcceptCompletedAndNoShowStatuses()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", "America/Chicago", now));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Ana Morales", "ana@example.com", now));
            await setupDb.SaveChangesAsync();
        }

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(venueId, "venue-a", "Venue A", "America/Chicago"));
        var dbFactory = new SqliteDbContextFactory(options, tenantContext);

        var languageContext = Substitute.For<ILanguageContext>();
        languageContext.CurrentCultureCode.Returns("es-US");

        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(false);

        var provider = Substitute.For<IPaymentProvider>();
        provider.CreateCheckoutSessionAsync(Arg.Any<ProviderCheckoutRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ProviderCheckoutResult(
                ProviderName: PaymentProviders.Stub,
                ExternalCheckoutId: "cs_test_120",
                CheckoutUrl: "https://example.test/checkout/120"));

        var providerFactory = Substitute.For<IPaymentProviderFactory>();
        providerFactory.CreateProvider(Arg.Any<TenantPaymentProviderConfig>()).Returns(provider);

        var paymentService = new PaymentService(
            dbFactory,
            tenantContext,
            currentUser,
            providerFactory,
            Substitute.For<INotificationService>(),
            Options.Create(new PaymentOptions()),
            new EphemeralDataProtectionProvider(),
            new FixedTimeProvider(now),
            NullLogger<PaymentService>.Instance,
            languageContext: languageContext);

        var checkoutEventDate = new DateOnly(2027, 2, 14);
        var checkoutResult = await paymentService.CreateCheckoutSessionAsync(new CreateCheckoutRequest(
            ReservationId: null,
            PaymentType: PaymentTypes.Deposit,
            FullName: "Carlos Rivera",
            Email: "carlos@example.com",
            Phone: null,
            EventType: "Wedding",
            EventDate: checkoutEventDate,
            PackageId: null,
            PackageName: "Grand Hall",
            AcceptedNonRefundableTerms: true,
            SuccessUrl: "/payment?status=success",
            CancelUrl: "/payment?status=cancelled"));

        checkoutResult.Succeeded.Should().BeTrue();
        checkoutResult.Value.Should().NotBeNull();
        checkoutResult.Value!.ReservationId.Should().NotBeNull();

        var calendarSync = Substitute.For<ICalendarSyncService>();
        calendarSync.GetBusySlotsAsync(Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<CalendarBusySlot>());

        languageContext.CurrentCultureCode.Returns("bn");

        var pipelineService = new PipelineService(
            dbFactory,
            tenantContext,
            currentUser,
            calendarSync,
            new FixedTimeProvider(now),
            languageContext);

        var pipelineEventDate = new DateOnly(2027, 3, 20);
        var createResResult = await pipelineService.CreateReservationAsync(new CreateReservationRequest(
            LeadId: leadId,
            EventDate: pipelineEventDate,
            SelectedSpaceIds: null,
            PackageId: null,
            PackageName: "Garden Pavilion",
            SelectedOptions: null,
            Status: ReservationStatuses.Completed,
            TotalContractCents: 250000,
            DepositPaidCents: 50000));

        createResResult.Succeeded.Should().BeTrue();
        createResResult.Value!.Status.Should().Be(ReservationStatuses.Completed);

        var updateToNoShow = await pipelineService.UpdateReservationStatusAsync(
            createResResult.Value.Id,
            new UpdateReservationStatusRequest(ReservationStatuses.NoShow));

        updateToNoShow.Succeeded.Should().BeTrue();
        updateToNoShow.Value!.Status.Should().Be(ReservationStatuses.NoShow);

        // Completed and NoShow must NOT block date availability.
        var availability = await pipelineService.CheckDateAvailabilityAsync(pipelineEventDate);
        availability.Succeeded.Should().BeTrue();
        availability.Value!.IsAvailable.Should().BeTrue();

        await using var verifyDb = new AppDbContext(options, new TenantContext());
        var checkoutReservation = await verifyDb.EventReservations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstAsync(r => r.Id == checkoutResult.Value.ReservationId!.Value);
        checkoutReservation.BookingLocale.Should().Be("es-US");

        var pipelineReservation = await verifyDb.EventReservations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstAsync(r => r.Id == createResResult.Value.Id);
        pipelineReservation.BookingLocale.Should().Be("bn");
    }

    [Fact]
    public async Task DisabledVenue_ProducesZeroRequestsAndZeroAuditEntries()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        // 14:00 America/Chicago (CST, UTC-6)
        var now = new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);
        var venueMissingSettings = Guid.NewGuid();
        var venueDisabled = Guid.NewGuid();
        var leadA = Guid.NewGuid();
        var leadB = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.AddRange(
                CreateTenant(venueMissingSettings, "venue-no-settings", "No Settings Venue", "America/Chicago", now),
                CreateTenant(venueDisabled, "venue-disabled", "Disabled Venue", "America/Chicago", now));

            setupDb.VenueReviewSettings.Add(new VenueReviewSettings
            {
                Id = Guid.NewGuid(),
                TenantId = venueDisabled,
                Enabled = false,
                RequestDelayDays = 2,
                ReminderEnabled = true,
                ReminderDelayDays = 7,
                TokenExpiryDays = 30,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            setupDb.Leads.AddRange(
                CreateLead(leadA, venueMissingSettings, "Guest A", "guesta@example.com", now),
                CreateLead(leadB, venueDisabled, "Guest B", "guestb@example.com", now));

            setupDb.EventReservations.AddRange(
                CreateReservation(Guid.NewGuid(), venueMissingSettings, leadA, new DateOnly(2026, 12, 27), ReservationStatuses.Completed, "en-US", now),
                CreateReservation(Guid.NewGuid(), venueDisabled, leadB, new DateOnly(2026, 12, 27), ReservationStatuses.Completed, "es-US", now));

            await setupDb.SaveChangesAsync();
        }

        var scheduler = CreateScheduler(options, now);
        var result = await scheduler.SweepEligibleBookingsAsync();

        result.VenuesEvaluated.Should().Be(2);
        result.VenuesEnabled.Should().Be(0);
        result.RequestsCreated.Should().Be(0);
        result.SkippedCount.Should().Be(0);

        await using var verifyDb = new AppDbContext(options, new TenantContext());
        (await verifyDb.ReviewRequests.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await verifyDb.ReviewAuditEntries.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task EligibleBookings_CreateRequestsIdempotently_WithBookingLocaleOrDefaultFallback()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero); // 14:00 Chicago
        var venueId = Guid.NewGuid();
        var lead1 = Guid.NewGuid();
        var lead2 = Guid.NewGuid();
        var lead3 = Guid.NewGuid();
        var res1 = Guid.NewGuid();
        var res2 = Guid.NewGuid();
        var res3 = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-enabled", "Enabled Venue", "America/Chicago", now));
            setupDb.VenueReviewSettings.Add(CreateEnabledSettings(venueId, requestDelayDays: 2, tokenExpiryDays: 30, now));
            setupDb.Leads.AddRange(
                CreateLead(lead1, venueId, "Maria Lopez", "Maria@Example.com", now),
                CreateLead(lead2, venueId, "John Smith", "john@example.com", now),
                CreateLead(lead3, venueId, "Sita Gurung", "sita@example.com", now));
            setupDb.EventReservations.AddRange(
                CreateReservation(res1, venueId, lead1, new DateOnly(2026, 12, 27), ReservationStatuses.Contracted, "es-US", now),
                CreateReservation(res2, venueId, lead2, new DateOnly(2026, 12, 26), ReservationStatuses.Completed, null, now),
                CreateReservation(res3, venueId, lead3, new DateOnly(2026, 12, 25), ReservationStatuses.DateHeld, "ne", now));
            await setupDb.SaveChangesAsync();
        }

        var scheduler = CreateScheduler(options, now);

        var firstRun = await scheduler.SweepEligibleBookingsAsync();
        firstRun.DryRun.Should().BeFalse();
        firstRun.VenuesEnabled.Should().Be(1);
        firstRun.RequestsCreated.Should().Be(3);
        firstRun.SkippedCount.Should().Be(0);
        firstRun.ExistingRequestCount.Should().Be(0);

        await using (var verifyDb = new AppDbContext(options, new TenantContext()))
        {
            var requests = await verifyDb.ReviewRequests.IgnoreQueryFilters().AsNoTracking().ToListAsync();
            requests.Should().HaveCount(3);
            requests.Should().OnlyContain(r =>
                r.Status == ReviewRequestStatuses.Created
                && r.SubjectType == ReviewSubjectTypes.Venue
                && r.SubjectId == venueId
                && r.TokenHash == null
                && r.ReminderTokenHash == null
                && r.OptOutTokenHash == null
                && r.ExpiresAtUtc.HasValue);

            var req1 = requests.Single(r => r.ReservationId == res1);
            req1.Locale.Should().Be("es-US");
            req1.CustomerEmailSnapshot.Should().Be("maria@example.com");
            req1.CustomerEmailHash.Should().Be(ReviewTokenUtility.HashEmail("Maria@Example.com"));
            req1.ExpiresAtUtc!.Value.Should().BeAfter(now.AddDays(27));

            var req2 = requests.Single(r => r.ReservationId == res2);
            req2.Locale.Should().Be(LocalizationDefaults.DefaultCultureCode);

            var req3 = requests.Single(r => r.ReservationId == res3);
            req3.Locale.Should().Be("ne");

            var audits = await verifyDb.ReviewAuditEntries.IgnoreQueryFilters().AsNoTracking().ToListAsync();
            audits.Should().HaveCount(3);
            audits.Should().OnlyContain(a =>
                a.Action == ReviewAuditActions.RequestCreated
                && a.ToStatus == ReviewRequestStatuses.Created);
        }

        var secondRun = await scheduler.SweepEligibleBookingsAsync();
        secondRun.RequestsCreated.Should().Be(0);
        secondRun.SkippedCount.Should().Be(0);
        secondRun.ExistingRequestCount.Should().Be(3);

        await using (var verifyDb = new AppDbContext(options, new TenantContext()))
        {
            (await verifyDb.ReviewRequests.IgnoreQueryFilters().CountAsync()).Should().Be(3);
            (await verifyDb.ReviewAuditEntries.IgnoreQueryFilters().CountAsync()).Should().Be(3);
        }
    }

    [Fact]
    public async Task IneligibleBookings_RecordDeterministicSkipReasons_WithoutDuplicatingOnRerun()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero); // 14:00 Chicago
        var venueId = Guid.NewGuid();
        var eventDate = new DateOnly(2026, 12, 27);

        var resCancelled = Guid.NewGuid();
        var resNoShow = Guid.NewGuid();
        var resUnpaid = Guid.NewGuid();
        var resFullyRefunded = Guid.NewGuid();
        var resMissingEmail = Guid.NewGuid();
        var resOptedOut = Guid.NewGuid();
        var resAlreadyReviewed = Guid.NewGuid();
        var resPartialRefundEligible = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-skips", "Skips Venue", "America/Chicago", now));
            setupDb.VenueReviewSettings.Add(CreateEnabledSettings(venueId, requestDelayDays: 2, tokenExpiryDays: 30, now));

            var leadCancelled = CreateLead(Guid.NewGuid(), venueId, "Cancelled Guest", "cancelled@example.com", now);
            var leadNoShow = CreateLead(Guid.NewGuid(), venueId, "NoShow Guest", "noshow@example.com", now);
            var leadUnpaid = CreateLead(Guid.NewGuid(), venueId, "Unpaid Guest", "unpaid@example.com", now);
            var leadRefunded = CreateLead(Guid.NewGuid(), venueId, "Refunded Guest", "refunded@example.com", now);
            var leadNoEmail = CreateLead(Guid.NewGuid(), venueId, "NoEmail Guest", "not-an-email", now);
            var leadOptOut = CreateLead(Guid.NewGuid(), venueId, "OptOut Guest", "optout@example.com", now);
            var leadReviewed = CreateLead(Guid.NewGuid(), venueId, "Reviewed Guest", "reviewed@example.com", now);
            var leadPartialRefund = CreateLead(Guid.NewGuid(), venueId, "Partial Refund Guest", "partial@example.com", now);

            setupDb.Leads.AddRange(
                leadCancelled, leadNoShow, leadUnpaid, leadRefunded,
                leadNoEmail, leadOptOut, leadReviewed, leadPartialRefund);

            setupDb.EventReservations.AddRange(
                CreateReservation(resCancelled, venueId, leadCancelled.Id, eventDate, ReservationStatuses.Cancelled, "en-US", now),
                CreateReservation(resNoShow, venueId, leadNoShow.Id, eventDate, ReservationStatuses.NoShow, "en-US", now),
                CreateReservation(resUnpaid, venueId, leadUnpaid.Id, eventDate, ReservationStatuses.PendingDeposit, "en-US", now),
                CreateReservation(resFullyRefunded, venueId, leadRefunded.Id, eventDate, ReservationStatuses.Contracted, "en-US", now),
                CreateReservation(resMissingEmail, venueId, leadNoEmail.Id, eventDate, ReservationStatuses.Completed, "en-US", now),
                CreateReservation(resOptedOut, venueId, leadOptOut.Id, eventDate, ReservationStatuses.Completed, "en-US", now),
                CreateReservation(resAlreadyReviewed, venueId, leadReviewed.Id, eventDate, ReservationStatuses.Completed, "en-US", now),
                CreateReservation(resPartialRefundEligible, venueId, leadPartialRefund.Id, eventDate.AddDays(-1), ReservationStatuses.Contracted, "en-US", now));

            setupDb.Payments.AddRange(
                new Payment
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueId,
                    ReservationId = resFullyRefunded,
                    LeadId = leadRefunded.Id,
                    Provider = PaymentProviders.Stub,
                    ExternalCheckoutId = "cs_ref_1",
                    PaymentType = PaymentTypes.Deposit,
                    AmountCents = 50000,
                    Currency = "usd",
                    Status = PaymentStatuses.Refunded,
                    TermsAcceptedAtUtc = now.AddDays(-10),
                    CreatedAtUtc = now.AddDays(-10)
                },
                new Payment
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueId,
                    ReservationId = resPartialRefundEligible,
                    LeadId = leadPartialRefund.Id,
                    Provider = PaymentProviders.Stub,
                    ExternalCheckoutId = "cs_part_1",
                    PaymentType = PaymentTypes.Deposit,
                    AmountCents = 50000,
                    Currency = "usd",
                    Status = PaymentStatuses.Succeeded,
                    TermsAcceptedAtUtc = now.AddDays(-10),
                    CreatedAtUtc = now.AddDays(-10)
                },
                new Payment
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueId,
                    ReservationId = resPartialRefundEligible,
                    LeadId = leadPartialRefund.Id,
                    Provider = PaymentProviders.Stub,
                    ExternalCheckoutId = "cs_part_2",
                    PaymentType = PaymentTypes.Balance,
                    AmountCents = 10000,
                    Currency = "usd",
                    Status = PaymentStatuses.Refunded,
                    TermsAcceptedAtUtc = now.AddDays(-9),
                    CreatedAtUtc = now.AddDays(-9)
                });

            setupDb.ReviewOptOuts.Add(new ReviewOptOut
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                EmailHash = ReviewTokenUtility.HashEmail("OPTOUT@example.com"),
                Source = ReviewOptOutSources.EmailLink,
                OptedOutAtUtc = now.AddDays(-1)
            });

            setupDb.Reviews.Add(new Review
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = resAlreadyReviewed,
                Source = ReviewSources.VerifiedBooking,
                Rating = 5,
                ReviewText = "Wonderful hall!",
                AuthorDisplayName = "Reviewed G.",
                AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
                Status = ReviewStatuses.Pending,
                SubmittedAtUtc = now.AddHours(-3),
                CreatedAtUtc = now.AddHours(-3),
                UpdatedAtUtc = now.AddHours(-3)
            });

            await setupDb.SaveChangesAsync();
        }

        var scheduler = CreateScheduler(options, now);

        var firstRun = await scheduler.SweepEligibleBookingsAsync();
        firstRun.RequestsCreated.Should().Be(1);
        firstRun.SkippedCount.Should().Be(7);

        await using (var verifyDb = new AppDbContext(options, new TenantContext()))
        {
            var rows = await verifyDb.ReviewRequests.IgnoreQueryFilters().AsNoTracking().ToListAsync();
            rows.Should().HaveCount(8);

            rows.Single(r => r.ReservationId == resPartialRefundEligible).Status.Should().Be(ReviewRequestStatuses.Created);
            rows.Single(r => r.ReservationId == resCancelled).SkipReason.Should().Be(ReviewRequestSkipReasons.BookingCancelled);
            rows.Single(r => r.ReservationId == resNoShow).SkipReason.Should().Be(ReviewRequestSkipReasons.BookingNoShow);
            rows.Single(r => r.ReservationId == resUnpaid).SkipReason.Should().Be(ReviewRequestSkipReasons.BookingUnpaid);
            rows.Single(r => r.ReservationId == resFullyRefunded).SkipReason.Should().Be(ReviewRequestSkipReasons.FullyRefunded);
            rows.Single(r => r.ReservationId == resMissingEmail).SkipReason.Should().Be(ReviewRequestSkipReasons.MissingEmail);
            rows.Single(r => r.ReservationId == resOptedOut).SkipReason.Should().Be(ReviewRequestSkipReasons.OptedOut);
            rows.Single(r => r.ReservationId == resAlreadyReviewed).SkipReason.Should().Be(ReviewRequestSkipReasons.AlreadyReviewed);
        }

        var secondRun = await scheduler.SweepEligibleBookingsAsync();
        secondRun.RequestsCreated.Should().Be(0);

        await using (var verifyDb = new AppDbContext(options, new TenantContext()))
        {
            (await verifyDb.ReviewRequests.IgnoreQueryFilters().CountAsync()).Should().Be(8);
        }
    }

    [Fact]
    public async Task VenueLocalSendWindow_AndEligibilityTimingBoundaries_AreEnforced()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var earlyMorningChicagoUtc = new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero); // 03:00 CST
        var afternoonChicagoUtc = new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);   // 14:00 CST
        var venueId = Guid.NewGuid();
        var resTooRecent = Guid.NewGuid();
        var resEligible = Guid.NewGuid();
        var resTooOld = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-window", "Window Venue", "America/Chicago", earlyMorningChicagoUtc));
            setupDb.VenueReviewSettings.Add(CreateEnabledSettings(venueId, requestDelayDays: 2, tokenExpiryDays: 30, earlyMorningChicagoUtc));

            var lead1 = CreateLead(Guid.NewGuid(), venueId, "Recent Guest", "recent@example.com", earlyMorningChicagoUtc);
            var lead2 = CreateLead(Guid.NewGuid(), venueId, "Eligible Guest", "eligible@example.com", earlyMorningChicagoUtc);
            var lead3 = CreateLead(Guid.NewGuid(), venueId, "Old Guest", "old@example.com", earlyMorningChicagoUtc);
            setupDb.Leads.AddRange(lead1, lead2, lead3);

            setupDb.EventReservations.AddRange(
                CreateReservation(resTooRecent, venueId, lead1.Id, new DateOnly(2026, 12, 28), ReservationStatuses.Completed, "en-US", earlyMorningChicagoUtc),
                CreateReservation(resEligible, venueId, lead2.Id, new DateOnly(2026, 12, 27), ReservationStatuses.Completed, "en-US", earlyMorningChicagoUtc),
                CreateReservation(resTooOld, venueId, lead3.Id, new DateOnly(2026, 11, 24), ReservationStatuses.Completed, "en-US", earlyMorningChicagoUtc));

            await setupDb.SaveChangesAsync();
        }

        var earlyScheduler = CreateScheduler(options, earlyMorningChicagoUtc);
        var earlyRun = await earlyScheduler.SweepEligibleBookingsAsync();
        earlyRun.VenuesEnabled.Should().Be(1);
        earlyRun.VenuesOutsideSendWindow.Should().Be(1);
        earlyRun.RequestsCreated.Should().Be(0);

        await using (var checkDb = new AppDbContext(options, new TenantContext()))
        {
            (await checkDb.ReviewRequests.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        }

        var afternoonScheduler = CreateScheduler(options, afternoonChicagoUtc);
        var afternoonRun = await afternoonScheduler.SweepEligibleBookingsAsync();
        afternoonRun.VenuesOutsideSendWindow.Should().Be(0);
        afternoonRun.RequestsCreated.Should().Be(1);

        await using (var verifyDb = new AppDbContext(options, new TenantContext()))
        {
            var created = await verifyDb.ReviewRequests.IgnoreQueryFilters().AsNoTracking().ToListAsync();
            created.Should().ContainSingle().Which.ReservationId.Should().Be(resEligible);
        }
    }

    [Fact]
    public async Task DryRunMode_EvaluatesWithoutPersisting_AndRespectsTenantScopedOptOut()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero); // 14:00 Chicago
        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();
        var resA = Guid.NewGuid();
        var resB = Guid.NewGuid();
        const string sharedEmail = "shared.guest@example.com";

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.AddRange(
                CreateTenant(venueAId, "venue-alpha", "Venue Alpha", "America/Chicago", now),
                CreateTenant(venueBId, "venue-beta", "Venue Beta", "America/Chicago", now));

            setupDb.VenueReviewSettings.AddRange(
                CreateEnabledSettings(venueAId, requestDelayDays: 2, tokenExpiryDays: 30, now),
                CreateEnabledSettings(venueBId, requestDelayDays: 2, tokenExpiryDays: 30, now));

            var leadA = CreateLead(Guid.NewGuid(), venueAId, "Shared Guest", sharedEmail, now);
            var leadB = CreateLead(Guid.NewGuid(), venueBId, "Shared Guest", sharedEmail, now);
            setupDb.Leads.AddRange(leadA, leadB);

            setupDb.EventReservations.AddRange(
                CreateReservation(resA, venueAId, leadA.Id, new DateOnly(2026, 12, 27), ReservationStatuses.Completed, "en-US", now),
                CreateReservation(resB, venueBId, leadB.Id, new DateOnly(2026, 12, 27), ReservationStatuses.Completed, "es-US", now));

            // Customer opted out of Venue B ONLY.
            setupDb.ReviewOptOuts.Add(new ReviewOptOut
            {
                Id = Guid.NewGuid(),
                TenantId = venueBId,
                EmailHash = ReviewTokenUtility.HashEmail(sharedEmail),
                Source = ReviewOptOutSources.EmailLink,
                OptedOutAtUtc = now.AddDays(-2)
            });

            await setupDb.SaveChangesAsync();
        }

        var scheduler = CreateScheduler(options, now);

        var dryRun = await scheduler.SweepEligibleBookingsAsync(new ReviewRequestSweepOptions(DryRun: true));
        dryRun.DryRun.Should().BeTrue();
        dryRun.RequestsCreated.Should().Be(1);
        dryRun.SkippedCount.Should().Be(1);
        dryRun.Decisions.Should().Contain(d => d.TenantId == venueAId && d.ReservationId == resA && d.Outcome == ReviewSweepOutcomes.Created);
        dryRun.Decisions.Should().Contain(d => d.TenantId == venueBId && d.ReservationId == resB && d.Outcome == ReviewSweepOutcomes.Skipped && d.SkipReason == ReviewRequestSkipReasons.OptedOut);

        await using (var checkDb = new AppDbContext(options, new TenantContext()))
        {
            (await checkDb.ReviewRequests.IgnoreQueryFilters().CountAsync()).Should().Be(0);
            (await checkDb.ReviewAuditEntries.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        }

        var liveRun = await scheduler.SweepEligibleBookingsAsync(new ReviewRequestSweepOptions(DryRun: false));
        liveRun.DryRun.Should().BeFalse();
        liveRun.RequestsCreated.Should().Be(1);
        liveRun.SkippedCount.Should().Be(1);

        await using (var verifyDb = new AppDbContext(options, new TenantContext()))
        {
            var rows = await verifyDb.ReviewRequests.IgnoreQueryFilters().AsNoTracking().ToListAsync();
            rows.Single(r => r.TenantId == venueAId).Status.Should().Be(ReviewRequestStatuses.Created);
            rows.Single(r => r.TenantId == venueBId).Status.Should().Be(ReviewRequestStatuses.Skipped);
            rows.Single(r => r.TenantId == venueBId).SkipReason.Should().Be(ReviewRequestSkipReasons.OptedOut);
        }
    }

    [Fact]
    public void ReviewTokenUtility_GeneratesUrlSafeTokensAndConsistentSha256Hashes()
    {
        var token1 = ReviewTokenUtility.GenerateSecureToken();
        var token2 = ReviewTokenUtility.GenerateSecureToken();

        token1.Should().NotBe(token2);
        token1.Length.Should().BeGreaterThanOrEqualTo(40);
        token1.Should().NotContainAny("+", "/", "=");

        var hash1 = ReviewTokenUtility.HashToken(token1);
        hash1.Should().HaveLength(64);
        hash1.Should().MatchRegex("^[0-9a-f]{64}$");
        ReviewTokenUtility.HashToken(token1).Should().Be(hash1);

        ReviewTokenUtility.HashEmail("  Alice@Example.COM ").Should().Be(ReviewTokenUtility.HashEmail("alice@example.com"));
        ReviewTokenUtility.IsValidEmail("alice@example.com").Should().BeTrue();
        ReviewTokenUtility.IsValidEmail("bad\r\n@example.com").Should().BeFalse();
        ReviewTokenUtility.IsValidEmail("not-an-email").Should().BeFalse();
        ReviewTokenUtility.IsValidEmail(null).Should().BeFalse();
    }

    private static ReviewSchedulerService CreateScheduler(
        DbContextOptions<AppDbContext> options,
        DateTimeOffset nowUtc,
        ReviewPolicyOptions? policyOptions = null) =>
        new(
            new SqliteDbContextFactory(options, new TenantContext()),
            Options.Create(policyOptions ?? new ReviewPolicyOptions()),
            new FixedTimeProvider(nowUtc),
            NullLogger<ReviewSchedulerService>.Instance);

    private static VenueReviewSettings CreateEnabledSettings(
        Guid tenantId,
        int requestDelayDays,
        int tokenExpiryDays,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Enabled = true,
            RequestDelayDays = requestDelayDays,
            ReminderEnabled = true,
            ReminderDelayDays = 7,
            TokenExpiryDays = tokenExpiryDays,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

    private static Tenant CreateTenant(Guid id, string slug, string name, string timeZoneId, DateTimeOffset createdAt) =>
        new()
        {
            Id = id,
            Slug = slug,
            Name = name,
            TimeZoneId = timeZoneId,
            IsActive = true,
            IsSitePublished = true,
            CreatedAtUtc = createdAt
        };

    private static Lead CreateLead(Guid id, Guid tenantId, string fullName, string email, DateTimeOffset createdAt) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            FullName = fullName,
            Email = email,
            Source = "Website",
            Status = "Booked",
            CreatedAtUtc = createdAt
        };

    private static EventReservation CreateReservation(
        Guid id,
        Guid tenantId,
        Guid leadId,
        DateOnly eventDate,
        string status,
        string? bookingLocale,
        DateTimeOffset createdAt) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            LeadId = leadId,
            EventDate = eventDate,
            PackageName = "Grand Ballroom",
            Status = status,
            BookingLocale = bookingLocale,
            TotalContractCents = 500000,
            DepositPaidCents = 50000,
            CreatedAtUtc = createdAt
        };

    private static ResolvedTenant CreateResolvedTenant(Guid id, string slug, string name, string timeZoneId) =>
        new(
            id,
            slug,
            name,
            timeZoneId,
            true,
            new TenantThemeSnapshot(name, "Tagline", "#093d2f", "#faf7f2", "#a98754", "#141414", "serif", "sans-serif"));

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class SqliteDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);
    }
}
