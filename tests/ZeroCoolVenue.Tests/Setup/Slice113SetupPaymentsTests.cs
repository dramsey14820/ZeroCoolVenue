using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Mobile;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice113SetupPaymentsServiceTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 28, 22, 0, 0, TimeSpan.Zero);
    private const string TestConnectWebhookSecret = "whsec_connect_slice113_test";

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _ownerUserId;
    private Guid _managerUserId;
    private Guid _readOnlyUserId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice113_svc_{Guid.NewGuid():N}";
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
        _readOnlyUserId = Guid.NewGuid();

        db.Tenants.AddRange(
            new Tenant
            {
                Id = _tenantAId,
                Name = "Willow Creek Barn",
                Slug = "willow-creek-barn",
                ContactEmail = "owner@willowcreek.com",
                AddressLine = "100 Creek Rd",
                CityStateZip = "Austin, TX 78701",
                TimeZoneId = "America/Chicago",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = """{"PrimaryColor":"#093d2f"}""",
                BookingRulesJson = "{}",
                PaymentRulesJson = "{}",
                ProviderConfigJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-2)
            },
            new Tenant
            {
                Id = _tenantBId,
                Name = "Maplewood Hall",
                Slug = "maplewood-hall",
                ContactEmail = "owner@maplewood.com",
                AddressLine = "200 Maple Ave",
                CityStateZip = "Dallas, TX 75201",
                TimeZoneId = "America/Chicago",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                BookingRulesJson = "{}",
                PaymentRulesJson = "{}",
                ProviderConfigJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-2)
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

    private TenantScopedDbContextFactory CreateDbContextFactory(Guid? tenantId)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(tenantId.HasValue);
        tenantContext.IsPlatformRoot.Returns(!tenantId.HasValue);
        tenantContext.TenantId.Returns(tenantId);
        return new TenantScopedDbContextFactory(_dbOptions, tenantContext);
    }

    private (SetupPaymentsService PaymentsService, SetupChecklistService ChecklistService, IStripeConnectClient ConnectClient) CreateServices(
        Guid? tenantId,
        Guid userId,
        string role,
        IStripeConnectClient? connectClient = null,
        bool isAdministrator = false,
        bool staffCanCommitOwnerActions = false,
        DateTimeOffset? nowOverride = null)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(tenantId.HasValue);
        tenantContext.IsPlatformRoot.Returns(!tenantId.HasValue);
        tenantContext.TenantId.Returns(tenantId);

        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns(userId);
        currentUser.IsAdministrator.Returns(isAdministrator);

        var membershipService = Substitute.For<IVenueMembershipService>();
        if (tenantId.HasValue)
        {
            membershipService.GetMembershipAsync(userId, tenantId.Value, Arg.Any<CancellationToken>())
                .Returns(new VenueMembershipDto(
                    Guid.NewGuid(),
                    userId,
                    "member@willowcreek.com",
                    "Venue Team Member",
                    tenantId.Value,
                    "Willow Creek Barn",
                    "willow-creek-barn",
                    role,
                    VenueMembershipRoles.IsOwner(role),
                    true,
                    FixedUtcNow.AddDays(-1),
                    FixedUtcNow.AddDays(-1)));
            membershipService.HasAccessAsync(userId, tenantId.Value, VenueMembershipRoles.ReadOnly, Arg.Any<CancellationToken>())
                .Returns(true);
        }

        if (connectClient is null)
        {
            connectClient = Substitute.For<IStripeConnectClient>();
            connectClient.IsStubMode.Returns(false);
            connectClient.IsLiveKeyMode.Returns(false);
        }

        var paymentOptions = Options.Create(new PaymentOptions
        {
            PlatformStripeConnectWebhookSecret = TestConnectWebhookSecret,
            PlatformStripeWebhookSecret = TestConnectWebhookSecret,
            StubWebhookSecret = TestConnectWebhookSecret
        });

        var tenancyOptions = Options.Create(new TenancyOptions
        {
            PlatformBaseDomain = "zerocoolvenue.com"
        });

        var policyOptions = Options.Create(new SelfServeSetupPolicyOptions
        {
            StaffCanCommitOwnerActions = staffCanCommitOwnerActions
        });

        var timeProvider = new FixedTimeProvider(nowOverride ?? FixedUtcNow);
        var dbFactory = new TenantScopedDbContextFactory(_dbOptions, tenantContext);

        var paymentsService = new SetupPaymentsService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            connectClient,
            new DefaultSetupExternalNavigationPolicy(),
            paymentOptions,
            tenancyOptions,
            policyOptions,
            timeProvider,
            NullLogger<SetupPaymentsService>.Instance);

        var checklistService = new SetupChecklistService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            policyOptions,
            timeProvider);

        return (paymentsService, checklistService, connectClient);
    }

    [Fact]
    public async Task StartConnectAndSyncCallback_AsOwner_CreatesStandardAccountRecordsReadinessAndCompletesPaymentsStep()
    {
        // Arrange
        var connectClient = Substitute.For<IStripeConnectClient>();
        connectClient.IsStubMode.Returns(false);
        connectClient.IsLiveKeyMode.Returns(false);
        connectClient.CreateStandardAccountAsync("Willow Creek Barn", "owner@willowcreek.com", _tenantAId, Arg.Any<CancellationToken>())
            .Returns(new StripeConnectAccountStatus("acct_std_willow_1", false, false, false, false, ["external_account"]));
        connectClient.CreateAccountLinkAsync(
                "acct_std_willow_1",
                Arg.Is<string>(u => u.Contains("/admin/setup/payments/callback", StringComparison.Ordinal)),
                Arg.Is<string>(u => u.Contains("/admin/setup/payments", StringComparison.Ordinal)),
                Arg.Any<CancellationToken>())
            .Returns(new StripeConnectAccountLinkResult(
                "acct_std_willow_1",
                "https://connect.stripe.com/setup/s/acct_std_willow_1",
                FixedUtcNow.AddMinutes(15),
                IsLiveMode: false,
                IsStubMode: false));
        connectClient.GetAccountStatusAsync("acct_std_willow_1", Arg.Any<CancellationToken>())
            .Returns(new StripeConnectAccountStatus("acct_std_willow_1", true, true, true, false, []));

        var (paymentsService, checklistService, _) = CreateServices(_tenantAId, _ownerUserId, VenueMembershipRoles.Owner, connectClient);

        // Act — pass an untrusted external ReturnBaseUrl to confirm open-redirect protection
        var startResult = await paymentsService.StartOrContinueConnectAsync(
            new StartStripeConnectRequest("https://evil.example.com"),
            CancellationToken.None);

        var syncResult = await paymentsService.SyncStatusAsync(fromCallback: true, CancellationToken.None);
        var checklistResult = await checklistService.GetChecklistAsync(CancellationToken.None);

        // Assert — return URL must fall back to canonical venue host, never evil.example.com
        await connectClient.Received(1).CreateAccountLinkAsync(
            "acct_std_willow_1",
            Arg.Is<string>(u => u.StartsWith("https://willow-creek-barn.zerocoolvenue.com/admin/setup/payments/callback", StringComparison.Ordinal)),
            Arg.Is<string>(u => u.StartsWith("https://willow-creek-barn.zerocoolvenue.com/admin/setup/payments", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());

        startResult.Succeeded.Should().BeTrue();
        startResult.Value.Should().NotBeNull();
        startResult.Value!.StripeAccountId.Should().Be("acct_std_willow_1");
        startResult.Value.OnboardingUrl.Should().StartWith("https://connect.stripe.com/");
        startResult.Value.State.Should().Be(StripeConnectionStates.Incomplete);

        syncResult.Succeeded.Should().BeTrue();
        syncResult.Value!.State.Should().Be(StripeConnectionStates.Connected);
        syncResult.Value.ChargesEnabled.Should().BeTrue();
        syncResult.Value.PayoutsEnabled.Should().BeTrue();
        syncResult.Value.DetailsSubmitted.Should().BeTrue();
        syncResult.Value.RequirementsDue.Should().BeEmpty();
        syncResult.Value.IsLiveMode.Should().BeFalse();
        syncResult.Value.EnvironmentModeLabel.Should().Contain("Test");
        syncResult.Value.BlocksGoLive.Should().BeFalse();

        checklistResult.Succeeded.Should().BeTrue();
        var paymentsStep = checklistResult.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Payments);
        paymentsStep.Status.Should().Be(SetupStepStatuses.Complete);
        paymentsStep.RouteHref.Should().Be("/admin/setup/payments");

        await using var verifyDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync();
        var tenant = await verifyDb.Tenants.AsNoTracking().SingleAsync(t => t.Id == _tenantAId);
        using var doc = JsonDocument.Parse(tenant.ProviderConfigJson);
        doc.RootElement.GetProperty("Payments").GetProperty("Provider").GetString().Should().Be(PaymentProviders.StripeConnect);
        doc.RootElement.GetProperty("Payments").GetProperty("ConnectedAccountId").GetString().Should().Be("acct_std_willow_1");

        var auditActions = await verifyDb.SetupAuditEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantAId)
            .Select(a => a.Action)
            .ToListAsync();
        auditActions.Should().Contain("StripeConnectStarted");
        auditActions.Should().Contain("StripeConnectSynced");
    }

    [Fact]
    public async Task NonOwnerStaff_CanViewStatusReadOnly_ButReceives403OnConnectRefreshAndDisconnect()
    {
        // Arrange
        var (managerService, _, connectClient) = CreateServices(_tenantAId, _managerUserId, VenueMembershipRoles.Manager);
        var (readOnlyService, _, _) = CreateServices(_tenantAId, _readOnlyUserId, VenueMembershipRoles.ReadOnly);

        // Act
        var managerStatus = await managerService.GetStatusAsync(CancellationToken.None);
        var readOnlyStatus = await readOnlyService.GetStatusAsync(CancellationToken.None);
        var connectAttempt = await managerService.StartOrContinueConnectAsync(null, CancellationToken.None);
        var refreshAttempt = await managerService.SyncStatusAsync(false, CancellationToken.None);
        var disconnectAttempt = await managerService.DisconnectAsync(new DisconnectStripeRequest("test"), CancellationToken.None);

        // Assert
        managerStatus.Succeeded.Should().BeTrue();
        managerStatus.Value!.CanManageConnection.Should().BeFalse();
        managerStatus.Value.MoneyFlowDisclosure.Should().Contain("100%");
        managerStatus.Value.EnvironmentModeLabel.Should().NotBeNullOrWhiteSpace();

        readOnlyStatus.Succeeded.Should().BeTrue();
        readOnlyStatus.Value!.CanManageConnection.Should().BeFalse();

        connectAttempt.Succeeded.Should().BeFalse();
        connectAttempt.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        refreshAttempt.Succeeded.Should().BeFalse();
        refreshAttempt.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        disconnectAttempt.Succeeded.Should().BeFalse();
        disconnectAttempt.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        await connectClient.DidNotReceive().CreateStandardAccountAsync(
            Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Disconnect_AsOwner_MarksDisconnectedClearsProviderAuditsAndReBlocksGoLive()
    {
        // Arrange
        var connectClient = Substitute.For<IStripeConnectClient>();
        connectClient.GetAccountStatusAsync("acct_live_willow", Arg.Any<CancellationToken>())
            .Returns(new StripeConnectAccountStatus("acct_live_willow", true, true, true, true, []));

        await using (var seedDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync())
        {
            seedDb.VenueStripeConnections.Add(new VenueStripeConnection
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantAId,
                StripeAccountId = "acct_live_willow",
                State = StripeConnectionStates.Connected,
                ChargesEnabled = true,
                PayoutsEnabled = true,
                DetailsSubmitted = true,
                RequirementsDueJson = "[]",
                IsLiveMode = true,
                ConnectedByUserId = _ownerUserId,
                ConnectedAtUtc = FixedUtcNow.AddHours(-2),
                LastRefreshedAtUtc = FixedUtcNow.AddHours(-1),
                UpdatedAtUtc = FixedUtcNow.AddHours(-1)
            });

            seedDb.GalleryMedia.Add(new GalleryMedia
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantAId,
                Title = "Main Hero",
                Category = "Exterior",
                StorageProvider = "LocalDisk",
                StorageKey = "willow/hero.jpg",
                PublicUrl = "/media/willow/hero.jpg",
                AltText = "Willow Creek Barn",
                MediaSlot = SetupMediaSlots.Hero,
                UsageScope = "Hero",
                IsPublished = true,
                IsSample = false,
                CreatedAtUtc = FixedUtcNow.AddHours(-2)
            });

            seedDb.EventPackages.Add(new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantAId,
                Slug = "saturday-wedding-package",
                Name = "Saturday Wedding Package",
                GuestTierLabel = "Up to 200 Guests",
                PriceDisplay = "$4,500",
                PriceCents = 450000,
                IsActive = true,
                IsSample = false,
                IsDraft = false,
                SortOrder = 1
            });

            var tenant = await seedDb.Tenants.SingleAsync(t => t.Id == _tenantAId);
            tenant.ProviderConfigJson = """{"Payments":{"Provider":"StripeConnect","ConnectedAccountId":"acct_live_willow"}}""";
            await seedDb.SaveChangesAsync();
        }

        var (paymentsService, checklistService, _) = CreateServices(_tenantAId, _ownerUserId, VenueMembershipRoles.Owner, connectClient);

        var beforeChecklist = await checklistService.GetChecklistAsync(CancellationToken.None);
        beforeChecklist.Value!.CanRequestGoLive.Should().BeTrue();

        // Act
        var disconnectResult = await paymentsService.DisconnectAsync(
            new DisconnectStripeRequest("Switching business Stripe account"),
            CancellationToken.None);
        var afterChecklist = await checklistService.GetChecklistAsync(CancellationToken.None);

        // Assert
        disconnectResult.Succeeded.Should().BeTrue();
        disconnectResult.Value!.State.Should().Be(StripeConnectionStates.Disconnected);
        disconnectResult.Value.ChargesEnabled.Should().BeFalse();
        disconnectResult.Value.PayoutsEnabled.Should().BeFalse();
        disconnectResult.Value.BlocksGoLive.Should().BeTrue();

        await connectClient.Received(1).DeauthorizeOrDisconnectAsync("acct_live_willow", Arg.Any<CancellationToken>());

        afterChecklist.Succeeded.Should().BeTrue();
        afterChecklist.Value!.CanRequestGoLive.Should().BeFalse();
        afterChecklist.Value.Steps.Single(s => s.StepKey == SetupStepKeys.Payments)
            .Status.Should().Be(SetupStepStatuses.NotStarted);

        await using var verifyDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync();
        var updatedTenant = await verifyDb.Tenants.AsNoTracking().SingleAsync(t => t.Id == _tenantAId);
        using var doc = JsonDocument.Parse(updatedTenant.ProviderConfigJson);
        doc.RootElement.GetProperty("Payments").GetProperty("Provider").GetString().Should().Be(PaymentProviders.Stub);
        doc.RootElement.GetProperty("Payments").GetProperty("ConnectedAccountId").ValueKind.Should().Be(JsonValueKind.Null);

        var audit = await verifyDb.SetupAuditEntries.IgnoreQueryFilters()
            .SingleAsync(a => a.TenantId == _tenantAId && a.Action == "StripeDisconnected");
        audit.ActorUserId.Should().Be(_ownerUserId);
        audit.Summary.Should().Contain("Switching business Stripe account");
    }

    [Fact]
    public async Task ConnectWebhook_VerifiesSignatureAndStrictlyScopesUpdatesToMatchingVenueAccount()
    {
        // Arrange
        await using (var seedDb = await CreateDbContextFactory(null).CreateDbContextAsync())
        {
            seedDb.VenueStripeConnections.AddRange(
                new VenueStripeConnection
                {
                    Id = Guid.NewGuid(),
                    TenantId = _tenantAId,
                    StripeAccountId = "acct_venue_a",
                    State = StripeConnectionStates.Connected,
                    ChargesEnabled = true,
                    PayoutsEnabled = true,
                    DetailsSubmitted = true,
                    RequirementsDueJson = "[]",
                    IsLiveMode = true,
                    ConnectedAtUtc = FixedUtcNow.AddDays(-1),
                    UpdatedAtUtc = FixedUtcNow.AddDays(-1)
                },
                new VenueStripeConnection
                {
                    Id = Guid.NewGuid(),
                    TenantId = _tenantBId,
                    StripeAccountId = "acct_venue_b",
                    State = StripeConnectionStates.Connected,
                    ChargesEnabled = true,
                    PayoutsEnabled = true,
                    DetailsSubmitted = true,
                    RequirementsDueJson = "[]",
                    IsLiveMode = true,
                    ConnectedAtUtc = FixedUtcNow.AddDays(-1),
                    UpdatedAtUtc = FixedUtcNow.AddDays(-1)
                });
            await seedDb.SaveChangesAsync();
        }

        var (platformWebhookService, _, _) = CreateServices(tenantId: null, _ownerUserId, VenueMembershipRoles.Owner);

        var validPayload = """
            {
              "id": "evt_acct_upd_1",
              "type": "account.updated",
              "account": "acct_venue_a",
              "livemode": true,
              "data": {
                "object": {
                  "id": "acct_venue_a",
                  "charges_enabled": false,
                  "payouts_enabled": false,
                  "details_submitted": true,
                  "requirements": {
                    "currently_due": ["company.verification.document", "external_account"]
                  }
                }
              }
            }
            """;
        var validSig = StripeSignatureVerifier.ComputeHeader(validPayload, TestConnectWebhookSecret, FixedUtcNow);

        var forgedMismatchPayload = """
            {
              "id": "evt_forged_1",
              "type": "account.updated",
              "account": "acct_venue_a",
              "livemode": true,
              "data": {
                "object": {
                  "id": "acct_venue_b",
                  "charges_enabled": false,
                  "payouts_enabled": false,
                  "details_submitted": false,
                  "requirements": { "currently_due": ["external_account"] }
                }
              }
            }
            """;
        var forgedSig = StripeSignatureVerifier.ComputeHeader(forgedMismatchPayload, TestConnectWebhookSecret, FixedUtcNow);

        var unknownPayload = """
            {
              "id": "evt_unknown_1",
              "type": "account.updated",
              "account": "acct_does_not_exist",
              "livemode": false,
              "data": {
                "object": {
                  "id": "acct_does_not_exist",
                  "charges_enabled": true,
                  "payouts_enabled": true,
                  "details_submitted": true,
                  "requirements": { "currently_due": [] }
                }
              }
            }
            """;
        var unknownSig = StripeSignatureVerifier.ComputeHeader(unknownPayload, TestConnectWebhookSecret, FixedUtcNow);

        // Act
        var validResult = await platformWebhookService.ProcessConnectWebhookAsync(validPayload, validSig, CancellationToken.None);
        var badSigResult = await platformWebhookService.ProcessConnectWebhookAsync(validPayload, "t=123,v1=deadbeef", CancellationToken.None);
        var mismatchResult = await platformWebhookService.ProcessConnectWebhookAsync(forgedMismatchPayload, forgedSig, CancellationToken.None);
        var unknownResult = await platformWebhookService.ProcessConnectWebhookAsync(unknownPayload, unknownSig, CancellationToken.None);

        // Assert
        validResult.Succeeded.Should().BeTrue();
        validResult.Value!.Processed.Should().BeTrue();
        validResult.Value.TenantId.Should().Be(_tenantAId);
        validResult.Value.NewState.Should().Be(StripeConnectionStates.ActionNeeded);
        validResult.Value.ChargesEnabled.Should().BeFalse();

        badSigResult.Succeeded.Should().BeFalse();
        badSigResult.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        mismatchResult.Succeeded.Should().BeFalse();
        mismatchResult.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        unknownResult.Succeeded.Should().BeFalse();
        unknownResult.StatusCode.Should().Be(StatusCodes.Status404NotFound);

        await using var verifyDb = await CreateDbContextFactory(null).CreateDbContextAsync();
        var connA = await verifyDb.VenueStripeConnections.IgnoreQueryFilters().SingleAsync(c => c.TenantId == _tenantAId);
        var connB = await verifyDb.VenueStripeConnections.IgnoreQueryFilters().SingleAsync(c => c.TenantId == _tenantBId);

        connA.State.Should().Be(StripeConnectionStates.ActionNeeded);
        connA.ChargesEnabled.Should().BeFalse();
        connA.RequirementsDueJson.Should().Contain("company.verification.document");

        connB.State.Should().Be(StripeConnectionStates.Connected);
        connB.ChargesEnabled.Should().BeTrue();
    }

    [Fact]
    public void AndroidWebViewPolicy_OpensStripeConnectExternallyAndAllowsCallbackReturnInWebView()
    {
        // Arrange
        var policy = new DefaultSetupExternalNavigationPolicy();
        var customVenueBase = VenueWebViewPolicy.ResolveBaseUri("https://willowcreekbarn.com");
        var stripeConnectUri = new Uri("https://connect.stripe.com/setup/s/acct_123456");
        var customCallbackUri = new Uri("https://willowcreekbarn.com/admin/setup/payments/callback?venue=willow-creek-barn");
        var platformCallbackUri = new Uri("https://willow-creek-barn.zerocoolvenue.com/admin/setup/payments/callback");

        // Act & Assert
        policy.EvaluateExternalSetupUri(stripeConnectUri, customVenueBase)
            .Should().Be(WebViewNavigationDecision.OpenExternally);

        policy.EvaluateExternalSetupUri(customCallbackUri, customVenueBase)
            .Should().Be(WebViewNavigationDecision.AllowInWebView);
        policy.IsStripeConnectCallbackUri(customCallbackUri, customVenueBase)
            .Should().BeTrue();

        policy.EvaluateExternalSetupUri(platformCallbackUri, customVenueBase)
            .Should().Be(WebViewNavigationDecision.AllowInWebView);
        policy.IsStripeConnectCallbackUri(platformCallbackUri, customVenueBase)
            .Should().BeTrue();

        policy.IsStripeConnectCallbackUri(stripeConnectUri, customVenueBase)
            .Should().BeFalse();

        policy.BuildReturnUrl(customVenueBase, SetupPaymentsCopy.CallbackPath, "willow-creek-barn")
            .Should().Be("https://willowcreekbarn.com/admin/setup/payments/callback?venue=willow-creek-barn");
    }

    private sealed class TenantScopedDbContextFactory : IDbContextFactory<AppDbContext>
    {
        private readonly DbContextOptions<AppDbContext> _options;
        private readonly ITenantContext _tenantContext;

        public TenantScopedDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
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

public sealed class Slice113SetupPaymentsUiTests : TestContext
{
    [Fact]
    public void VenueAdminSetupPayments_RendersTestModeClarityMerchantDisclosureAndOwnerOnlyControls()
    {
        // Arrange — Owner viewing Test Mode ActionNeeded state
        var ownerService = Substitute.For<ISetupPaymentsService>();

        var ownerDto = new SetupStripeStatusDto(
            TenantId: Guid.NewGuid(),
            VenueName: "Willow Creek Barn",
            VenueSlug: "willow-creek-barn",
            State: StripeConnectionStates.ActionNeeded,
            StripeAccountId: "acct_test_1234",
            ChargesEnabled: false,
            PayoutsEnabled: false,
            DetailsSubmitted: true,
            RequirementsDue: ["company.verification.document", "external_account"],
            IsLiveMode: false,
            IsStubMode: false,
            EnvironmentModeLabel: "Test Mode",
            EnvironmentWarning: SetupPaymentsCopy.TestModeWarning,
            MoneyFlowDisclosure: SetupPaymentsCopy.MoneyFlowDisclosure,
            CanManageConnection: true,
            IsOwner: true,
            CanEdit: true,
            BlocksGoLive: true,
            StatusGuidance: "Stripe needs additional verification details before accepting charges.",
            ConnectedAtUtc: null,
            DisconnectedAtUtc: null,
            LastRefreshedAtUtc: DateTimeOffset.UtcNow);

        ownerService.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(ownerDto));

        Services.AddSingleton(ownerService);

        // Act — Render as Owner
        var ownerCut = RenderComponent<VenueAdminSetupPayments>();

        // Assert — Owner sees Test Mode badge, warning, 100% merchant disclosure, requirements, and Connect/Disconnect buttons
        ownerCut.Find("[data-testid='stripe-env-badge']").TextContent.Should().Contain("Test Mode");
        ownerCut.Find("[data-testid='stripe-mode-warning']").TextContent.Should().Contain("No real customer cards");
        ownerCut.Find("[data-testid='stripe-money-flow-card']").TextContent.Should().Contain("100%");
        ownerCut.Find("[data-testid='stripe-requirements-list']").TextContent.Should().Contain("company.verification.document");
        ownerCut.FindAll("[data-testid='stripe-connect-btn']").Should().HaveCount(1);
        ownerCut.FindAll("[data-testid='stripe-disconnect-btn']").Should().HaveCount(1);

        // Arrange — Non-owner (Manager) viewing same venue
        using var nonOwnerCtx = new TestContext();
        var staffService = Substitute.For<ISetupPaymentsService>();
        staffService.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(ownerDto with { CanManageConnection = false, IsOwner = false }));
        nonOwnerCtx.Services.AddSingleton(staffService);

        // Act — Render as Non-Owner
        var staffCut = nonOwnerCtx.RenderComponent<VenueAdminSetupPayments>();

        // Assert — Non-owner sees owner-only notice and no connect/disconnect mutation buttons
        staffCut.FindAll("[data-testid='stripe-owner-only-notice']").Should().HaveCount(1);
        staffCut.FindAll("[data-testid='stripe-connect-btn']").Should().BeEmpty();
        staffCut.FindAll("[data-testid='stripe-disconnect-btn']").Should().BeEmpty();
    }
}
