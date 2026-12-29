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
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice116DoneForYouAndAdminAssistTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 29, 14, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _ownerUserId;
    private Guid _managerUserId;
    private Guid _adminUserId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice116_dfy_{Guid.NewGuid():N}";
        var connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _connection = new SqliteConnection(connectionString);
        await _connection.OpenAsync();

        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;

        var bootstrapFactory = CreateDbContextFactory(tenantId: null);
        await using var db = await bootstrapFactory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        var fixedTime = new FixedTimeProvider(FixedUtcNow);
        await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, fixedTime);

        _tenantAId = Guid.NewGuid();
        _tenantBId = Guid.NewGuid();
        _ownerUserId = Guid.NewGuid();
        _managerUserId = Guid.NewGuid();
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
                UserName = "owner@grandview.com",
                NormalizedUserName = "OWNER@GRANDVIEW.COM",
                Email = "owner@grandview.com",
                NormalizedEmail = "OWNER@GRANDVIEW.COM",
                FullName = "Alex Owner",
                TenantId = _tenantAId,
                IsActive = true,
                CreatedAtUtc = FixedUtcNow.AddDays(-5)
            },
            new ApplicationUser
            {
                Id = _managerUserId,
                UserName = "manager@grandview.com",
                NormalizedUserName = "MANAGER@GRANDVIEW.COM",
                Email = "manager@grandview.com",
                NormalizedEmail = "MANAGER@GRANDVIEW.COM",
                FullName = "Morgan Manager",
                TenantId = _tenantAId,
                IsActive = true,
                CreatedAtUtc = FixedUtcNow.AddDays(-3)
            },
            new ApplicationUser
            {
                Id = _adminUserId,
                UserName = "david@zerocoolvenue.com",
                NormalizedUserName = "DAVID@ZEROCOOLVENUE.COM",
                Email = "david@zerocoolvenue.com",
                NormalizedEmail = "DAVID@ZEROCOOLVENUE.COM",
                FullName = "David Platform Admin",
                TenantId = null,
                IsActive = true,
                CreatedAtUtc = FixedUtcNow.AddDays(-30)
            });

        db.UserRoles.Add(new IdentityUserRole<Guid>
        {
            UserId = _adminUserId,
            RoleId = adminRoleId
        });

        db.Tenants.AddRange(
            new Tenant
            {
                Id = _tenantAId,
                Name = "Grandview Manor",
                Slug = "grandview-manor",
                ContactEmail = "events@grandview.com",
                ContactPhone = "512-555-0100",
                AddressLine = "500 Manor Way",
                CityStateZip = "Austin, TX 78701",
                TimeZoneId = "America/Chicago",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                BookingRulesJson = "{}",
                PaymentRulesJson = "{}",
                ProviderConfigJson = "{}",
                HomePageConfigJson = "{}",
                SiteNavigationJson = "{}",
                LocalizationConfigJson = "{}",
                VendorPolicyJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-5)
            },
            new Tenant
            {
                Id = _tenantBId,
                Name = "Lakeside Hall",
                Slug = "lakeside-hall",
                ContactEmail = "events@lakeside.com",
                ContactPhone = "512-555-0200",
                AddressLine = "100 Lake Dr",
                CityStateZip = "Austin, TX 78702",
                TimeZoneId = "America/Chicago",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                BookingRulesJson = "{}",
                PaymentRulesJson = "{}",
                ProviderConfigJson = "{}",
                HomePageConfigJson = "{}",
                SiteNavigationJson = "{}",
                LocalizationConfigJson = "{}",
                VendorPolicyJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-2)
            });

        db.UserVenueMemberships.AddRange(
            new UserVenueMembership
            {
                Id = Guid.NewGuid(),
                UserId = _ownerUserId,
                TenantId = _tenantAId,
                Role = VenueMembershipRoles.Owner,
                IsPrimaryOwner = true,
                IsActive = true,
                CreatedAtUtc = FixedUtcNow.AddDays(-5),
                UpdatedAtUtc = FixedUtcNow.AddDays(-5)
            },
            new UserVenueMembership
            {
                Id = Guid.NewGuid(),
                UserId = _managerUserId,
                TenantId = _tenantAId,
                Role = VenueMembershipRoles.Manager,
                IsPrimaryOwner = false,
                IsActive = true,
                CreatedAtUtc = FixedUtcNow.AddDays(-3),
                UpdatedAtUtc = FixedUtcNow.AddDays(-3)
            });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task OwnerSubmitsDoneForYouRequest_SetsFlagAuditsNotifiesAdmin_AndNeverLocksOutOwner()
    {
        var notifications = Substitute.For<INotificationService>();
        notifications.SendPlatformEmailAsync(Arg.Any<SendTemplatedEmailRequest>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(NotificationResult.Ok(new NotificationDispatchResponse(
                Guid.NewGuid(), NotificationChannels.Email, EmailProviders.Stub,
                NotificationTemplates.SetupDoneForYouRequested, "david@zerocoolvenue.com",
                "Sent", "stub-1", null, FixedUtcNow)));

        var service = CreateVenueDoneForYouService(
            _tenantAId,
            CreateOwnerUser(),
            CreateMembershipMock(_ownerUserId, _tenantAId, VenueMembershipRoles.Owner),
            notifications);

        var result = await service.CreateRequestAsync(
            new CreateDoneForYouRequest(
                Scope: DoneForYouScopes.SpecificSteps,
                StepKeys: [SetupStepKeys.Packages, SetupStepKeys.PhotosHero],
                ContactPreference: SupportTouchChannels.Call,
                ContactValue: "512-555-0199",
                Notes: "Please help upload our 3 wedding packages and hero photos."));

        result.Succeeded.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.Status.Should().Be(DoneForYouStatuses.Requested);
        result.Value.Scope.Should().Be(DoneForYouScopes.SpecificSteps);
        result.Value.StepKeys.Should().BeEquivalentTo([SetupStepKeys.Packages, SetupStepKeys.PhotosHero]);
        result.Value.IsActive.Should().BeTrue();

        var overviewResult = await service.GetOverviewAsync();
        overviewResult.Succeeded.Should().BeTrue();
        overviewResult.Value!.HasActiveDoneForYou.Should().BeTrue();
        overviewResult.Value.DisplayPriceCents.Should().BeNull();
        overviewResult.Value.CanEdit.Should().BeTrue();
        overviewResult.Value.RecentAuditEntries.Should().Contain(a => a.Action == "DoneForYouRequested" && !a.IsAdminAssist);

        await notifications.Received(1).SendPlatformEmailAsync(
            Arg.Is<SendTemplatedEmailRequest>(r =>
                r.ToEmail == "david@zerocoolvenue.com"
                && r.TemplateType == NotificationTemplates.SetupDoneForYouRequested),
            _tenantAId,
            Arg.Any<CancellationToken>());

        // Verify owner is NEVER locked out of self-serve checklist editing while DFY is active
        var checklistService = CreateChecklistService(
            _tenantAId,
            CreateOwnerUser(),
            CreateMembershipMock(_ownerUserId, _tenantAId, VenueMembershipRoles.Owner));
        var checklist = await checklistService.GetChecklistAsync();
        checklist.Succeeded.Should().BeTrue();
        checklist.Value!.HasActiveDoneForYou.Should().BeTrue();
        checklist.Value.CanEdit.Should().BeTrue();
        checklist.Value.IsOwner.Should().BeTrue();
    }

    [Fact]
    public async Task ManagerCannotSubmitOrWithdraw_DuplicateActiveReturns409_OwnerWithdrawClearsFlag()
    {
        var notifications = Substitute.For<INotificationService>();
        var managerService = CreateVenueDoneForYouService(
            _tenantAId,
            CreateManagerUser(),
            CreateMembershipMock(_managerUserId, _tenantAId, VenueMembershipRoles.Manager),
            notifications);

        var managerCreate = await managerService.CreateRequestAsync(
            new CreateDoneForYouRequest(DoneForYouScopes.WholeSetup, null, SupportTouchChannels.Email, "manager@grandview.com"));
        managerCreate.Succeeded.Should().BeFalse();
        managerCreate.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var ownerService = CreateVenueDoneForYouService(
            _tenantAId,
            CreateOwnerUser(),
            CreateMembershipMock(_ownerUserId, _tenantAId, VenueMembershipRoles.Owner),
            notifications);

        var firstCreate = await ownerService.CreateRequestAsync(
            new CreateDoneForYouRequest(DoneForYouScopes.WholeSetup, null, SupportTouchChannels.Email, "owner@grandview.com"));
        firstCreate.Succeeded.Should().BeTrue();

        var duplicateCreate = await ownerService.CreateRequestAsync(
            new CreateDoneForYouRequest(DoneForYouScopes.WholeSetup, null, SupportTouchChannels.Email, "owner@grandview.com"));
        duplicateCreate.Succeeded.Should().BeFalse();
        duplicateCreate.StatusCode.Should().Be(StatusCodes.Status409Conflict);

        var managerWithdraw = await managerService.WithdrawRequestAsync(firstCreate.Value!.Id);
        managerWithdraw.Succeeded.Should().BeFalse();
        managerWithdraw.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var ownerWithdraw = await ownerService.WithdrawRequestAsync(firstCreate.Value.Id);
        ownerWithdraw.Succeeded.Should().BeTrue();
        ownerWithdraw.Value!.Status.Should().Be(DoneForYouStatuses.Declined);
        ownerWithdraw.Value.IsActive.Should().BeFalse();

        var overview = await ownerService.GetOverviewAsync();
        overview.Value!.HasActiveDoneForYou.Should().BeFalse();
        overview.Value.RecentAuditEntries.Should().Contain(a => a.Action == "DoneForYouWithdrawn");
    }

    [Fact]
    public async Task DoneForYouDisabledOrInvalidInput_Returns400_AndConfiguredDisplayPriceIsReturned()
    {
        var notifications = Substitute.For<INotificationService>();
        var disabledPolicy = new SelfServeSetupPolicyOptions { DoneForYouEnabled = false };
        var disabledService = CreateVenueDoneForYouService(
            _tenantAId,
            CreateOwnerUser(),
            CreateMembershipMock(_ownerUserId, _tenantAId, VenueMembershipRoles.Owner),
            notifications,
            disabledPolicy);

        var disabledAttempt = await disabledService.CreateRequestAsync(
            new CreateDoneForYouRequest(DoneForYouScopes.WholeSetup, null, SupportTouchChannels.Call, "512-555-0199"));
        disabledAttempt.Succeeded.Should().BeFalse();
        disabledAttempt.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        var pricedPolicy = new SelfServeSetupPolicyOptions { DoneForYouEnabled = true, DoneForYouDisplayPriceCents = 49500 };
        var pricedService = CreateVenueDoneForYouService(
            _tenantAId,
            CreateOwnerUser(),
            CreateMembershipMock(_ownerUserId, _tenantAId, VenueMembershipRoles.Owner),
            notifications,
            pricedPolicy);

        var overview = await pricedService.GetOverviewAsync();
        overview.Succeeded.Should().BeTrue();
        overview.Value!.DisplayPriceCents.Should().Be(49500);

        var invalidStepAttempt = await pricedService.CreateRequestAsync(
            new CreateDoneForYouRequest(DoneForYouScopes.SpecificSteps, ["not-a-real-step"], SupportTouchChannels.Call, "512-555-0199"));
        invalidStepAttempt.Succeeded.Should().BeFalse();
        invalidStepAttempt.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        var blankContactAttempt = await pricedService.CreateRequestAsync(
            new CreateDoneForYouRequest(DoneForYouScopes.WholeSetup, null, SupportTouchChannels.Email, "   "));
        blankContactAttempt.Succeeded.Should().BeFalse();
        blankContactAttempt.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
    }

    [Fact]
    public async Task PlatformAdminManagesDoneForYouQueueLifecycle_EnforcesAdminOnly_AndSyncsActiveFlag()
    {
        var notifications = Substitute.For<INotificationService>();
        var ownerService = CreateVenueDoneForYouService(
            _tenantAId,
            CreateOwnerUser(),
            CreateMembershipMock(_ownerUserId, _tenantAId, VenueMembershipRoles.Owner),
            notifications);

        var created = await ownerService.CreateRequestAsync(
            new CreateDoneForYouRequest(DoneForYouScopes.WholeSetup, null, SupportTouchChannels.Text, "+15125550199"));
        created.Succeeded.Should().BeTrue();
        var requestId = created.Value!.Id;

        var nonAdminQueueService = CreatePlatformDoneForYouService(CreateOwnerUser());
        var forbiddenQueue = await nonAdminQueueService.GetQueueAsync();
        forbiddenQueue.Succeeded.Should().BeFalse();
        forbiddenQueue.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var forbiddenUpdate = await nonAdminQueueService.UpdateRequestAsync(
            requestId,
            new UpdateDoneForYouRequest(DoneForYouStatuses.Quoted, 75000, "Full setup package"));
        forbiddenUpdate.Succeeded.Should().BeFalse();
        forbiddenUpdate.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var adminQueueService = CreatePlatformDoneForYouService(CreateAdminUser());
        var queueBefore = await adminQueueService.GetQueueAsync();
        queueBefore.Succeeded.Should().BeTrue();
        queueBefore.Value!.ActiveCount.Should().Be(1);
        queueBefore.Value.ActiveRequests.Should().ContainSingle(r => r.Id == requestId && r.VenueSlug == "grandview-manor");

        // Quoted -> AcceptedPaid -> InProgress (HasActiveDoneForYou stays true)
        var quoted = await adminQueueService.UpdateRequestAsync(
            requestId,
            new UpdateDoneForYouRequest(DoneForYouStatuses.Quoted, 75000, "Includes full gallery & package migration", "Called Alex"));
        quoted.Succeeded.Should().BeTrue();
        quoted.Value!.QuoteAmountCents.Should().Be(75000);
        quoted.Value.Status.Should().Be(DoneForYouStatuses.Quoted);

        var paid = await adminQueueService.UpdateRequestAsync(
            requestId,
            new UpdateDoneForYouRequest(DoneForYouStatuses.AcceptedPaid, 75000, "Paid offline via invoice", "Ready to start"));
        paid.Succeeded.Should().BeTrue();

        var inProgress = await adminQueueService.UpdateRequestAsync(
            requestId,
            new UpdateDoneForYouRequest(DoneForYouStatuses.InProgress, 75000, "Paid offline via invoice", "Importing photos"));
        inProgress.Succeeded.Should().BeTrue();

        // Owner cannot withdraw once AcceptedPaid/InProgress
        var blockedWithdraw = await ownerService.WithdrawRequestAsync(requestId);
        blockedWithdraw.Succeeded.Should().BeFalse();
        blockedWithdraw.StatusCode.Should().Be(StatusCodes.Status409Conflict);

        await using (var verifyDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync())
        {
            var progress = await verifyDb.VenueSetupProgress.IgnoreQueryFilters().SingleAsync(p => p.TenantId == _tenantAId);
            progress.HasActiveDoneForYou.Should().BeTrue();
        }

        // Done -> HasActiveDoneForYou becomes false and moves to ClosedRequests
        var done = await adminQueueService.UpdateRequestAsync(
            requestId,
            new UpdateDoneForYouRequest(DoneForYouStatuses.Done, 75000, "Completed", "All steps populated"));
        done.Succeeded.Should().BeTrue();
        done.Value!.IsActive.Should().BeFalse();

        var queueAfter = await adminQueueService.GetQueueAsync();
        queueAfter.Value!.ActiveCount.Should().Be(0);
        queueAfter.Value.CompletedCount.Should().Be(1);
        queueAfter.Value.ClosedRequests.Should().ContainSingle(r => r.Id == requestId && r.Status == DoneForYouStatuses.Done);

        await using (var verifyDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync())
        {
            var progress = await verifyDb.VenueSetupProgress.IgnoreQueryFilters().SingleAsync(p => p.TenantId == _tenantAId);
            progress.HasActiveDoneForYou.Should().BeFalse();

            var adminAudits = await verifyDb.SetupAuditEntries.IgnoreQueryFilters()
                .Where(a => a.TenantId == _tenantAId && a.Action == "DoneForYouStatusUpdated" && a.IsAdminAssist)
                .ToListAsync();
            adminAudits.Should().HaveCount(4);
        }

        // Tenant B isolation: Tenant B overview sees zero requests from Tenant A
        var tenantBOwnerService = CreateVenueDoneForYouService(
            _tenantBId,
            CreateOwnerUser(),
            CreateMembershipMock(_ownerUserId, _tenantBId, VenueMembershipRoles.Owner),
            notifications);
        var tenantBOverview = await tenantBOwnerService.GetOverviewAsync();
        tenantBOverview.Succeeded.Should().BeTrue();
        tenantBOverview.Value!.RequestHistory.Should().BeEmpty();
        tenantBOverview.Value.HasActiveDoneForYou.Should().BeFalse();
    }

    [Fact]
    public async Task PlatformAdminStartsAndExitsAuditedAdminAssistMode_WithoutSilentImpersonation()
    {
        var notifications = Substitute.For<INotificationService>();
        var ownerDfyService = CreateVenueDoneForYouService(
            _tenantAId,
            CreateOwnerUser(),
            CreateMembershipMock(_ownerUserId, _tenantAId, VenueMembershipRoles.Owner),
            notifications);
        var dfy = await ownerDfyService.CreateRequestAsync(
            new CreateDoneForYouRequest(DoneForYouScopes.WholeSetup, null, SupportTouchChannels.Call, "512-555-0199"));

        var ownerAssistService = CreateAdminAssistService(_tenantAId, CreateOwnerUser());
        var forbiddenStart = await ownerAssistService.StartAssistSessionAsync(_tenantAId, new StartAdminAssistRequest("Sneaky"));
        forbiddenStart.Succeeded.Should().BeFalse();
        forbiddenStart.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var adminAssistService = CreateAdminAssistService(_tenantAId, CreateAdminUser());

        // Cross-tenant DFY request ID is rejected
        var crossTenantStart = await adminAssistService.StartAssistSessionAsync(
            _tenantBId,
            new StartAdminAssistRequest("Wrong venue", dfy.Value!.Id));
        crossTenantStart.Succeeded.Should().BeFalse();
        crossTenantStart.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // Start valid assist session on Tenant A
        var started = await adminAssistService.StartAssistSessionAsync(
            _tenantAId,
            new StartAdminAssistRequest("Helping configure packages", dfy.Value.Id));
        started.Succeeded.Should().BeTrue();
        started.Value!.AdminUserId.Should().Be(_adminUserId);
        started.Value.AdminName.Should().Be("David Platform Admin");
        started.Value.VenueSlug.Should().Be("grandview-manor");
        started.Value.AdminSetupUrl.Should().Be("/admin/setup?venue=grandview-manor");
        started.Value.DoneForYouRequestId.Should().Be(dfy.Value.Id);

        var statusWhileActive = await adminAssistService.GetCurrentVenueAssistStatusAsync();
        statusWhileActive.Succeeded.Should().BeTrue();
        statusWhileActive.Value!.IsPlatformAdministrator.Should().BeTrue();
        statusWhileActive.Value.HasActiveSession.Should().BeTrue();
        statusWhileActive.Value.ActiveSession!.SessionId.Should().Be(started.Value.SessionId);

        var activeList = await adminAssistService.GetActiveAdminSessionsAsync();
        activeList.Succeeded.Should().BeTrue();
        activeList.Value.Should().ContainSingle(s => s.TenantId == _tenantAId && s.SessionId == started.Value.SessionId);

        // Exit assist mode
        var ended = await adminAssistService.EndAssistSessionAsync(_tenantAId, new EndAdminAssistRequest("Finished package setup"));
        ended.Succeeded.Should().BeTrue();

        var statusAfterExit = await adminAssistService.GetCurrentVenueAssistStatusAsync();
        statusAfterExit.Succeeded.Should().BeTrue();
        statusAfterExit.Value!.HasActiveSession.Should().BeFalse();

        await using var verifyDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync();
        var assistAudits = await verifyDb.SetupAuditEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantAId && (a.Action == AdminAssistAuditActions.Started || a.Action == AdminAssistAuditActions.Ended))
            .ToListAsync();
        assistAudits.Should().HaveCount(2);
        assistAudits.Should().OnlyContain(a => a.IsAdminAssist && a.ActorUserId == _adminUserId && a.ActorRole == AppRoles.Administrator);
    }

    [Fact]
    public void NotificationTemplateRenderer_RendersSetupDoneForYouRequested_WithHtmlEncoding()
    {
        var renderer = new NotificationTemplateRenderer();
        var rendered = renderer.Render(
            NotificationTemplates.SetupDoneForYouRequested,
            "Grandview <script>alert(1)</script>\r\nManor",
            new Dictionary<string, string>
            {
                ["VenueName"] = "Grandview <script>alert(1)</script>",
                ["ScopeSummary"] = "SpecificSteps (packages, photos-hero)",
                ["ContactSummary"] = "Call: 512-555-0199",
                ["Notes"] = "Need help with <b>photos</b>",
                ["QueueUrl"] = "/superadmin/done-for-you"
            });

        rendered.Subject.Should().NotContain("\r").And.NotContain("\n");
        rendered.HtmlBody.Should().NotContain("<script>");
        rendered.HtmlBody.Should().Contain("&lt;script&gt;");
        rendered.HtmlBody.Should().Contain("/superadmin/done-for-you");
        rendered.PlainTextBody.Should().Contain("512-555-0199");
    }

    [Fact]
    public void VenueAdminSetupDoneForYou_RendersNoPriceWhenUnconfigured_EnforcesOwnerOnly_AndShowsAuditLog()
    {
        var ownerOverview = new SetupDoneForYouOverviewDto(
            TenantId: _tenantAId,
            VenueName: "Grandview Manor",
            VenueSlug: "grandview-manor",
            DoneForYouEnabled: true,
            DisplayPriceCents: null,
            HasActiveDoneForYou: false,
            IsOwner: true,
            CanEdit: true,
            CanSubmitRequest: true,
            CannotSubmitReason: null,
            ActiveRequest: null,
            RequestHistory: [],
            AvailableSteps:
            [
                new SetupDoneForYouStepOptionDto(SetupStepKeys.Packages, "Packages & Pricing", SetupStepClassifications.Required),
                new SetupDoneForYouStepOptionDto(SetupStepKeys.PhotosHero, "Hero Photo", SetupStepClassifications.Required)
            ],
            RecentAuditEntries:
            [
                new SetupAuditEntryDto(
                    Guid.NewGuid(),
                    _adminUserId,
                    AppRoles.Administrator,
                    IsAdminAssist: true,
                    Action: AdminAssistAuditActions.Started,
                    TargetType: "AdminAssistSession",
                    TargetKey: "abc123",
                    Summary: "David Platform Admin started Audited Admin Assist Mode.",
                    CreatedAtUtc: FixedUtcNow)
            ]);

        using var ownerCtx = new TestContext();
        var ownerServiceMock = Substitute.For<ISetupDoneForYouService>();
        ownerServiceMock.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(ownerOverview));
        ownerCtx.Services.AddSingleton(ownerServiceMock);

        var ownerCut = ownerCtx.RenderComponent<VenueAdminSetupDoneForYou>();
        ownerCut.Find("[data-testid='dfy-never-locked-notice']").TextContent.Should().Contain("never locked out");
        ownerCut.FindAll("[data-testid='dfy-price-banner']").Should().BeEmpty();
        ownerCut.Find("[data-testid='dfy-submit-btn']").HasAttribute("disabled").Should().BeFalse();
        ownerCut.Find("[data-testid='dfy-audit-list']").TextContent.Should().Contain("Admin Assist");

        var managerOverview = ownerOverview with
        {
            IsOwner = false,
            CanSubmitRequest = false,
            CannotSubmitReason = "Only a Venue Owner can submit a Done-For-You request."
        };
        using var managerCtx = new TestContext();
        var managerServiceMock = Substitute.For<ISetupDoneForYouService>();
        managerServiceMock.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(managerOverview));
        managerCtx.Services.AddSingleton(managerServiceMock);

        var managerCut = managerCtx.RenderComponent<VenueAdminSetupDoneForYou>();
        managerCut.Find("[data-testid='dfy-owner-only-notice']").TextContent.Should().Contain("Venue Owner");
        managerCut.FindAll("[data-testid='dfy-submit-btn']").Should().BeEmpty();
    }

    [Fact]
    public void SuperAdminDoneForYouQueue_AndVenueAdminNavAssistBanner_RenderAndInvokeActions()
    {
        var requestId = Guid.NewGuid();
        var sessionId = Guid.NewGuid().ToString("N");
        var queueItem = new PlatformDoneForYouQueueItemDto(
            Id: requestId,
            TenantId: _tenantAId,
            VenueName: "Grandview Manor",
            VenueSlug: "grandview-manor",
            SetupState: SetupProgressStates.InSetup,
            Scope: DoneForYouScopes.WholeSetup,
            StepKeys: [],
            ContactPreference: SupportTouchChannels.Call,
            ContactValue: "512-555-0199",
            Status: DoneForYouStatuses.Requested,
            IsActive: true,
            QuoteAmountCents: null,
            QuoteNote: null,
            PlatformNotes: "Owner wants full setup",
            RequestedAtUtc: FixedUtcNow,
            UpdatedAtUtc: FixedUtcNow,
            AdminSetupUrl: "/admin/setup?venue=grandview-manor",
            HasActiveAssistSession: false);

        using var queueCtx = new TestContext();
        var platformDfyMock = Substitute.For<IPlatformDoneForYouService>();
        platformDfyMock.GetQueueAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(new PlatformDoneForYouQueueResponse(
                DoneForYouEnabled: true,
                DisplayPriceCents: null,
                ActiveCount: 1,
                QuotedCount: 0,
                InProgressCount: 0,
                CompletedCount: 0,
                ActiveRequests: [queueItem],
                ClosedRequests: [],
                ActiveAssistSessions: [])));
        platformDfyMock.UpdateRequestAsync(requestId, Arg.Any<UpdateDoneForYouRequest>(), Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(queueItem with { Status = DoneForYouStatuses.Quoted }));

        var assistMock = Substitute.For<IAdminAssistService>();
        assistMock.StartAssistSessionAsync(_tenantAId, Arg.Any<StartAdminAssistRequest>(), Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(new AdminAssistSessionDto(
                sessionId,
                _tenantAId,
                "Grandview Manor",
                "grandview-manor",
                _adminUserId,
                "David Platform Admin",
                "david@zerocoolvenue.com",
                "DFY assist",
                requestId,
                FixedUtcNow,
                "/admin/setup?venue=grandview-manor")));

        queueCtx.Services.AddSingleton(platformDfyMock);
        queueCtx.Services.AddSingleton(assistMock);

        var queueCut = queueCtx.RenderComponent<SuperAdminDoneForYouQueue>();
        queueCut.Find("[data-testid='sadfy-active-count']").TextContent.Should().Contain("1");
        queueCut.Find($"[data-testid='sadfy-save-{requestId}']").Click();
        platformDfyMock.Received(1).UpdateRequestAsync(requestId, Arg.Any<UpdateDoneForYouRequest>(), Arg.Any<CancellationToken>());

        queueCut.Find($"[data-testid='sadfy-assist-start-{requestId}']").Click();
        assistMock.Received(1).StartAssistSessionAsync(_tenantAId, Arg.Any<StartAdminAssistRequest>(), Arg.Any<CancellationToken>());

        // VenueAdminNav with active Admin Assist Mode banner
        using var navCtx = new TestContext();
        var navAssistMock = Substitute.For<IAdminAssistService>();
        navAssistMock.GetCurrentVenueAssistStatusAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(new AdminAssistBannerStateDto(
                IsPlatformAdministrator: true,
                HasActiveSession: true,
                ActiveSession: new AdminAssistSessionDto(
                    sessionId,
                    _tenantAId,
                    "Grandview Manor",
                    "grandview-manor",
                    _adminUserId,
                    "David Platform Admin",
                    "david@zerocoolvenue.com",
                    "Helping with packages",
                    requestId,
                    FixedUtcNow,
                    "/admin/setup?venue=grandview-manor"),
                CurrentTenantId: _tenantAId,
                CurrentVenueName: "Grandview Manor",
                CurrentVenueSlug: "grandview-manor")));
        navAssistMock.EndAssistSessionAsync(_tenantAId, Arg.Any<EndAdminAssistRequest?>(), Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(true));
        navCtx.Services.AddSingleton(navAssistMock);

        var navCut = navCtx.RenderComponent<VenueAdminNav>();
        navCut.Find("[data-testid='admin-assist-banner']").TextContent.Should().Contain("David Platform Admin");
        navCut.Find("[data-testid='admin-assist-banner']").TextContent.Should().Contain("Grandview Manor");
        navCut.Find("[data-testid='admin-assist-exit-btn']").Click();
        navAssistMock.Received(1).EndAssistSessionAsync(_tenantAId, Arg.Any<EndAdminAssistRequest?>(), Arg.Any<CancellationToken>());

        // VenueAdminNav without IAdminAssistService registered still renders cleanly
        using var bareNavCtx = new TestContext();
        var bareCut = bareNavCtx.RenderComponent<VenueAdminNav>();
        bareCut.FindAll("[data-testid='admin-assist-banner']").Should().BeEmpty();
    }

    private SetupDoneForYouService CreateVenueDoneForYouService(
        Guid tenantId,
        ICurrentUserService currentUser,
        IVenueMembershipService membershipService,
        INotificationService notificationService,
        SelfServeSetupPolicyOptions? policy = null) =>
        new(
            CreateDbContextFactory(tenantId),
            CreateTenantContext(tenantId),
            currentUser,
            membershipService,
            notificationService,
            Options.Create(policy ?? new SelfServeSetupPolicyOptions()),
            Options.Create(new NotificationOptions { DefaultFromEmail = "platform@zerocoolvenue.com" }),
            new FixedTimeProvider(FixedUtcNow),
            NullLogger<SetupDoneForYouService>.Instance);

    private PlatformDoneForYouService CreatePlatformDoneForYouService(
        ICurrentUserService currentUser,
        SelfServeSetupPolicyOptions? policy = null) =>
        new(
            CreateDbContextFactory(tenantId: null),
            currentUser,
            Options.Create(policy ?? new SelfServeSetupPolicyOptions()),
            new FixedTimeProvider(FixedUtcNow),
            NullLogger<PlatformDoneForYouService>.Instance);

    private AdminAssistService CreateAdminAssistService(
        Guid? tenantId,
        ICurrentUserService currentUser) =>
        new(
            CreateDbContextFactory(tenantId),
            tenantId.HasValue ? CreateTenantContext(tenantId.Value) : new TenantContext(),
            currentUser,
            new FixedTimeProvider(FixedUtcNow),
            NullLogger<AdminAssistService>.Instance);

    private SetupChecklistService CreateChecklistService(
        Guid tenantId,
        ICurrentUserService currentUser,
        IVenueMembershipService membershipService) =>
        new(
            CreateDbContextFactory(tenantId),
            CreateTenantContext(tenantId),
            currentUser,
            membershipService,
            Options.Create(new SelfServeSetupPolicyOptions()),
            new FixedTimeProvider(FixedUtcNow));

    private TenantScopedDbContextFactory CreateDbContextFactory(Guid? tenantId)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(tenantId.HasValue);
        tenantContext.IsPlatformRoot.Returns(!tenantId.HasValue);
        tenantContext.TenantId.Returns(tenantId);
        return new TenantScopedDbContextFactory(_dbOptions, tenantContext);
    }

    private static ITenantContext CreateTenantContext(Guid tenantId)
    {
        var ctx = Substitute.For<ITenantContext>();
        ctx.IsResolved.Returns(true);
        ctx.IsPlatformRoot.Returns(false);
        ctx.TenantId.Returns(tenantId);
        ctx.Slug.Returns("grandview-manor");
        ctx.Name.Returns("Grandview Manor");
        return ctx;
    }

    private ICurrentUserService CreateOwnerUser()
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(_ownerUserId);
        user.TenantId.Returns(_tenantAId);
        user.Email.Returns("owner@grandview.com");
        user.FullName.Returns("Alex Owner");
        user.IsAdministrator.Returns(false);
        user.IsInRole(AppRoles.VenueAdmin).Returns(true);
        return user;
    }

    private ICurrentUserService CreateManagerUser()
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(_managerUserId);
        user.TenantId.Returns(_tenantAId);
        user.Email.Returns("manager@grandview.com");
        user.FullName.Returns("Morgan Manager");
        user.IsAdministrator.Returns(false);
        user.IsInRole(AppRoles.VenueAdmin).Returns(true);
        return user;
    }

    private ICurrentUserService CreateAdminUser()
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(_adminUserId);
        user.TenantId.Returns((Guid?)null);
        user.Email.Returns("david@zerocoolvenue.com");
        user.FullName.Returns("David Platform Admin");
        user.IsAdministrator.Returns(true);
        user.IsInRole(AppRoles.Administrator).Returns(true);
        return user;
    }

    private static IVenueMembershipService CreateMembershipMock(Guid userId, Guid tenantId, string role)
    {
        var mock = Substitute.For<IVenueMembershipService>();
        mock.GetMembershipAsync(userId, tenantId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(
                Guid.NewGuid(),
                userId,
                "user@grandview.com",
                "Venue User",
                tenantId,
                "Grandview Manor",
                "grandview-manor",
                role,
                string.Equals(role, VenueMembershipRoles.Owner, StringComparison.Ordinal),
                true,
                FixedUtcNow,
                FixedUtcNow));
        return mock;
    }

    private sealed class TenantScopedDbContextFactory(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenantContext) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
