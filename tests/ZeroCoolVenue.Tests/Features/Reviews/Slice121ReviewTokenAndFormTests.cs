using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Reviews;

public sealed class Slice121ReviewTokenAndFormTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PrimaryAndReminderTokens_ResolveValidContextWithinVenue_AndRejectCrossTenantLookup()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();
        var spaceId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();

        var primaryRawToken = ReviewTokenUtility.GenerateSecureToken();
        var reminderRawToken = ReviewTokenUtility.GenerateSecureToken();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.AddRange(
                CreateTenant(venueAId, "venue-a", "Oasis Grand Hall", FixedNow),
                CreateTenant(venueBId, "venue-b", "Other Venue", FixedNow));
            setupDb.VenueReviewSettings.AddRange(
                CreateReviewSettings(venueAId, enabled: true, autoPublish: false, FixedNow),
                CreateReviewSettings(venueBId, enabled: true, autoPublish: false, FixedNow));
            setupDb.VenueSpaces.Add(new VenueSpace
            {
                Id = spaceId,
                TenantId = venueAId,
                Slug = "grand-ballroom",
                Name = "Grand Ballroom",
                CapacityMin = 50,
                CapacityMax = 300,
                Description = "Main ballroom",
                AmenitiesJson = "[]",
                SortOrder = 1,
                IsActive = true
            });
            setupDb.Leads.Add(CreateLead(leadId, venueAId, "Maria Elena Garcia", "maria@example.com", FixedNow));
            setupDb.EventReservations.Add(CreateReservation(
                reservationId,
                venueAId,
                leadId,
                new DateOnly(2026, 12, 20),
                ReservationStatuses.Completed,
                "Diamond Wedding Package",
                JsonSerializer.Serialize(new[] { spaceId }),
                "es-US",
                FixedNow));
            setupDb.ReviewRequests.Add(CreateReviewRequest(
                venueAId,
                reservationId,
                "maria@example.com",
                "es-US",
                ReviewTokenUtility.HashToken(primaryRawToken),
                ReviewTokenUtility.HashToken(reminderRawToken),
                ReviewRequestStatuses.Reminded,
                FixedNow.AddDays(20),
                FixedNow));
            await setupDb.SaveChangesAsync();
        }

        // Act - Venue A lookups with primary and reminder tokens
        var venueAContext = CreateTenantContext(venueAId, "venue-a", "Oasis Grand Hall");
        var venueAService = CreateSubmissionService(options, venueAContext, FixedNow);

        var primaryResult = await venueAService.GetFormByTokenAsync(primaryRawToken);
        var reminderResult = await venueAService.GetFormByTokenAsync(reminderRawToken);

        // Act - Venue B cross-tenant lookup using Venue A's raw token
        var venueBContext = CreateTenantContext(venueBId, "venue-b", "Other Venue");
        var venueBService = CreateSubmissionService(options, venueBContext, FixedNow);
        var crossTenantResult = await venueBService.GetFormByTokenAsync(primaryRawToken);

        // Assert
        primaryResult.Succeeded.Should().BeTrue();
        primaryResult.Value!.State.Should().Be(ReviewTokenLookupStates.Valid);
        primaryResult.Value.VenueName.Should().Be("Oasis Grand Hall");
        primaryResult.Value.Locale.Should().Be("es-US");
        primaryResult.Value.EventDate.Should().Be(new DateOnly(2026, 12, 20));
        primaryResult.Value.PackageName.Should().Be("Diamond Wedding Package");
        primaryResult.Value.SpaceLabel.Should().Be("Grand Ballroom");
        primaryResult.Value.FullNamePreview.Should().Be("Maria Elena Garcia");
        primaryResult.Value.FirstAndLastInitialPreview.Should().Be("Maria G.");

        reminderResult.Succeeded.Should().BeTrue();
        reminderResult.Value!.State.Should().Be(ReviewTokenLookupStates.Valid);
        reminderResult.Value.VenueName.Should().Be("Oasis Grand Hall");

        // Zero Venue A leakage across tenant boundary
        crossTenantResult.Succeeded.Should().BeTrue();
        crossTenantResult.Value!.State.Should().Be(ReviewTokenLookupStates.Invalid);
        crossTenantResult.Value.VenueName.Should().Be("Other Venue");
        crossTenantResult.Value.EventDate.Should().BeNull();
        crossTenantResult.Value.PackageName.Should().BeNull();
        crossTenantResult.Value.FullNamePreview.Should().BeNull();
    }

    [Fact]
    public async Task ValidSubmission_ConsumesTokenOnce_RecordsConsentAndAudit_AndNeverGatesOneStarReviews()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var primaryToken = ReviewTokenUtility.GenerateSecureToken();
        var reminderToken = ReviewTokenUtility.GenerateSecureToken();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Oasis Grand Hall", FixedNow));
            setupDb.VenueReviewSettings.Add(CreateReviewSettings(venueId, enabled: true, autoPublish: true, FixedNow));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Carlos Mendez", "carlos@example.com", FixedNow));
            setupDb.EventReservations.Add(CreateReservation(
                reservationId,
                venueId,
                leadId,
                new DateOnly(2026, 12, 22),
                ReservationStatuses.Contracted,
                "Classic Reception",
                "[]",
                "es-US",
                FixedNow));
            setupDb.ReviewRequests.Add(CreateReviewRequest(
                venueId,
                reservationId,
                "carlos@example.com",
                "es-US",
                ReviewTokenUtility.HashToken(primaryToken),
                ReviewTokenUtility.HashToken(reminderToken),
                ReviewRequestStatuses.Reminded,
                FixedNow.AddDays(15),
                FixedNow));
            await setupDb.SaveChangesAsync();
        }

        var tenantContext = CreateTenantContext(venueId, "venue-a", "Oasis Grand Hall");
        var service = CreateSubmissionService(options, tenantContext, FixedNow);

        // Act - Submit a 1-star review (must NOT be gated when AutoPublish is true)
        var submitResult = await service.SubmitByTokenAsync(
            primaryToken,
            new SubmitPublicReviewRequest(
                Rating: 1,
                ReviewText: "The sound system had issues during dinner.",
                AuthorDisplayMode: ReviewDisplayNameModes.FirstAndLastInitial,
                ConsentAccepted: true,
                AuthorLocale: "es-US"));

        // Replay with both primary and reminder tokens must fail with 409 Conflict
        var replayPrimary = await service.SubmitByTokenAsync(
            primaryToken,
            new SubmitPublicReviewRequest(5, "Retry text", ReviewDisplayNameModes.Anonymous, true));
        var replayReminder = await service.SubmitByTokenAsync(
            reminderToken,
            new SubmitPublicReviewRequest(5, "Retry reminder", ReviewDisplayNameModes.Anonymous, true));
        var reloadAfterSubmit = await service.GetFormByTokenAsync(reminderToken);

        // Assert
        submitResult.Succeeded.Should().BeTrue();
        submitResult.StatusCode.Should().Be(201);
        submitResult.Value!.Status.Should().Be(ReviewStatuses.Approved);
        submitResult.Value.IsPublishedImmediately.Should().BeTrue();

        replayPrimary.Succeeded.Should().BeFalse();
        replayPrimary.StatusCode.Should().Be(409);
        replayReminder.Succeeded.Should().BeFalse();
        replayReminder.StatusCode.Should().Be(409);
        reloadAfterSubmit.Value!.State.Should().Be(ReviewTokenLookupStates.AlreadySubmitted);

        await using var verifyDb = new AppDbContext(options, tenantContext);
        var savedReview = await verifyDb.Reviews.SingleAsync();
        savedReview.Source.Should().Be(ReviewSources.VerifiedBooking);
        savedReview.Rating.Should().Be(1);
        savedReview.Status.Should().Be(ReviewStatuses.Approved);
        savedReview.AuthorDisplayName.Should().Be("Carlos M.");
        savedReview.AuthorLocale.Should().Be("es-US");
        savedReview.ConsentedAtUtc.Should().Be(FixedNow);
        savedReview.IsSpamFlagged.Should().BeFalse();

        var updatedRequest = await verifyDb.ReviewRequests.SingleAsync();
        updatedRequest.Status.Should().Be(ReviewRequestStatuses.Submitted);
        updatedRequest.SubmittedAtUtc.Should().Be(FixedNow);

        var audit = await verifyDb.ReviewAuditEntries.SingleAsync();
        audit.Action.Should().Be(ReviewAuditActions.ReviewSubmitted);
        audit.ActorRole.Should().Be("Customer");
        audit.ReviewId.Should().Be(savedReview.Id);
        audit.ReviewRequestId.Should().Be(updatedRequest.Id);
    }

    [Fact]
    public async Task InvalidInputs_AndTerminalTokenStates_AreRejectedCleanlyWithoutPersistingReviews()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var validToken = ReviewTokenUtility.GenerateSecureToken();
        var expiredToken = ReviewTokenUtility.GenerateSecureToken();
        var revokedToken = ReviewTokenUtility.GenerateSecureToken();
        var optedOutToken = ReviewTokenUtility.GenerateSecureToken();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", FixedNow));
            setupDb.VenueReviewSettings.Add(CreateReviewSettings(venueId, enabled: true, autoPublish: false, FixedNow));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Priya Sharma", "priya@example.com", FixedNow));

            var resValid = CreateReservation(Guid.NewGuid(), venueId, leadId, new DateOnly(2026, 12, 20), ReservationStatuses.Completed, "Gold", "[]", "en-US", FixedNow);
            var resExpired = CreateReservation(Guid.NewGuid(), venueId, leadId, new DateOnly(2026, 11, 1), ReservationStatuses.Completed, "Gold", "[]", "en-US", FixedNow);
            var resRevoked = CreateReservation(Guid.NewGuid(), venueId, leadId, new DateOnly(2026, 12, 18), ReservationStatuses.Completed, "Gold", "[]", "en-US", FixedNow);
            var resOptedOut = CreateReservation(Guid.NewGuid(), venueId, leadId, new DateOnly(2026, 12, 19), ReservationStatuses.Completed, "Gold", "[]", "en-US", FixedNow);

            setupDb.EventReservations.AddRange(resValid, resExpired, resRevoked, resOptedOut);
            setupDb.ReviewRequests.AddRange(
                CreateReviewRequest(venueId, resValid.Id, "priya@example.com", "en-US", ReviewTokenUtility.HashToken(validToken), null, ReviewRequestStatuses.Sent, FixedNow.AddDays(10), FixedNow),
                CreateReviewRequest(venueId, resExpired.Id, "priya@example.com", "en-US", ReviewTokenUtility.HashToken(expiredToken), null, ReviewRequestStatuses.Sent, FixedNow.AddMinutes(-1), FixedNow),
                CreateReviewRequest(venueId, resRevoked.Id, "priya@example.com", "en-US", ReviewTokenUtility.HashToken(revokedToken), null, ReviewRequestStatuses.Revoked, FixedNow.AddDays(10), FixedNow),
                CreateReviewRequest(venueId, resOptedOut.Id, "optedout@example.com", "en-US", ReviewTokenUtility.HashToken(optedOutToken), null, ReviewRequestStatuses.Sent, FixedNow.AddDays(10), FixedNow));
            setupDb.ReviewOptOuts.Add(new ReviewOptOut
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                EmailHash = ReviewTokenUtility.HashEmail("optedout@example.com"),
                Source = ReviewOptOutSources.EmailLink,
                OptedOutAtUtc = FixedNow.AddDays(-1)
            });
            await setupDb.SaveChangesAsync();
        }

        var tenantContext = CreateTenantContext(venueId, "venue-a", "Venue A");
        var service = CreateSubmissionService(options, tenantContext, FixedNow);

        // Terminal lookup states
        (await service.GetFormByTokenAsync(expiredToken)).Value!.State.Should().Be(ReviewTokenLookupStates.Expired);
        (await service.GetFormByTokenAsync(revokedToken)).Value!.State.Should().Be(ReviewTokenLookupStates.Revoked);
        (await service.GetFormByTokenAsync(optedOutToken)).Value!.State.Should().Be(ReviewTokenLookupStates.OptedOut);
        (await service.GetFormByTokenAsync("totally-unknown-token")).Value!.State.Should().Be(ReviewTokenLookupStates.Invalid);

        // Terminal submit rejections
        (await service.SubmitByTokenAsync(expiredToken, new SubmitPublicReviewRequest(5, "Great!", ReviewDisplayNameModes.FullName, true))).StatusCode.Should().Be(410);
        (await service.SubmitByTokenAsync(revokedToken, new SubmitPublicReviewRequest(5, "Great!", ReviewDisplayNameModes.FullName, true))).StatusCode.Should().Be(410);
        (await service.SubmitByTokenAsync(optedOutToken, new SubmitPublicReviewRequest(5, "Great!", ReviewDisplayNameModes.FullName, true))).StatusCode.Should().Be(410);

        // Input validation rejections on valid token
        var noConsent = await service.SubmitByTokenAsync(validToken, new SubmitPublicReviewRequest(5, "Great venue!", ReviewDisplayNameModes.FullName, ConsentAccepted: false));
        var badRating = await service.SubmitByTokenAsync(validToken, new SubmitPublicReviewRequest(0, "Great venue!", ReviewDisplayNameModes.FullName, ConsentAccepted: true));
        var emptyText = await service.SubmitByTokenAsync(validToken, new SubmitPublicReviewRequest(4, "   ", ReviewDisplayNameModes.FullName, ConsentAccepted: true));

        noConsent.Succeeded.Should().BeFalse();
        noConsent.StatusCode.Should().Be(400);
        badRating.Succeeded.Should().BeFalse();
        badRating.StatusCode.Should().Be(400);
        emptyText.Succeeded.Should().BeFalse();
        emptyText.StatusCode.Should().Be(400);

        // Captcha seam fails closed when enabled without configured provider
        var captchaEnabledService = CreateSubmissionService(
            options,
            tenantContext,
            FixedNow,
            policyOptions: new ReviewPolicyOptions { CaptchaEnabled = true });
        var captchaFail = await captchaEnabledService.SubmitByTokenAsync(
            validToken,
            new SubmitPublicReviewRequest(5, "Great!", ReviewDisplayNameModes.FullName, true));
        captchaFail.Succeeded.Should().BeFalse();
        captchaFail.StatusCode.Should().Be(400);

        await using var verifyDb = new AppDbContext(options, tenantContext);
        (await verifyDb.Reviews.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SpamSignals_HoneypotLinksAndDuplicateText_FlagForModerationWithoutAutoRejecting()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;

        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var tokenHoneypot = ReviewTokenUtility.GenerateSecureToken();
        var tokenLinks = ReviewTokenUtility.GenerateSecureToken();
        var tokenDuplicate = ReviewTokenUtility.GenerateSecureToken();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", FixedNow));
            setupDb.VenueReviewSettings.Add(CreateReviewSettings(venueId, enabled: true, autoPublish: true, FixedNow));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Samira Khan", "samira@example.com", FixedNow));

            var resExisting = CreateReservation(Guid.NewGuid(), venueId, leadId, new DateOnly(2026, 12, 10), ReservationStatuses.Completed, "Gold", "[]", "en-US", FixedNow);
            var resHp = CreateReservation(Guid.NewGuid(), venueId, leadId, new DateOnly(2026, 12, 20), ReservationStatuses.Completed, "Gold", "[]", "en-US", FixedNow);
            var resLinks = CreateReservation(Guid.NewGuid(), venueId, leadId, new DateOnly(2026, 12, 21), ReservationStatuses.Completed, "Gold", "[]", "en-US", FixedNow);
            var resDup = CreateReservation(Guid.NewGuid(), venueId, leadId, new DateOnly(2026, 12, 22), ReservationStatuses.Completed, "Gold", "[]", "en-US", FixedNow);
            setupDb.EventReservations.AddRange(resExisting, resHp, resLinks, resDup);

            setupDb.Reviews.Add(new Review
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = resExisting.Id,
                Source = ReviewSources.VerifiedBooking,
                Rating = 5,
                ReviewText = "Best hall ever for our reception!",
                AuthorDisplayName = "Samira K.",
                AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
                Status = ReviewStatuses.Approved,
                ConsentedAtUtc = FixedNow.AddDays(-5),
                SubmittedAtUtc = FixedNow.AddDays(-5),
                CreatedAtUtc = FixedNow.AddDays(-5),
                UpdatedAtUtc = FixedNow.AddDays(-5)
            });

            setupDb.ReviewRequests.AddRange(
                CreateReviewRequest(venueId, resHp.Id, "samira@example.com", "en-US", ReviewTokenUtility.HashToken(tokenHoneypot), null, ReviewRequestStatuses.Sent, FixedNow.AddDays(10), FixedNow),
                CreateReviewRequest(venueId, resLinks.Id, "samira@example.com", "en-US", ReviewTokenUtility.HashToken(tokenLinks), null, ReviewRequestStatuses.Sent, FixedNow.AddDays(10), FixedNow),
                CreateReviewRequest(venueId, resDup.Id, "samira@example.com", "en-US", ReviewTokenUtility.HashToken(tokenDuplicate), null, ReviewRequestStatuses.Sent, FixedNow.AddDays(10), FixedNow));
            await setupDb.SaveChangesAsync();
        }

        var tenantContext = CreateTenantContext(venueId, "venue-a", "Venue A");
        var service = CreateSubmissionService(options, tenantContext, FixedNow);

        // Act
        var hpResult = await service.SubmitByTokenAsync(
            tokenHoneypot,
            new SubmitPublicReviewRequest(5, "Lovely space for our family.", ReviewDisplayNameModes.FullName, true, WebsiteHoneypot: "https://bot.example"));

        var linksResult = await service.SubmitByTokenAsync(
            tokenLinks,
            new SubmitPublicReviewRequest(5, "Visit https://spam1.example and www.spam2.example now!", ReviewDisplayNameModes.Anonymous, true));

        var dupResult = await service.SubmitByTokenAsync(
            tokenDuplicate,
            new SubmitPublicReviewRequest(5, "  best hall   ever for our reception! ", ReviewDisplayNameModes.FirstAndLastInitial, true));

        // Assert - ALL saved as Pending (never auto-rejected/deleted, never auto-published)
        hpResult.Succeeded.Should().BeTrue();
        hpResult.Value!.Status.Should().Be(ReviewStatuses.Pending);
        hpResult.Value.IsPublishedImmediately.Should().BeFalse();

        linksResult.Succeeded.Should().BeTrue();
        linksResult.Value!.Status.Should().Be(ReviewStatuses.Pending);

        dupResult.Succeeded.Should().BeTrue();
        dupResult.Value!.Status.Should().Be(ReviewStatuses.Pending);

        await using var verifyDb = new AppDbContext(options, tenantContext);
        var flagged = await verifyDb.Reviews
            .Where(r => r.IsSpamFlagged)
            .ToListAsync();

        flagged.Should().HaveCount(3);
        flagged.Should().OnlyContain(r => r.Status == ReviewStatuses.Pending);
        flagged.Should().Contain(r => r.SpamSignalSummary!.Contains("HoneypotTriggered", StringComparison.Ordinal));
        flagged.Should().Contain(r => r.SpamSignalSummary!.Contains("ExcessiveLinks", StringComparison.Ordinal));
        flagged.Should().Contain(r => r.SpamSignalSummary!.Contains("DuplicateReviewText", StringComparison.Ordinal));
    }

    [Fact]
    public void PublicReviewForm_RendersLocalizedAccessibleControls_UncheckedConsent_SubmissionAndDeadLinks()
    {
        using var ctx = new TestContext();
        var submissionService = Substitute.For<IReviewSubmissionService>();
        submissionService.GetFormByTokenAsync("tok-es", Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(new ReviewFormContextResponse(
                State: ReviewTokenLookupStates.Valid,
                VenueName: "Oasis Grand Hall",
                Locale: "es-US",
                EventDate: new DateOnly(2026, 12, 20),
                PackageName: "Paquete Diamante",
                SpaceLabel: "Grand Ballroom",
                FullNamePreview: "Maria Garcia",
                FirstAndLastInitialPreview: "Maria G.",
                MaxReviewTextLength: 4000,
                CaptchaEnabled: false,
                AutoPublish: false)));

        submissionService.SubmitByTokenAsync("tok-es", Arg.Any<SubmitPublicReviewRequest>(), null, Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(
                new SubmitPublicReviewResponse(Guid.NewGuid(), ReviewStatuses.Pending, false, FixedNow),
                201));

        ctx.Services.AddSingleton(submissionService);

        // Act - Initial render in Spanish
        var cut = ctx.RenderComponent<PublicReviewForm>(parameters => parameters.Add(p => p.Token, "tok-es"));

        // Assert - Spanish localization, accessible 5-star radios, unchecked consent, hidden honeypot
        var container = cut.Find("[data-testid='public-review-page']");
        container.GetAttribute("lang").Should().Be("es-US");
        container.GetAttribute("dir").Should().Be("ltr");
        cut.Markup.Should().Contain("Comparte tu experiencia en Oasis Grand Hall");
        cut.Find("[data-testid='review-booking-summary']").TextContent.Should().Contain("Paquete Diamante");

        for (var i = 1; i <= 5; i++)
        {
            var star = cut.Find($"[data-testid='review-star-{i}']");
            star.GetAttribute("type").Should().Be("radio");
            star.GetAttribute("aria-label").Should().Be($"{i} de 5 estrellas");
        }

        var consent = cut.Find("[data-testid='review-consent-checkbox']");
        consent.HasAttribute("checked").Should().BeFalse();

        var hp = cut.Find("[data-testid='review-honeypot-field']");
        hp.GetAttribute("tabindex").Should().Be("-1");

        // Submitting without consent displays localized alert and does not call service
        cut.Find("[data-testid='review-star-5']").Change("5");
        cut.Find("[data-testid='review-text-input']").Input("Excelente servicio y salon hermoso.");
        cut.Find("[data-testid='review-submission-form']").Submit();

        cut.Find("[data-testid='review-error-banner']").GetAttribute("role").Should().Be("alert");
        cut.Find("[data-testid='review-error-banner']").TextContent.Should().Contain("autorización");
        submissionService.DidNotReceiveWithAnyArgs().SubmitByTokenAsync(default!, default!, default, default);

        // Checking consent and submitting succeeds with status banner and zero edit controls
        cut.Find("[data-testid='review-consent-checkbox']").Change(true);
        cut.Find("[data-testid='review-submission-form']").Submit();

        var submitted = cut.Find("[data-testid='review-state-submitted']");
        submitted.GetAttribute("role").Should().Be("status");
        submitted.TextContent.Should().Contain("Gracias por tu reseña");
        cut.FindAll("[data-testid='review-submission-form']").Should().BeEmpty();
        submissionService.Received(1).SubmitByTokenAsync(
            "tok-es",
            Arg.Is<SubmitPublicReviewRequest>(r =>
                r.Rating == 5
                && r.ConsentAccepted
                && r.AuthorLocale == "es-US"
                && r.ReviewText == "Excelente servicio y salon hermoso."),
            null,
            Arg.Any<CancellationToken>());

        // Dead-link & already-submitted states render without form
        foreach (var (token, state, expectedTestId) in new[]
        {
            ("tok-done", ReviewTokenLookupStates.AlreadySubmitted, "review-state-already-submitted"),
            ("tok-exp", ReviewTokenLookupStates.Expired, "review-state-expired"),
            ("tok-bad", ReviewTokenLookupStates.Invalid, "review-state-invalid")
        })
        {
            submissionService.GetFormByTokenAsync(token, Arg.Any<CancellationToken>())
                .Returns(ReviewResult.Ok(new ReviewFormContextResponse(
                    State: state,
                    VenueName: "Oasis Grand Hall",
                    Locale: "es-US",
                    EventDate: null,
                    PackageName: null,
                    SpaceLabel: null,
                    FullNamePreview: null,
                    FirstAndLastInitialPreview: null,
                    MaxReviewTextLength: 4000,
                    CaptchaEnabled: false,
                    AutoPublish: false)));

            var stateCut = ctx.RenderComponent<PublicReviewForm>(p => p.Add(x => x.Token, token));
            stateCut.Find($"[data-testid='{expectedTestId}']").Should().NotBeNull();
            stateCut.FindAll("[data-testid='review-submission-form']").Should().BeEmpty();
        }
    }

    [Fact]
    public async Task PublicReviewEndpoints_EnforceRateLimitingWithHttp429_AndAllowReviewRouteInLanguageMiddleware()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Tenancy:PlatformHosts:0"] = "zerocoolvenue.com",
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                        ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                        ["Reviews:RateLimitingEnabled"] = "true",
                        ["Reviews:PublicReadPermitLimitPerMinute"] = "2",
                        ["Reviews:PublicSubmitPermitLimitPerMinute"] = "2",
                        ["Reviews:PublicTokenPermitLimitPerMinute"] = "10"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(opts => opts.UseSqlite(connection));
                    services.AddDataProtection().UseEphemeralDataProtectionProvider();
                });
            });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            await OasisGrandHallSeeder.SeedAsync(db, TimeProvider.System, CancellationToken.None);
        }

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://oasisgrandhall.com"),
            AllowAutoRedirect = false
        });

        // Public multi-segment review page route must NOT be rejected with 404 by LanguageResolutionMiddleware
        var pageResponse = await client.GetAsync("/reviews/submit/nonexistent-token-123");
        pageResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        // Public API endpoint enforces per-IP rate limit (2 permitted, 3rd returns 429)
        var r1 = await client.GetAsync("/api/reviews/submit/token-one");
        var r2 = await client.GetAsync("/api/reviews/submit/token-two");
        var r3 = await client.GetAsync("/api/reviews/submit/token-three");

        r1.StatusCode.Should().Be(HttpStatusCode.OK);
        r1.Headers.CacheControl?.NoStore.Should().BeTrue();
        r2.StatusCode.Should().Be(HttpStatusCode.OK);
        r3.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        var body = await r1.Content.ReadFromJsonAsync<ReviewFormContextResponse>();
        body.Should().NotBeNull();
        body!.State.Should().Be(ReviewTokenLookupStates.Invalid);
    }

    private static ReviewSubmissionService CreateSubmissionService(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenantContext,
        DateTimeOffset now,
        ReviewPolicyOptions? policyOptions = null,
        IReviewCaptchaVerifier? captchaVerifier = null)
    {
        var opts = Options.Create(policyOptions ?? new ReviewPolicyOptions());
        return new ReviewSubmissionService(
            new SqliteDbContextFactory(options, tenantContext),
            tenantContext,
            captchaVerifier ?? new NoOpReviewCaptchaVerifier(opts),
            opts,
            new FixedTimeProvider(now),
            NullLogger<ReviewSubmissionService>.Instance);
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

    private static VenueReviewSettings CreateReviewSettings(Guid tenantId, bool enabled, bool autoPublish, DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Enabled = enabled,
            RequestDelayDays = 2,
            ReminderEnabled = true,
            ReminderDelayDays = 7,
            TokenExpiryDays = 30,
            AutoPublish = autoPublish,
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
        string selectedSpaceIdsJson,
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
            SelectedSpaceIdsJson = selectedSpaceIdsJson,
            BookingLocale = bookingLocale,
            CreatedAtUtc = now
        };

    private static ReviewRequest CreateReviewRequest(
        Guid tenantId,
        Guid reservationId,
        string email,
        string locale,
        string? tokenHash,
        string? reminderTokenHash,
        string status,
        DateTimeOffset? expiresAtUtc,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SubjectType = ReviewSubjectTypes.Venue,
            SubjectId = tenantId,
            ReservationId = reservationId,
            CustomerEmailSnapshot = email,
            CustomerEmailHash = ReviewTokenUtility.HashEmail(email),
            Locale = locale,
            TokenHash = tokenHash,
            ReminderTokenHash = reminderTokenHash,
            Status = status,
            ExpiresAtUtc = expiresAtUtc,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

    private sealed class SqliteDbContextFactory : IDbContextFactory<AppDbContext>
    {
        private readonly DbContextOptions<AppDbContext> _options;
        private readonly ITenantContext _tenantContext;

        public SqliteDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        {
            _options = options;
            _tenantContext = tenantContext;
        }

        public AppDbContext CreateDbContext() => new(_options, _tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
