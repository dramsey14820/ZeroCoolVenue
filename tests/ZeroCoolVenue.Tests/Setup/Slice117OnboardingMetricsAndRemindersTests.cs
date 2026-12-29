using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice117OnboardingMetricsAndRemindersTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 29, 15, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private Guid _tenantActiveId;
    private Guid _tenantStalled4dId;
    private Guid _tenantStalled11dId;
    private Guid _tenantAbandoned15dId;
    private Guid _tenantOptedOutId;
    private Guid _tenantFormulaId;
    private Guid _ownerUserId;
    private Guid _readOnlyUserId;
    private Guid _adminUserId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice117_metrics_{Guid.NewGuid():N}";
        var connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _connection = new SqliteConnection(connectionString);
        await _connection.OpenAsync();

        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;

        var bootstrapFactory = CreateDbContextFactory(tenantId: null);
        await using var db = await bootstrapFactory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        var timeProvider = new MutableTimeProvider(BaseUtcNow);
        await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, timeProvider);

        _tenantActiveId = Guid.NewGuid();
        _tenantStalled4dId = Guid.NewGuid();
        _tenantStalled11dId = Guid.NewGuid();
        _tenantAbandoned15dId = Guid.NewGuid();
        _tenantOptedOutId = Guid.NewGuid();
        _tenantFormulaId = Guid.NewGuid();
        _ownerUserId = Guid.NewGuid();
        _readOnlyUserId = Guid.NewGuid();
        _adminUserId = Guid.NewGuid();

        var adminRoleId = Guid.NewGuid();
        db.Roles.Add(new IdentityRole<Guid>
        {
            Id = adminRoleId,
            Name = AppRoles.Administrator,
            NormalizedName = AppRoles.Administrator.ToUpperInvariant()
        });

        db.Users.AddRange(
            new ApplicationUser
            {
                Id = _ownerUserId,
                UserName = "owner@starlight.com",
                NormalizedUserName = "OWNER@STARLIGHT.COM",
                Email = "owner@starlight.com",
                NormalizedEmail = "OWNER@STARLIGHT.COM",
                FullName = "Jordan Owner",
                TenantId = _tenantActiveId,
                IsActive = true,
                CreatedAtUtc = BaseUtcNow.AddDays(-10)
            },
            new ApplicationUser
            {
                Id = _readOnlyUserId,
                UserName = "viewer@starlight.com",
                NormalizedUserName = "VIEWER@STARLIGHT.COM",
                Email = "viewer@starlight.com",
                NormalizedEmail = "VIEWER@STARLIGHT.COM",
                FullName = "Riley Viewer",
                TenantId = _tenantActiveId,
                IsActive = true,
                CreatedAtUtc = BaseUtcNow.AddDays(-5)
            },
            new ApplicationUser
            {
                Id = _adminUserId,
                UserName = "david@zerocoolvenue.com",
                NormalizedUserName = "DAVID@ZEROCOOLVENUE.COM",
                Email = "david@zerocoolvenue.com",
                NormalizedEmail = "DAVID@ZEROCOOLVENUE.COM",
                FullName = "David Admin",
                TenantId = null,
                IsActive = true,
                CreatedAtUtc = BaseUtcNow.AddDays(-60)
            });

        db.UserRoles.Add(new IdentityUserRole<Guid>
        {
            UserId = _adminUserId,
            RoleId = adminRoleId
        });

        db.Tenants.AddRange(
            CreateTenant(_tenantActiveId, "Starlight Hall", "starlight-hall", "owner@starlight.com", isPublished: false, BaseUtcNow.AddDays(-5)),
            CreateTenant(_tenantStalled4dId, "Cedar Pavilion", "cedar-pavilion", "cedar@example.com", isPublished: false, BaseUtcNow.AddDays(-8)),
            CreateTenant(_tenantStalled11dId, "Willow Gardens", "willow-gardens", "willow@example.com", isPublished: false, BaseUtcNow.AddDays(-14)),
            CreateTenant(_tenantAbandoned15dId, "Harbor Loft", "harbor-loft", "harbor@example.com", isPublished: false, BaseUtcNow.AddDays(-20)),
            CreateTenant(_tenantOptedOutId, "Meadow Barn", "meadow-barn", "meadow@example.com", isPublished: false, BaseUtcNow.AddDays(-7)),
            CreateTenant(_tenantFormulaId, "=CMD|' /C calc'!A0", "formula-venue", "formula@example.com", isPublished: true, BaseUtcNow.AddDays(-12)));

        db.TenantDomains.AddRange(
            CreateDomain(_tenantActiveId, "starlight-hall.zerocoolvenue.com"),
            CreateDomain(_tenantStalled4dId, "cedar-pavilion.zerocoolvenue.com"),
            CreateDomain(_tenantStalled11dId, "willow-gardens.zerocoolvenue.com"),
            CreateDomain(_tenantAbandoned15dId, "harbor-loft.zerocoolvenue.com"),
            CreateDomain(_tenantOptedOutId, "meadow-barn.zerocoolvenue.com"),
            CreateDomain(_tenantFormulaId, "formula-venue.zerocoolvenue.com"));

        db.UserVenueMemberships.AddRange(
            new UserVenueMembership
            {
                Id = Guid.NewGuid(),
                UserId = _ownerUserId,
                TenantId = _tenantActiveId,
                Role = VenueMembershipRoles.Owner,
                IsPrimaryOwner = true,
                IsActive = true,
                CreatedAtUtc = BaseUtcNow.AddDays(-5),
                UpdatedAtUtc = BaseUtcNow.AddDays(-5)
            },
            new UserVenueMembership
            {
                Id = Guid.NewGuid(),
                UserId = _readOnlyUserId,
                TenantId = _tenantActiveId,
                Role = VenueMembershipRoles.ReadOnly,
                IsPrimaryOwner = false,
                IsActive = true,
                CreatedAtUtc = BaseUtcNow.AddDays(-5),
                UpdatedAtUtc = BaseUtcNow.AddDays(-5)
            });

        db.VenueSetupProgress.AddRange(
            new VenueSetupProgress
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantActiveId,
                State = SetupProgressStates.InSetup,
                ProgressPercent = 40,
                StartedAtUtc = BaseUtcNow.AddDays(-5),
                LastActivityAtUtc = BaseUtcNow.AddHours(-2),
                RemindersSentCount = 0,
                RemindersOptedOut = false,
                CreatedAtUtc = BaseUtcNow.AddDays(-5),
                UpdatedAtUtc = BaseUtcNow.AddHours(-2)
            },
            new VenueSetupProgress
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantStalled4dId,
                State = SetupProgressStates.InSetup,
                ProgressPercent = 25,
                StartedAtUtc = BaseUtcNow.AddDays(-8),
                LastActivityAtUtc = BaseUtcNow.AddDays(-4),
                RemindersSentCount = 0,
                RemindersOptedOut = false,
                CreatedAtUtc = BaseUtcNow.AddDays(-8),
                UpdatedAtUtc = BaseUtcNow.AddDays(-4)
            },
            new VenueSetupProgress
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantStalled11dId,
                State = SetupProgressStates.InSetup,
                ProgressPercent = 50,
                StartedAtUtc = BaseUtcNow.AddDays(-14),
                LastActivityAtUtc = BaseUtcNow.AddDays(-11),
                RemindersSentCount = 1,
                LastReminderSentAtUtc = BaseUtcNow.AddDays(-7),
                RemindersOptedOut = false,
                CreatedAtUtc = BaseUtcNow.AddDays(-14),
                UpdatedAtUtc = BaseUtcNow.AddDays(-11)
            },
            new VenueSetupProgress
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantAbandoned15dId,
                State = SetupProgressStates.InSetup,
                ProgressPercent = 15,
                StartedAtUtc = BaseUtcNow.AddDays(-20),
                LastActivityAtUtc = BaseUtcNow.AddDays(-15),
                RemindersSentCount = 2,
                LastReminderSentAtUtc = BaseUtcNow.AddDays(-5),
                RemindersOptedOut = false,
                CreatedAtUtc = BaseUtcNow.AddDays(-20),
                UpdatedAtUtc = BaseUtcNow.AddDays(-15)
            },
            new VenueSetupProgress
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantOptedOutId,
                State = SetupProgressStates.InSetup,
                ProgressPercent = 30,
                StartedAtUtc = BaseUtcNow.AddDays(-7),
                LastActivityAtUtc = BaseUtcNow.AddDays(-5),
                RemindersSentCount = 0,
                RemindersOptedOut = true,
                CreatedAtUtc = BaseUtcNow.AddDays(-7),
                UpdatedAtUtc = BaseUtcNow.AddDays(-5)
            },
            new VenueSetupProgress
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantFormulaId,
                State = SetupProgressStates.Live,
                ProgressPercent = 100,
                StartedAtUtc = BaseUtcNow.AddDays(-12),
                LastActivityAtUtc = BaseUtcNow.AddDays(-9),
                GoLiveAtUtc = BaseUtcNow.AddDays(-9),
                RemindersSentCount = 0,
                RemindersOptedOut = false,
                CreatedAtUtc = BaseUtcNow.AddDays(-12),
                UpdatedAtUtc = BaseUtcNow.AddDays(-9)
            });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await DisposeAsync();
    }

    [Fact]
    public void OwnerActiveMinutesCalculator_ExcludesIdleGapsLongerThan15Minutes()
    {
        var t0 = BaseUtcNow;
        var timestamps = new[]
        {
            t0,
            t0.AddMinutes(10),
            t0.AddMinutes(55), // 45-minute idle gap -> excluded
            t0.AddMinutes(60)  // 5-minute active span -> included
        };

        var activeMinutes = OnboardingActiveTimeCalculator.CalculateActiveMinutes(timestamps, idleGapExclusionMinutes: 15);
        activeMinutes.Should().Be(15);
    }

    [Fact]
    public async Task RecordOwnerStepActivity_PersistsMetadataOnlyAndExcludesIdleGaps()
    {
        var clock = new MutableTimeProvider(BaseUtcNow);
        var service = CreateMetricsService(_tenantActiveId, CreateOwnerUser(_ownerUserId, _tenantActiveId), clock);

        var invalid = await service.RecordOwnerStepActivityAsync(new RecordOwnerActivityRequest("non-existent-step"));
        invalid.Succeeded.Should().BeFalse();
        invalid.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        var ping1 = await service.RecordOwnerStepActivityAsync(new RecordOwnerActivityRequest(SetupStepKeys.Packages));
        ping1.Succeeded.Should().BeTrue();
        ping1.Value!.ActiveMinutes.Should().Be(1);
        ping1.Value.StartedNewSessionWindow.Should().BeTrue();

        clock.Advance(TimeSpan.FromMinutes(8));
        var ping2 = await service.RecordOwnerStepActivityAsync(new RecordOwnerActivityRequest(SetupStepKeys.Packages));
        ping2.Succeeded.Should().BeTrue();
        ping2.Value!.EntryId.Should().Be(ping1.Value.EntryId);
        ping2.Value.ActiveMinutes.Should().Be(9);
        ping2.Value.StartedNewSessionWindow.Should().BeFalse();

        // Advance by 30 minutes (> 15-minute idle gap): should start a new session window without counting the idle gap
        clock.Advance(TimeSpan.FromMinutes(30));
        var ping3 = await service.RecordOwnerStepActivityAsync(new RecordOwnerActivityRequest(SetupStepKeys.Packages));
        ping3.Succeeded.Should().BeTrue();
        ping3.Value!.EntryId.Should().NotBe(ping1.Value.EntryId);
        ping3.Value.ActiveMinutes.Should().Be(1);
        ping3.Value.StartedNewSessionWindow.Should().BeTrue();

        await using var db = await CreateDbContextFactory(null).CreateDbContextAsync();
        var entries = await db.OnboardingTimeEntries
            .IgnoreQueryFilters()
            .Where(e => e.TenantId == _tenantActiveId && e.ActorType == OnboardingActorTypes.Owner)
            .ToListAsync();
        entries.Should().HaveCount(2);
        entries.Sum(e => e.ActiveMinutes).Should().Be(10);

        var progress = await db.VenueSetupProgress
            .IgnoreQueryFilters()
            .FirstAsync(p => p.TenantId == _tenantActiveId);
        progress.LastActivityAtUtc.Should().Be(clock.GetUtcNow());
    }

    [Fact]
    public async Task OnboardingMetricsSupportTouchesAndReminderSweep_RejectNonAdministratorsWith403()
    {
        var clock = new MutableTimeProvider(BaseUtcNow);
        var ownerUser = CreateOwnerUser(_ownerUserId, _tenantActiveId);
        var metricsService = CreateMetricsService(_tenantActiveId, ownerUser, clock);
        var supportService = CreateSupportTouchService(ownerUser, clock);
        var reminderService = CreateReminderService(_tenantActiveId, ownerUser, clock, Substitute.For<INotificationService>());

        (await metricsService.GetDashboardAsync()).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await metricsService.GetVenueMetricsAsync(_tenantActiveId)).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await metricsService.ExportMetricsCsvAsync()).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await metricsService.StartAdminTimerAsync(new StartAdminTimerRequest(_tenantActiveId))).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await metricsService.LogAdminTimeAsync(new LogAdminTimeRequest(_tenantActiveId, 15))).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await metricsService.RecordReviewQueueTimeAsync(new RecordReviewQueueTimeRequest(_tenantActiveId, BaseUtcNow.AddMinutes(-5)))).StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        (await supportService.LogSupportTouchAsync(new LogSupportTouchRequest(_tenantActiveId, SupportTouchChannels.Call, "Stripe help", 10, SupportTouchInitiators.Owner)))
            .StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await supportService.GetVenueSupportTouchesAsync(_tenantActiveId))
            .StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await supportService.MarkResolvedAsync(Guid.NewGuid(), true))
            .StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        (await reminderService.RunDueRemindersSweepAsync()).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task AdminTimeTrackingSupportTouchesAndReporting_SeparateSelfServeFromPaidDfy()
    {
        var clock = new MutableTimeProvider(BaseUtcNow);
        var adminUser = CreateAdminUser(_adminUserId);
        var metricsService = CreateMetricsService(null, adminUser, clock);
        var supportService = CreateSupportTouchService(adminUser, clock);

        // 1. Start/stop self-serve admin timer (20 minutes)
        var start = await metricsService.StartAdminTimerAsync(
            new StartAdminTimerRequest(_tenantActiveId, SetupStepKeys.Payments, IsDoneForYou: false, Note: "Helped connect Stripe"));
        start.Succeeded.Should().BeTrue();

        clock.Advance(TimeSpan.FromMinutes(20));
        var stop = await metricsService.StopAdminTimerAsync(start.Value!.Id, new StopAdminTimerRequest("Connected successfully"));
        stop.Succeeded.Should().BeTrue();
        stop.Value!.ActiveMinutes.Should().Be(20);
        stop.Value.EndedAtUtc.Should().NotBeNull();

        // 2. Automatic review-queue capture (12 minutes)
        var reviewCapture = await metricsService.RecordReviewQueueTimeAsync(
            new RecordReviewQueueTimeRequest(_tenantActiveId, clock.GetUtcNow().AddMinutes(-12), clock.GetUtcNow(), "Go-live review"));
        reviewCapture.Succeeded.Should().BeTrue();
        reviewCapture.Value!.Source.Should().Be(OnboardingTimeSources.ReviewQueue);
        reviewCapture.Value.ActiveMinutes.Should().Be(12);

        // 3. Paid Done-For-You time (180 minutes - MUST NOT count against 120-min self-serve target)
        var dfyLog = await metricsService.LogAdminTimeAsync(
            new LogAdminTimeRequest(_tenantActiveId, 180, SetupStepKeys.PhotosGallery, IsDoneForYou: true, Note: "Paid DFY gallery upload"));
        dfyLog.Succeeded.Should().BeTrue();

        // 4. Support touch via service hook (15 minutes)
        var touch = await supportService.LogSupportTouchAsync(
            new LogSupportTouchRequest(_tenantActiveId, SupportTouchChannels.Call, "Stripe onboarding question", 15, SupportTouchInitiators.Owner, SetupStepKeys.Payments, IsResolved: false, Note: "Quick walkthrough"));
        touch.Succeeded.Should().BeTrue();
        touch.Value!.Minutes.Should().Be(15);

        var resolved = await supportService.MarkResolvedAsync(touch.Value.Id, isResolved: true);
        resolved.Succeeded.Should().BeTrue();
        resolved.Value!.IsResolved.Should().BeTrue();

        // Verify per-venue metrics: SelfServeAdmin=32 (20+12), SupportTouch=15, TotalSelfServe=47 (<= 120 target), DFY=180 separate!
        var venueMetrics = await metricsService.GetVenueMetricsAsync(_tenantActiveId);
        venueMetrics.Succeeded.Should().BeTrue();
        venueMetrics.Value!.SelfServeAdminMinutes.Should().Be(32);
        venueMetrics.Value.SupportTouchCount.Should().Be(1);
        venueMetrics.Value.SupportTouchMinutes.Should().Be(15);
        venueMetrics.Value.TotalSelfServePlatformMinutes.Should().Be(47);
        venueMetrics.Value.DoneForYouMinutes.Should().Be(180);
        venueMetrics.Value.MeetsPlatformTarget.Should().BeTrue();

        var dashboard = await metricsService.GetDashboardAsync();
        dashboard.Succeeded.Should().BeTrue();
        dashboard.Value!.TargetPlatformMinutesPerVenue.Should().Be(120);
        dashboard.Value.TotalVenues.Should().Be(6);
        dashboard.Value.LiveVenues.Should().Be(1);
        dashboard.Value.AbandonedVenues.Should().Be(1);
        dashboard.Value.AverageWallClockDaysToGoLive.Should().BeApproximately(3.0, 0.05);
        dashboard.Value.RecentSupportTouches.Should().ContainSingle(t => t.Id == touch.Value.Id && t.IsResolved);
    }

    [Fact]
    public async Task ExportMetricsCsv_NeutralizesSpreadsheetFormulaInjection()
    {
        var clock = new MutableTimeProvider(BaseUtcNow);
        var metricsService = CreateMetricsService(null, CreateAdminUser(_adminUserId), clock);

        var csvResult = await metricsService.ExportMetricsCsvAsync();
        csvResult.Succeeded.Should().BeTrue();
        var csv = csvResult.Value!;

        csv.Should().Contain("TenantId,VenueName,VenueSlug,SetupState,HealthStatus");
        csv.Should().Contain("\"'=CMD|' /C calc'!A0\"");
        csv.Should().NotContain(",=CMD|");
    }

    [Fact]
    public async Task StallReminderSweep_SendsAt3And10Days_StopsAfter2_HonorsOptOut_AndFlagsAbandoned()
    {
        var clock = new MutableTimeProvider(BaseUtcNow);
        var notifications = Substitute.For<INotificationService>();
        var sentCalls = new List<(Guid TenantId, SendTemplatedEmailRequest Request)>();

        notifications
            .SendTemplatedEmailForTenantAsync(
                Arg.Any<Guid>(),
                Arg.Any<SendTemplatedEmailRequest>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var tid = callInfo.ArgAt<Guid>(0);
                var req = callInfo.ArgAt<SendTemplatedEmailRequest>(1);
                sentCalls.Add((tid, req));
                return Task.FromResult(NotificationResult.Ok(
                    new NotificationDispatchResponse(
                        Guid.NewGuid(),
                        NotificationChannels.Email,
                        EmailProviders.Stub,
                        req.TemplateType,
                        req.ToEmail,
                        "Sent",
                        "stub-1",
                        null,
                        clock.GetUtcNow())));
            });

        var reminderService = CreateReminderService(null, CreateAdminUser(_adminUserId), clock, notifications);
        var sweepResult = await reminderService.RunDueRemindersSweepAsync();

        sweepResult.Succeeded.Should().BeTrue();
        var summary = sweepResult.Value!;
        summary.RemindersSent.Should().Be(2);
        summary.SkippedOptedOut.Should().Be(1);
        summary.SkippedMaxReached.Should().Be(1);
        summary.AbandonedCount.Should().Be(1);
        summary.NotifiedTenantIds.Should().BeEquivalentTo([_tenantStalled4dId, _tenantStalled11dId]);

        sentCalls.Should().HaveCount(2);
        sentCalls.Should().OnlyContain(c => c.Request.TemplateType == NotificationTemplates.SetupStallReminder);
        sentCalls.Should().OnlyContain(c => c.Request.Tokens["SetupUrl"].EndsWith("/admin/setup", StringComparison.Ordinal));

        await using var db = await CreateDbContextFactory(null).CreateDbContextAsync();
        var progress4d = await db.VenueSetupProgress.IgnoreQueryFilters().FirstAsync(p => p.TenantId == _tenantStalled4dId);
        progress4d.RemindersSentCount.Should().Be(1);
        progress4d.LastReminderSentAtUtc.Should().Be(BaseUtcNow);

        var progress11d = await db.VenueSetupProgress.IgnoreQueryFilters().FirstAsync(p => p.TenantId == _tenantStalled11dId);
        progress11d.RemindersSentCount.Should().Be(2);

        var auditEntries = await db.SetupAuditEntries
            .IgnoreQueryFilters()
            .Where(a => a.Action == "SetupStallReminderSent")
            .ToListAsync();
        auditEntries.Should().HaveCount(2);

        // Running sweep again immediately should send 0 reminders (cap + cooldown)
        var secondSweep = await reminderService.ProcessDueRemindersForAllTenantsAsync();
        secondSweep.RemindersSent.Should().Be(0);
    }

    [Fact]
    public async Task UpdateReminderPreference_OptOutPersistsWithAuditAndBlocksReadOnlyUsers()
    {
        var clock = new MutableTimeProvider(BaseUtcNow);
        var notifications = Substitute.For<INotificationService>();

        var readOnlyService = CreateReminderService(_tenantActiveId, CreateReadOnlyUser(_readOnlyUserId, _tenantActiveId), clock, notifications);
        var forbidden = await readOnlyService.UpdateCurrentVenueReminderPreferenceAsync(new UpdateReminderPreferenceRequest(true));
        forbidden.Succeeded.Should().BeFalse();
        forbidden.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var ownerService = CreateReminderService(_tenantActiveId, CreateOwnerUser(_ownerUserId, _tenantActiveId), clock, notifications);
        var updated = await ownerService.UpdateCurrentVenueReminderPreferenceAsync(new UpdateReminderPreferenceRequest(true));
        updated.Succeeded.Should().BeTrue();
        updated.Value!.RemindersOptedOut.Should().BeTrue();

        var fetched = await ownerService.GetCurrentVenueReminderPreferenceAsync();
        fetched.Succeeded.Should().BeTrue();
        fetched.Value!.RemindersOptedOut.Should().BeTrue();

        await using var db = await CreateDbContextFactory(null).CreateDbContextAsync();
        var audit = await db.SetupAuditEntries
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _tenantActiveId && a.Action == "SetupReminderPreferenceUpdated");
        audit.Should().NotBeNull();
    }

    [Fact]
    public void SetupStallReminderTemplate_RendersHtmlEncodedAndLoginGatedLink()
    {
        var renderer = new NotificationTemplateRenderer();
        var rendered = renderer.Render(
            NotificationTemplates.SetupStallReminder,
            "Cedar <Pavilion>\r\nInjected",
            new Dictionary<string, string>
            {
                ["ProgressPercent"] = "35",
                ["NextStepTitle"] = "Connect <Stripe>",
                ["SetupUrl"] = "https://cedar.zerocoolvenue.com/admin/setup",
                ["ReminderNumber"] = "1",
                ["TotalReminders"] = "2"
            });

        rendered.Subject.Should().NotContain("\r").And.NotContain("\n");
        rendered.PlainTextBody.Should().Contain("https://cedar.zerocoolvenue.com/admin/setup");
        rendered.HtmlBody.Should().Contain("Cedar &lt;Pavilion&gt;");
        rendered.HtmlBody.Should().Contain("Connect &lt;Stripe&gt;");
        rendered.HtmlBody.Should().Contain("/admin/setup");
    }

    [Fact]
    public void SuperAdminOnboardingMetricsAndVenueAdminSetup_RenderCleanlyInBunit()
    {
        using var ctx = new TestContext();
        var metricsService = Substitute.For<IOnboardingMetricsService>();
        var supportService = Substitute.For<ISupportTouchService>();
        var reminderService = Substitute.For<ISetupStallReminderService>();

        var timerId = Guid.NewGuid();
        var dashboard = new OnboardingMetricsDashboardDto(
            TargetPlatformMinutesPerVenue: 120,
            IdleGapExclusionMinutes: 15,
            AbandonedAfterDays: 14,
            StallReminderDays: [3, 10],
            TotalVenues: 2,
            LiveVenues: 1,
            ActiveInSetupVenues: 0,
            StalledVenues: 0,
            AbandonedVenues: 1,
            VenuesMeetingTarget: 2,
            AverageSelfServePlatformMinutes: 42.5,
            MedianSelfServePlatformMinutes: 42.5,
            AverageWallClockDaysToGoLive: 3.5,
            ActiveAdminTimer: new OnboardingTimeEntryDto(
                timerId,
                _tenantActiveId,
                "Starlight Hall",
                OnboardingActorTypes.Admin,
                _adminUserId,
                SetupStepKeys.Payments,
                BaseUtcNow.AddMinutes(-10),
                null,
                10,
                OnboardingTimeSources.Manual,
                IsDoneForYou: false,
                "Helping with Stripe",
                BaseUtcNow.AddMinutes(-10)),
            Venues:
            [
                new VenueOnboardingMetricsDto(
                    _tenantActiveId,
                    "Starlight Hall",
                    "starlight-hall",
                    SetupProgressStates.InSetup,
                    OnboardingHealthStatuses.Abandoned,
                    40,
                    HasActiveDoneForYou: false,
                    BaseUtcNow.AddDays(-20),
                    BaseUtcNow.AddDays(-15),
                    null,
                    null,
                    15,
                    OwnerActiveMinutes: 35,
                    SelfServeAdminMinutes: 30,
                    DoneForYouMinutes: 120,
                    SupportTouchCount: 1,
                    SupportTouchMinutes: 15,
                    TotalSelfServePlatformMinutes: 45,
                    MeetsPlatformTarget: true,
                    RemindersSentCount: 2,
                    BaseUtcNow.AddDays(-5),
                    RemindersOptedOut: false,
                    StepBreakdown: [])
            ],
            RecentSupportTouches:
            [
                new SupportTouchDto(
                    Guid.NewGuid(),
                    _tenantActiveId,
                    "Starlight Hall",
                    BaseUtcNow.AddHours(-1),
                    SupportTouchChannels.Call,
                    SetupStepKeys.Payments,
                    "Stripe walkthrough",
                    15,
                    SupportTouchInitiators.Owner,
                    IsResolved: false,
                    "Walked through bank routing",
                    _adminUserId,
                    BaseUtcNow.AddHours(-1))
            ]);

        metricsService.GetDashboardAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(SetupResult.Ok(dashboard)));

        ctx.Services.AddSingleton(metricsService);
        ctx.Services.AddSingleton(supportService);
        ctx.Services.AddSingleton(reminderService);

        var metricsCut = ctx.RenderComponent<SuperAdminOnboardingMetrics>();
        metricsCut.Find("[data-testid='metrics-target-kpi']").TextContent.Should().Contain("120");
        metricsCut.Find("[data-testid='metrics-active-timer']").TextContent.Should().Contain("Starlight Hall");
        metricsCut.Find("[data-testid='metrics-csv-export']").GetAttribute("href").Should().Be("/api/superadmin/onboarding-metrics/export.csv");
        metricsCut.Find("[data-testid='metrics-run-reminders']").Should().NotBeNull();
        metricsCut.Find($"[data-testid='metrics-venue-{_tenantActiveId}']").TextContent.Should().Contain("Abandoned");

        // Verify VenueAdminSetup renders reminder opt-out toggle when ISetupStallReminderService is registered
        using var setupCtx = new TestContext();
        var checklistService = Substitute.For<ISetupChecklistService>();
        checklistService.GetChecklistAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(SetupResult.Ok(new SetupChecklistSummaryDto(
                _tenantActiveId,
                "Starlight Hall",
                "starlight-hall",
                SetupProgressStates.InSetup,
                IsSitePublished: false,
                ProgressPercent: 40,
                CompletedApplicableCount: 4,
                TotalApplicableCount: 10,
                RequiredRemainingCount: 2,
                RecommendedRemainingCount: 4,
                CanRequestGoLive: false,
                IsOwner: true,
                CanEdit: true,
                HasActiveDoneForYou: false,
                EffectiveGoLiveGateMode: GoLiveGateModes.FirstGoLiveOnly,
                RecommendedNextStepKey: SetupStepKeys.Payments,
                RecommendedNextStepTitle: "Connect Stripe Payments",
                RecommendedNextStepRoute: "/admin/setup/payments",
                LastActivityAtUtc: BaseUtcNow,
                GoLiveAtUtc: null,
                Steps: []))));

        reminderService.GetCurrentVenueReminderPreferenceAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(SetupResult.Ok(new VenueReminderPreferenceDto(_tenantActiveId, false, 1, BaseUtcNow.AddDays(-2)))));

        setupCtx.Services.AddSingleton(checklistService);
        setupCtx.Services.AddSingleton(reminderService);

        var setupCut = setupCtx.RenderComponent<VenueAdminSetup>();
        setupCut.Find("[data-testid='setup-reminder-optout-toggle']").Should().NotBeNull();
    }

    private OnboardingMetricsService CreateMetricsService(Guid? tenantId, ICurrentUserService currentUser, TimeProvider timeProvider)
    {
        var tenantContext = CreateTenantContext(tenantId);
        var dbFactory = CreateDbContextFactory(tenantId);
        var membershipService = CreateMembershipMock(currentUser, tenantId);
        return new OnboardingMetricsService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            Options.Create(new SelfServeSetupPolicyOptions()),
            timeProvider,
            NullLogger<OnboardingMetricsService>.Instance);
    }

    private SupportTouchService CreateSupportTouchService(ICurrentUserService currentUser, TimeProvider timeProvider)
    {
        var dbFactory = CreateDbContextFactory(tenantId: null);
        return new SupportTouchService(
            dbFactory,
            currentUser,
            timeProvider,
            NullLogger<SupportTouchService>.Instance);
    }

    private SetupStallReminderService CreateReminderService(
        Guid? tenantId,
        ICurrentUserService currentUser,
        TimeProvider timeProvider,
        INotificationService notificationService)
    {
        var tenantContext = CreateTenantContext(tenantId);
        var dbFactory = CreateDbContextFactory(tenantId);
        var membershipService = CreateMembershipMock(currentUser, tenantId);
        return new SetupStallReminderService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            notificationService,
            Options.Create(new SelfServeSetupPolicyOptions()),
            Options.Create(new TenancyOptions { PlatformBaseDomain = "zerocoolvenue.com" }),
            timeProvider,
            NullLogger<SetupStallReminderService>.Instance);
    }

    private TestDbContextFactory CreateDbContextFactory(Guid? tenantId) =>
        new(_dbOptions, CreateTenantContext(tenantId));

    private static IVenueMembershipService CreateMembershipMock(ICurrentUserService user, Guid? tenantId)
    {
        var mock = Substitute.For<IVenueMembershipService>();
        if (tenantId.HasValue && user.UserId.HasValue)
        {
            var userId = user.UserId.Value;
            var email = user.Email ?? "user@starlight.com";
            var fullName = user.FullName ?? "Venue User";
            var role = user.IsInRole(AppRoles.VenueAdmin)
                ? VenueMembershipRoles.Owner
                : VenueMembershipRoles.ReadOnly;

            var membership = new VenueMembershipDto(
                Guid.NewGuid(),
                userId,
                email,
                fullName,
                tenantId.Value,
                "Starlight Hall",
                "starlight-hall",
                role,
                string.Equals(role, VenueMembershipRoles.Owner, StringComparison.Ordinal),
                true,
                BaseUtcNow,
                BaseUtcNow);

            mock.GetMembershipAsync(userId, tenantId.Value, Arg.Any<CancellationToken>())
                .Returns(membership);
        }

        return mock;
    }

    private static ITenantContext CreateTenantContext(Guid? tenantId)
    {
        var ctx = Substitute.For<ITenantContext>();
        ctx.IsResolved.Returns(tenantId.HasValue);
        ctx.IsPlatformRoot.Returns(!tenantId.HasValue);
        ctx.TenantId.Returns(tenantId);
        ctx.Slug.Returns(tenantId.HasValue ? "starlight-hall" : null);
        ctx.Name.Returns(tenantId.HasValue ? "Starlight Hall" : null);
        ctx.TimeZoneId.Returns("America/Chicago");
        return ctx;
    }

    private static Tenant CreateTenant(Guid id, string name, string slug, string email, bool isPublished, DateTimeOffset createdAtUtc) =>
        new()
        {
            Id = id,
            Name = name,
            Slug = slug,
            ContactEmail = email,
            ContactPhone = "512-555-0100",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            IsSitePublished = isPublished,
            SitePublishedAtUtc = isPublished ? createdAtUtc.AddDays(3) : null,
            CreatedAtUtc = createdAtUtc
        };

    private static TenantDomain CreateDomain(Guid tenantId, string hostName) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            HostName = hostName,
            IsPrimary = true
        };

    private static ICurrentUserService CreateOwnerUser(Guid userId, Guid tenantId)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(userId);
        user.Email.Returns("owner@starlight.com");
        user.FullName.Returns("Jordan Owner");
        user.TenantId.Returns(tenantId);
        user.IsAdministrator.Returns(false);
        user.IsInRole(AppRoles.VenueAdmin).Returns(true);
        return user;
    }

    private static ICurrentUserService CreateReadOnlyUser(Guid userId, Guid tenantId)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(userId);
        user.Email.Returns("viewer@starlight.com");
        user.FullName.Returns("Riley Viewer");
        user.TenantId.Returns(tenantId);
        user.IsAdministrator.Returns(false);
        user.IsInRole(AppRoles.VenueAdmin).Returns(false);
        return user;
    }

    private static ICurrentUserService CreateAdminUser(Guid userId)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(userId);
        user.Email.Returns("david@zerocoolvenue.com");
        user.FullName.Returns("David Admin");
        user.TenantId.Returns((Guid?)null);
        user.IsAdministrator.Returns(true);
        user.IsInRole(AppRoles.Administrator).Returns(true);
        return user;
    }

    private sealed class TestDbContextFactory : IDbContextFactory<AppDbContext>
    {
        private readonly DbContextOptions<AppDbContext> _options;
        private readonly ITenantContext _tenantContext;

        public TestDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        {
            _options = options;
            _tenantContext = tenantContext;
        }

        public AppDbContext CreateDbContext() =>
            new(_options, _tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public MutableTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
