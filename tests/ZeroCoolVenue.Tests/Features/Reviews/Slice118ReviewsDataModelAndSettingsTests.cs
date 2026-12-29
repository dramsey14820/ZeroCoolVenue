using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Reviews;

public sealed class Slice118ReviewsDataModelAndSettingsTests
{
    [Fact]
    public async Task GlobalQueryFilters_IsolateAllSixReviewEntitiesByTenantId()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);
        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.AddRange(
                CreateTenant(venueAId, "venue-a", "Venue A", now),
                CreateTenant(venueBId, "venue-b", "Venue B", now));
            await setupDb.SaveChangesAsync();

            SeedVenueReviewGraph(setupDb, venueAId, "a", now);
            SeedVenueReviewGraph(setupDb, venueBId, "b", now);
            await setupDb.SaveChangesAsync();
        }

        var venueAContext = new TenantContext();
        venueAContext.SetTenant(CreateResolvedTenant(venueAId, "venue-a", "Venue A"));

        await using var queryDb = new AppDbContext(options, venueAContext);

        var settings = await queryDb.VenueReviewSettings.AsNoTracking().ToListAsync();
        var requests = await queryDb.ReviewRequests.AsNoTracking().ToListAsync();
        var reviews = await queryDb.Reviews.AsNoTracking().ToListAsync();
        var photos = await queryDb.ReviewPhotos.AsNoTracking().ToListAsync();
        var optOuts = await queryDb.ReviewOptOuts.AsNoTracking().ToListAsync();
        var audits = await queryDb.ReviewAuditEntries.AsNoTracking().ToListAsync();

        settings.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        requests.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        reviews.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        photos.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        optOuts.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        audits.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
    }

    [Fact]
    public async Task PartialUniqueConstraints_EnforceOneNonWithdrawnReviewAndOneLiveRequestPerBooking()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var originalReviewId = Guid.NewGuid();
        var originalRequestId = Guid.NewGuid();

        await using (var db = new AppDbContext(options, new TenantContext()))
        {
            await db.Database.EnsureCreatedAsync();
            db.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", now));
            db.Leads.Add(CreateLead(leadId, venueId, "Maria Lopez", "maria@example.com", now));
            db.EventReservations.Add(CreateReservation(reservationId, venueId, leadId, new DateOnly(2026, 12, 20), now));
            await db.SaveChangesAsync();

            db.ReviewRequests.Add(new ReviewRequest
            {
                Id = originalRequestId,
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = reservationId,
                CustomerEmailSnapshot = "maria@example.com",
                CustomerEmailHash = "hash-maria-1",
                Locale = "es-US",
                TokenHash = "tok-1",
                OptOutTokenHash = "opt-1",
                Status = ReviewRequestStatuses.Sent,
                SentAtUtc = now,
                ExpiresAtUtc = now.AddDays(30),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            db.Reviews.Add(new Review
            {
                Id = originalReviewId,
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = reservationId,
                ReviewRequestId = originalRequestId,
                Source = ReviewSources.VerifiedBooking,
                Rating = 5,
                ReviewText = "Wonderful hall and attentive staff.",
                AuthorDisplayName = "Maria L.",
                AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
                AuthorLocale = "es-US",
                EventDate = new DateOnly(2026, 12, 20),
                Status = ReviewStatuses.Pending,
                ConsentedAtUtc = now,
                SubmittedAtUtc = now,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            await db.SaveChangesAsync();
        }

        // Duplicate Pending review for the same reservation must fail at DB constraint level.
        await using (var dupReviewDb = new AppDbContext(options, new TenantContext()))
        {
            dupReviewDb.Reviews.Add(new Review
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = reservationId,
                Source = ReviewSources.VerifiedBooking,
                Rating = 4,
                ReviewText = "Second attempt for same booking.",
                AuthorDisplayName = "Maria L.",
                AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
                Status = ReviewStatuses.Pending,
                ConsentedAtUtc = now,
                SubmittedAtUtc = now,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            var act = () => dupReviewDb.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // Duplicate live (Sent) review request for the same reservation must fail at DB constraint level.
        await using (var dupReqDb = new AppDbContext(options, new TenantContext()))
        {
            dupReqDb.ReviewRequests.Add(new ReviewRequest
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = reservationId,
                CustomerEmailSnapshot = "maria@example.com",
                CustomerEmailHash = "hash-maria-1",
                Locale = "es-US",
                TokenHash = "tok-dup",
                OptOutTokenHash = "opt-dup",
                Status = ReviewRequestStatuses.Sent,
                ExpiresAtUtc = now.AddDays(30),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            var act = () => dupReqDb.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // After withdrawing original review and revoking original request, replacements succeed.
        await using (var replaceDb = new AppDbContext(options, new TenantContext()))
        {
            var existingReview = await replaceDb.Reviews.IgnoreQueryFilters().SingleAsync(r => r.Id == originalReviewId);
            existingReview.Status = ReviewStatuses.Withdrawn;
            existingReview.UpdatedAtUtc = now.AddMinutes(5);

            var existingRequest = await replaceDb.ReviewRequests.IgnoreQueryFilters().SingleAsync(r => r.Id == originalRequestId);
            existingRequest.Status = ReviewRequestStatuses.Revoked;
            existingRequest.RevokedAtUtc = now.AddMinutes(5);
            existingRequest.UpdatedAtUtc = now.AddMinutes(5);
            await replaceDb.SaveChangesAsync();

            var freshRequestId = Guid.NewGuid();
            replaceDb.ReviewRequests.Add(new ReviewRequest
            {
                Id = freshRequestId,
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = reservationId,
                CustomerEmailSnapshot = "maria@example.com",
                CustomerEmailHash = "hash-maria-1",
                Locale = "es-US",
                TokenHash = "tok-replacement",
                OptOutTokenHash = "opt-replacement",
                Status = ReviewRequestStatuses.Created,
                ExpiresAtUtc = now.AddDays(30),
                CreatedAtUtc = now.AddMinutes(6),
                UpdatedAtUtc = now.AddMinutes(6)
            });

            replaceDb.Reviews.Add(new Review
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                SubjectType = ReviewSubjectTypes.Venue,
                SubjectId = venueId,
                ReservationId = reservationId,
                ReviewRequestId = freshRequestId,
                Source = ReviewSources.VerifiedBooking,
                Rating = 5,
                ReviewText = "Corrected replacement review.",
                AuthorDisplayName = "Maria L.",
                AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
                Status = ReviewStatuses.Pending,
                ConsentedAtUtc = now.AddMinutes(10),
                SubmittedAtUtc = now.AddMinutes(10),
                CreatedAtUtc = now.AddMinutes(10),
                UpdatedAtUtc = now.AddMinutes(10)
            });

            var act = () => replaceDb.SaveChangesAsync();
            await act.Should().NotThrowAsync();
        }
    }

    [Fact]
    public async Task ExistingVenues_DefaultToReviewsDisabledAndBookingLocaleNullWithoutMutatingData()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var managerUserId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "legacy-venue", "Legacy Venue", now));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Legacy Guest", "legacy@example.com", now));
            setupDb.EventReservations.Add(CreateReservation(reservationId, venueId, leadId, new DateOnly(2026, 12, 1), now));
            await setupDb.SaveChangesAsync();
        }

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(venueId, "legacy-venue", "Legacy Venue"));
        IDbContextFactory<AppDbContext> dbFactory = new SqliteDbContextFactory(options, tenantContext);

        var currentUser = CreateMockUser(managerUserId, isAuthenticated: true, isAdministrator: false, role: AppRoles.VenueAdmin);
        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetMembershipAsync(managerUserId, venueId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(Guid.NewGuid(), managerUserId, "Manager", "manager@example.com", venueId, "Venue A", "venue-a", VenueMembershipRoles.Manager, false, true, now, now));

        var service = new ReviewSettingsService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            Options.Create(new ReviewPolicyOptions()),
            new FixedTimeProvider(now));

        var result = await service.GetSettingsAsync();

        result.Succeeded.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.Enabled.Should().BeFalse();
        result.Value.IsPersisted.Should().BeFalse();
        result.Value.RequestDelayDays.Should().Be(2);
        result.Value.ReminderEnabled.Should().BeTrue();
        result.Value.ReminderDelayDays.Should().Be(7);
        result.Value.TokenExpiryDays.Should().Be(30);
        result.Value.AutoPublish.Should().BeFalse();
        result.Value.PhotosAllowed.Should().BeFalse();
        result.Value.HideWhenEmpty.Should().BeTrue();
        result.Value.ShowAggregateRating.Should().BeTrue();
        result.Value.ShowRatingDistribution.Should().BeTrue();

        await using var checkDb = await dbFactory.CreateDbContextAsync();
        (await checkDb.VenueReviewSettings.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        var loadedReservation = await checkDb.EventReservations.AsNoTracking().SingleAsync(r => r.Id == reservationId);
        loadedReservation.BookingLocale.Should().BeNull();
    }

    [Fact]
    public async Task VenueAdmin_UpdatesSettingsWithinPolicyBounds_WritesAudit_AndRejectsInvalidBounds()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var managerUserId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", now));
            await setupDb.SaveChangesAsync();
        }

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(venueId, "venue-a", "Venue A"));
        IDbContextFactory<AppDbContext> dbFactory = new SqliteDbContextFactory(options, tenantContext);

        var currentUser = CreateMockUser(managerUserId, isAuthenticated: true, isAdministrator: false, role: AppRoles.VenueAdmin);
        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetMembershipAsync(managerUserId, venueId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(Guid.NewGuid(), managerUserId, "Manager", "manager@example.com", venueId, "Venue A", "venue-a", VenueMembershipRoles.Manager, false, true, now, now));

        var service = new ReviewSettingsService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            Options.Create(new ReviewPolicyOptions()),
            new FixedTimeProvider(now));

        var updateResult = await service.UpdateSettingsAsync(new UpdateVenueReviewSettingsRequest(
            Enabled: true,
            RequestDelayDays: 3,
            ReminderEnabled: true,
            ReminderDelayDays: 8,
            TokenExpiryDays: 30,
            AutoPublish: false,
            PhotosAllowed: true,
            HideWhenEmpty: false,
            ShowAggregateRating: true,
            ShowRatingDistribution: true));

        updateResult.Succeeded.Should().BeTrue();
        updateResult.Value!.IsPersisted.Should().BeTrue();
        updateResult.Value.Enabled.Should().BeTrue();
        updateResult.Value.RequestDelayDays.Should().Be(3);
        updateResult.Value.ReminderDelayDays.Should().Be(8);
        updateResult.Value.PhotosAllowed.Should().BeTrue();
        updateResult.Value.HideWhenEmpty.Should().BeFalse();

        await using (var auditDb = await dbFactory.CreateDbContextAsync())
        {
            var audit = await auditDb.ReviewAuditEntries.AsNoTracking().SingleAsync();
            audit.Action.Should().Be(ReviewAuditActions.SettingsUpdated);
            audit.ActorUserId.Should().Be(managerUserId);
            audit.ActorRole.Should().Be(VenueMembershipRoles.Manager);
            audit.FromStatus.Should().Be("Disabled");
            audit.ToStatus.Should().Be("Enabled");
        }

        // Invalid RequestDelayDays (> 14) must return 400 and leave persisted values unchanged.
        var badDelay = await service.UpdateSettingsAsync(new UpdateVenueReviewSettingsRequest(
            Enabled: true,
            RequestDelayDays: 20,
            ReminderEnabled: true,
            ReminderDelayDays: 25,
            TokenExpiryDays: 30,
            AutoPublish: false,
            PhotosAllowed: false,
            HideWhenEmpty: true,
            ShowAggregateRating: true,
            ShowRatingDistribution: true));
        badDelay.Succeeded.Should().BeFalse();
        badDelay.StatusCode.Should().Be(400);

        // ReminderDelayDays <= RequestDelayDays when ReminderEnabled = true must return 400.
        var badReminder = await service.UpdateSettingsAsync(new UpdateVenueReviewSettingsRequest(
            Enabled: true,
            RequestDelayDays: 5,
            ReminderEnabled: true,
            ReminderDelayDays: 5,
            TokenExpiryDays: 30,
            AutoPublish: false,
            PhotosAllowed: false,
            HideWhenEmpty: true,
            ShowAggregateRating: true,
            ShowRatingDistribution: true));
        badReminder.Succeeded.Should().BeFalse();
        badReminder.StatusCode.Should().Be(400);

        var reloaded = await service.GetSettingsAsync();
        reloaded.Value!.RequestDelayDays.Should().Be(3);
        reloaded.Value.ReminderDelayDays.Should().Be(8);
    }

    [Fact]
    public async Task Authorization_BlocksReadOnlyMembersVendorsCustomersAndCrossVenueUsersFromMutatingSettings()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);
        var venueAId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueAId, "venue-a", "Venue A", now));
            await setupDb.SaveChangesAsync();
        }

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(venueAId, "venue-a", "Venue A"));
        IDbContextFactory<AppDbContext> dbFactory = new SqliteDbContextFactory(options, tenantContext);

        var payload = new UpdateVenueReviewSettingsRequest(
            Enabled: true,
            RequestDelayDays: 2,
            ReminderEnabled: true,
            ReminderDelayDays: 7,
            TokenExpiryDays: 30,
            AutoPublish: false,
            PhotosAllowed: false,
            HideWhenEmpty: true,
            ShowAggregateRating: true,
            ShowRatingDistribution: true);

        // 1. ReadOnly member on Venue A
        var readOnlyId = Guid.NewGuid();
        var readOnlyMembership = Substitute.For<IVenueMembershipService>();
        readOnlyMembership.GetMembershipAsync(readOnlyId, venueAId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(Guid.NewGuid(), readOnlyId, "RO", "ro@example.com", venueAId, "Venue A", "venue-a", VenueMembershipRoles.ReadOnly, false, true, now, now));
        var readOnlySvc = new ReviewSettingsService(
            dbFactory,
            tenantContext,
            CreateMockUser(readOnlyId, true, false, AppRoles.VenueAdmin),
            readOnlyMembership,
            Options.Create(new ReviewPolicyOptions()),
            new FixedTimeProvider(now));

        var roResult = await readOnlySvc.UpdateSettingsAsync(payload);
        roResult.Succeeded.Should().BeFalse();
        roResult.StatusCode.Should().Be(403);

        // 2. Vendor role
        var vendorId = Guid.NewGuid();
        var vendorMembership = Substitute.For<IVenueMembershipService>();
        vendorMembership.GetMembershipAsync(vendorId, venueAId, Arg.Any<CancellationToken>())
            .Returns((VenueMembershipDto?)null);
        var vendorSvc = new ReviewSettingsService(
            dbFactory,
            tenantContext,
            CreateMockUser(vendorId, true, false, AppRoles.Vendor),
            vendorMembership,
            Options.Create(new ReviewPolicyOptions()),
            new FixedTimeProvider(now));

        var vendorRead = await vendorSvc.GetSettingsAsync();
        vendorRead.Succeeded.Should().BeFalse();
        vendorRead.StatusCode.Should().Be(403);
        var vendorWrite = await vendorSvc.UpdateSettingsAsync(payload);
        vendorWrite.Succeeded.Should().BeFalse();
        vendorWrite.StatusCode.Should().Be(403);

        // 3. Venue B manager targeting Venue A (no Venue A membership)
        var venueBManagerId = Guid.NewGuid();
        var crossMembership = Substitute.For<IVenueMembershipService>();
        crossMembership.GetMembershipAsync(venueBManagerId, venueAId, Arg.Any<CancellationToken>())
            .Returns((VenueMembershipDto?)null);
        var crossSvc = new ReviewSettingsService(
            dbFactory,
            tenantContext,
            CreateMockUser(venueBManagerId, true, false, AppRoles.VenueAdmin),
            crossMembership,
            Options.Create(new ReviewPolicyOptions()),
            new FixedTimeProvider(now));

        var crossWrite = await crossSvc.UpdateSettingsAsync(payload);
        crossWrite.Succeeded.Should().BeFalse();
        crossWrite.StatusCode.Should().Be(403);

        // Confirm zero settings or audit rows were created.
        await using var checkDb = await dbFactory.CreateDbContextAsync();
        (await checkDb.VenueReviewSettings.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await checkDb.ReviewAuditEntries.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact]
    public void NpgsqlPostEventReviewsSchemaStatements_FormatCleanlyAndCoverAllTablesAndBookingLocale()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        using var dbContext = new AppDbContext(options, new TenantContext());
        var rawSqlBuilder = dbContext.GetService<IRawSqlCommandBuilder>();

        var formattedCommands = new List<string>();
        foreach (var statement in DatabaseInitializer.NpgsqlPostEventReviewsSchemaStatements)
        {
            var act = () => rawSqlBuilder.Build(statement, Array.Empty<object>(), dbContext.Model);
            var rawCommand = act.Should().NotThrow().Subject;
            formattedCommands.Add(rawCommand.RelationalCommand.CommandText);
        }

        var combined = string.Join("\n", formattedCommands);

        combined.Should().Contain("ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS booking_locale");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS venue_review_settings");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS review_requests");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS reviews");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS review_photos");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS review_opt_outs");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS review_audit_entries");
        combined.Should().Contain("ux_review_requests_tenant_live_reservation");
        combined.Should().Contain("ux_reviews_tenant_reservation");
        combined.Should().Contain("ux_review_opt_outs_tenant_email_hash");
    }

    [Fact]
    public async Task Endpoints_RequireVenueAuthorizationAndPersistSettingsEndToEnd()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(opts => opts.UseSqlite(connection));
                    services.AddDataProtection().UseEphemeralDataProtectionProvider();
                });
            });

        const string host = "oasisgrandhall.com";
        const string password = "VenuePass123";
        const string adminEmail = "reviews-admin@oasisgrandhall.com";
        const string vendorEmail = "reviews-vendor@example.com";

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            await db.Database.EnsureCreatedAsync();
            await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);
            await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
            var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);

            await IdentitySeeder.EnsureUserAsync(
                userManager,
                roleManager,
                timeProvider,
                adminEmail,
                password,
                "Oasis Manager",
                AppRoles.VenueAdmin,
                oasis.Id,
                isActive: true,
                cancellationToken: CancellationToken.None);

            var adminUser = await userManager.FindByEmailAsync(adminEmail);
            db.UserVenueMemberships.Add(new UserVenueMembership
            {
                Id = Guid.NewGuid(),
                UserId = adminUser!.Id,
                TenantId = oasis.Id,
                Role = VenueMembershipRoles.Manager,
                IsPrimaryOwner = false,
                IsActive = true,
                CreatedAtUtc = timeProvider.GetUtcNow(),
                UpdatedAtUtc = timeProvider.GetUtcNow()
            });

            var vendorUser = await IdentitySeeder.EnsureUserAsync(
                userManager,
                roleManager,
                timeProvider,
                vendorEmail,
                password,
                "Vendor User",
                AppRoles.Vendor,
                tenantId: null,
                isActive: true,
                cancellationToken: CancellationToken.None);

            var vendorAccountId = Guid.NewGuid();
            db.VendorAccounts.Add(new VendorAccount
            {
                Id = vendorAccountId,
                UserId = vendorUser.Id,
                BusinessName = "Test Vendor Co",
                ContactName = "Vendor User",
                Email = vendorEmail,
                CreatedAtUtc = timeProvider.GetUtcNow(),
                UpdatedAtUtc = timeProvider.GetUtcNow()
            });
            db.VenueVendors.Add(new VenueVendor
            {
                Id = Guid.NewGuid(),
                TenantId = oasis.Id,
                VendorAccountId = vendorAccountId,
                PrimaryCategory = VendorCategories.Catering,
                ApprovalStatus = VenueVendorApprovalStatuses.Approved,
                IsVisibleOnStorefront = true,
                CreatedAtUtc = timeProvider.GetUtcNow(),
                UpdatedAtUtc = timeProvider.GetUtcNow()
            });

            await db.SaveChangesAsync();
        }

        // Anonymous request rejected with 401
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        anonClient.DefaultRequestHeaders.Host = host;
        var anonResp = await anonClient.GetAsync("/api/admin/reviews/settings");
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Vendor request rejected with 403
        using var vendorClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        vendorClient.DefaultRequestHeaders.Host = host;
        var vendorLogin = await vendorClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(vendorEmail, password, false));
        vendorLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var vendorResp = await vendorClient.GetAsync("/api/admin/reviews/settings");
        vendorResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Venue Manager GET & PUT succeed
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        adminClient.DefaultRequestHeaders.Host = host;
        var adminLogin = await adminClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(adminEmail, password, false));
        adminLogin.StatusCode.Should().Be(HttpStatusCode.OK);

        var getResp = await adminClient.GetAsync("/api/admin/reviews/settings");
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var initial = await getResp.Content.ReadFromJsonAsync<VenueReviewSettingsResponse>();
        initial.Should().NotBeNull();
        initial!.Enabled.Should().BeFalse();
        initial.IsPersisted.Should().BeFalse();

        var putResp = await adminClient.PutAsJsonAsync("/api/admin/reviews/settings", new UpdateVenueReviewSettingsRequest(
            Enabled: true,
            RequestDelayDays: 4,
            ReminderEnabled: true,
            ReminderDelayDays: 9,
            TokenExpiryDays: 30,
            AutoPublish: false,
            PhotosAllowed: true,
            HideWhenEmpty: true,
            ShowAggregateRating: true,
            ShowRatingDistribution: true));
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await putResp.Content.ReadFromJsonAsync<VenueReviewSettingsResponse>();
        updated!.Enabled.Should().BeTrue();
        updated.IsPersisted.Should().BeTrue();
        updated.RequestDelayDays.Should().Be(4);
        updated.ReminderDelayDays.Should().Be(9);
    }

    private static void SeedVenueReviewGraph(
        AppDbContext db,
        Guid tenantId,
        string suffix,
        DateTimeOffset now)
    {
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var reviewId = Guid.NewGuid();

        db.Leads.Add(CreateLead(leadId, tenantId, $"Guest {suffix}", $"guest-{suffix}@example.com", now));
        db.EventReservations.Add(CreateReservation(reservationId, tenantId, leadId, new DateOnly(2026, 12, 15), now));

        db.VenueReviewSettings.Add(new VenueReviewSettings
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Enabled = true,
            RequestDelayDays = 2,
            ReminderEnabled = true,
            ReminderDelayDays = 7,
            TokenExpiryDays = 30,
            AutoPublish = false,
            PhotosAllowed = false,
            HideWhenEmpty = true,
            ShowAggregateRating = true,
            ShowRatingDistribution = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.ReviewRequests.Add(new ReviewRequest
        {
            Id = requestId,
            TenantId = tenantId,
            SubjectType = ReviewSubjectTypes.Venue,
            SubjectId = tenantId,
            ReservationId = reservationId,
            CustomerEmailSnapshot = $"guest-{suffix}@example.com",
            CustomerEmailHash = $"email-hash-{suffix}",
            Locale = "en-US",
            TokenHash = $"token-hash-{suffix}",
            ReminderTokenHash = $"reminder-hash-{suffix}",
            OptOutTokenHash = $"optout-hash-{suffix}",
            Status = ReviewRequestStatuses.Sent,
            SentAtUtc = now,
            ExpiresAtUtc = now.AddDays(30),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.Reviews.Add(new Review
        {
            Id = reviewId,
            TenantId = tenantId,
            SubjectType = ReviewSubjectTypes.Venue,
            SubjectId = tenantId,
            ReservationId = reservationId,
            ReviewRequestId = requestId,
            Source = ReviewSources.VerifiedBooking,
            Rating = 5,
            ReviewText = $"Great event at {suffix}",
            AuthorDisplayName = "Guest A.",
            AuthorDisplayMode = ReviewDisplayNameModes.FirstAndLastInitial,
            AuthorLocale = "en-US",
            EventDate = new DateOnly(2026, 12, 15),
            Status = ReviewStatuses.Pending,
            ConsentedAtUtc = now,
            SubmittedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.ReviewPhotos.Add(new ReviewPhoto
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewId = reviewId,
            StorageProvider = "LocalDisk",
            StorageKey = $"tenants/{tenantId:N}/reviews/{reviewId:N}/photo-1.jpg",
            PublicUrl = $"/uploads/tenants/{tenantId:N}/reviews/{reviewId:N}/photo-1.jpg",
            ContentType = "image/jpeg",
            FileSizeBytes = 20480,
            SortOrder = 0,
            ExifStripped = true,
            CreatedAtUtc = now
        });

        db.ReviewOptOuts.Add(new ReviewOptOut
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EmailHash = $"optout-email-{suffix}",
            Source = ReviewOptOutSources.EmailLink,
            OptedOutAtUtc = now
        });

        db.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReviewId = reviewId,
            ReviewRequestId = requestId,
            ActorRole = VenueMembershipRoles.Manager,
            Action = ReviewAuditActions.ReviewSubmitted,
            FromStatus = null,
            ToStatus = ReviewStatuses.Pending,
            Summary = "Submitted review",
            MetadataJson = "{}",
            CreatedAtUtc = now
        });
    }

    private static ICurrentUserService CreateMockUser(Guid userId, bool isAuthenticated, bool isAdministrator, string role)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(isAuthenticated);
        user.UserId.Returns(userId);
        user.IsAdministrator.Returns(isAdministrator);
        user.IsInRole(role).Returns(true);
        user.Roles.Returns([role]);
        user.Email.Returns("user@example.com");
        user.FullName.Returns("Test User");
        return user;
    }

    private static Tenant CreateTenant(Guid id, string slug, string name, DateTimeOffset createdAt) =>
        new()
        {
            Id = id,
            Slug = slug,
            Name = name,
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

    private static EventReservation CreateReservation(Guid id, Guid tenantId, Guid leadId, DateOnly eventDate, DateTimeOffset createdAt) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            LeadId = leadId,
            EventDate = eventDate,
            PackageName = "Grand Ballroom",
            Status = ReservationStatuses.Contracted,
            TotalContractCents = 500000,
            DepositPaidCents = 50000,
            CreatedAtUtc = createdAt
        };

    private static ResolvedTenant CreateResolvedTenant(Guid id, string slug, string name) =>
        new(
            id,
            slug,
            name,
            "America/Chicago",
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
