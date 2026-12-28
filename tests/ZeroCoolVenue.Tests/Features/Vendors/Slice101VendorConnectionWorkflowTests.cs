using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed partial class Slice101VendorConnectionWorkflowTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VendorPass123!";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 10, 18, 0, 0, TimeSpan.Zero);
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private string _sqliteConnectionString = null!;
    private SqliteConnection _keepAliveConnection = null!;
    private MutableTimeProvider _timeProvider = null!;
    private CapturingNotificationProviderFactory _emailCapture = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice101_test_{Guid.NewGuid():N}";
        _sqliteConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _keepAliveConnection = new SqliteConnection(_sqliteConnectionString);
        await _keepAliveConnection.OpenAsync();

        _timeProvider = new MutableTimeProvider(FixedUtcNow);
        _emailCapture = new CapturingNotificationProviderFactory();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(_timeProvider);

                    services.RemoveAll<INotificationProviderFactory>();
                    services.AddSingleton<INotificationProviderFactory>(_emailCapture);

                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_sqliteConnectionString));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, _timeProvider, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);
        var oasisAdmin = await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _timeProvider,
            "owner@oasisgrandhall.com",
            TestPassword,
            "Oasis Owner",
            AppRoles.VenueAdmin,
            _oasisTenantId);

        db.UserVenueMemberships.Add(new UserVenueMembership
        {
            Id = Guid.NewGuid(),
            UserId = oasisAdmin.Id,
            TenantId = _oasisTenantId,
            Role = VenueMembershipRoles.Owner,
            IsPrimaryOwner = true,
            IsActive = true,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _keepAliveConnection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task VendorAppliesToVenue_OwnerApprovesViaSingleUseLink_ActivatesVenueVendorAndBlocksReplay()
    {
        // Arrange: self-register vendor on platform root
        using var vendorClient = CreateClient(PlatformHost);
        var profile = await RegisterVendorAsync(vendorClient, "Elotes Del Sol", "elena@elotesdelsol.example", VendorCategories.Catering);

        // Act 1: vendor applies to Oasis Grand Hall
        var applyResp = await vendorClient.PostAsJsonAsync(
            "/api/marketplace/connections/apply",
            new ApplyToVenuesRequest(
                VenueTenantIds: [_oasisTenantId],
                Message: "We would love to serve our gourmet elotes bar at Oasis weddings!",
                ProposedCategory: VendorCategories.Catering));

        applyResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var rawBody = await applyResp.Content.ReadAsStringAsync();
        rawBody.Should().NotContain("token=");

        var applied = System.Text.Json.JsonSerializer.Deserialize<ApplyToVenuesResponse>(rawBody, JsonOptions);
        applied.Should().NotBeNull();
        applied!.Created.Should().HaveCount(1);
        applied.Created[0].Request.Direction.Should().Be(VendorConnectionDirections.VendorToVenue);
        applied.Created[0].Request.Status.Should().Be(VendorConnectionStatuses.Pending);
        applied.Created[0].NotificationDispatched.Should().BeTrue();

        // Extract single-use token from the outbound email sent to the venue owner
        var sentEmail = _emailCapture.SentEmails
            .LastOrDefault(e => string.Equals(e.ToEmail, "owner@oasisgrandhall.com", StringComparison.OrdinalIgnoreCase));
        sentEmail.Should().NotBeNull();
        var rawToken = ExtractTokenFromEmailBody(sentEmail!.PlainTextBody, "/admin/vendors/connections/respond");

        // Assert 1: raw token is NOT persisted (only SHA-256 hash) and notification email was logged to venue owner
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await db.VendorConnectionRequests.SingleAsync(r => r.Id == applied.Created[0].Request.Id);
            stored.TokenHash.Should().NotBe(rawToken);
            stored.TokenHash.Length.Should().Be(64);

            var emailLog = await db.NotificationLogs
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.TenantId == _oasisTenantId
                                          && l.TemplateType == NotificationTemplates.VendorMarketplaceApplication
                                          && l.Recipient == "owner@oasisgrandhall.com");
            emailLog.Should().NotBeNull();
            emailLog!.Status.Should().Be("Sent");
        }

        // Security check: logged-in Vendor cannot redeem a VendorToVenue token -> 403 Forbidden
        var vendorSelfTokenAttempt = await vendorClient.PostAsJsonAsync(
            "/api/marketplace/connections/respond",
            new RespondToConnectionTokenRequest(rawToken, Approve: true));
        vendorSelfTokenAttempt.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Act 2: anonymous preview & approve using the single-use email token
        using var anonymousClient = CreateClient(OasisHost);
        var previewResp = await anonymousClient.GetAsync($"/api/marketplace/connections/preview?token={Uri.EscapeDataString(rawToken)}");
        previewResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var preview = await previewResp.Content.ReadFromJsonAsync<VendorConnectionTokenPreviewDto>();
        preview.Should().NotBeNull();
        preview!.VendorBusinessName.Should().Be("Elotes Del Sol");
        preview.VenueName.Should().Contain("Oasis");
        preview.Direction.Should().Be(VendorConnectionDirections.VendorToVenue);

        var approveResp = await anonymousClient.PostAsJsonAsync(
            "/api/marketplace/connections/respond",
            new RespondToConnectionTokenRequest(rawToken, Approve: true, Note: "Welcome to Oasis!"));
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = await approveResp.Content.ReadFromJsonAsync<RespondToConnectionResponse>();
        approved.Should().NotBeNull();
        approved!.Request.Status.Should().Be(VendorConnectionStatuses.Approved);
        approved.VenueVendorId.Should().NotBeNull();
        approved.VenueVendorApprovalStatus.Should().Be(VenueVendorApprovalStatuses.Approved);

        // Assert 2: VenueVendor row is Approved and storefront-visible
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var link = await db.VenueVendors
                .IgnoreQueryFilters()
                .SingleAsync(v => v.TenantId == _oasisTenantId && v.VendorAccountId == profile.VendorAccountId);
            link.ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.Approved);
            link.IsVisibleOnStorefront.Should().BeTrue();
            link.PrimaryCategory.Should().Be(VendorCategories.Catering);
        }

        // Act 3: replaying the same token returns 409 Conflict
        var replayResp = await anonymousClient.PostAsJsonAsync(
            "/api/marketplace/connections/respond",
            new RespondToConnectionTokenRequest(rawToken, Approve: true));
        replayResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task VenueAdminInvitesPreviouslyRemovedVendor_VendorAcceptsViaToken_ReactivatesVenueVendor()
    {
        // Arrange: register vendor, then seed a Removed VenueVendor row at Oasis
        using var vendorClient = CreateClient(PlatformHost);
        var profile = await RegisterVendorAsync(vendorClient, "Boba Royale", "mei@bobaroyale.example", VendorCategories.Bartending);

        Guid existingVenueVendorId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var removedLink = new VenueVendor
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                VendorAccountId = profile.VendorAccountId,
                PrimaryCategory = VendorCategories.Bartending,
                ApprovalStatus = VenueVendorApprovalStatuses.Removed,
                PhotoUrlsJson = "[]",
                ManagedByVenue = false,
                IsVisibleOnStorefront = false,
                SuspendedOrRemovedAtUtc = FixedUtcNow.AddDays(-5),
                CreatedAtUtc = FixedUtcNow.AddDays(-20),
                UpdatedAtUtc = FixedUtcNow.AddDays(-5)
            };
            db.VenueVendors.Add(removedLink);
            await db.SaveChangesAsync();
            existingVenueVendorId = removedLink.Id;
        }

        // Act 1: Oasis VenueAdmin invites the previously removed marketplace vendor
        using var adminClient = CreateClient(OasisHost);
        await LoginAsync(adminClient, "owner@oasisgrandhall.com", TestPassword);

        var inviteResp = await adminClient.PostAsJsonAsync(
            $"/api/admin/vendors/marketplace/{profile.VendorAccountId}/invite",
            new InviteMarketplaceVendorRequest(
                Message: "We would love to bring your boba bar back for spring events!",
                ProposedCategory: VendorCategories.Bartending));

        inviteResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var rawBody = await inviteResp.Content.ReadAsStringAsync();
        rawBody.Should().NotContain("token=");

        var invited = System.Text.Json.JsonSerializer.Deserialize<CreatedVendorConnectionDto>(rawBody, JsonOptions);
        invited.Should().NotBeNull();
        invited!.Request.Direction.Should().Be(VendorConnectionDirections.VenueToVendor);
        invited.NotificationDispatched.Should().BeTrue();

        var sentEmail = _emailCapture.SentEmails
            .LastOrDefault(e => string.Equals(e.ToEmail, "mei@bobaroyale.example", StringComparison.OrdinalIgnoreCase));
        sentEmail.Should().NotBeNull();
        var rawToken = ExtractTokenFromEmailBody(sentEmail!.PlainTextBody, "/vendor/connections/respond");

        // Security check: logged-in VenueAdmin cannot redeem their own VenueToVendor invite token -> 403 Forbidden
        var adminSelfTokenAttempt = await adminClient.PostAsJsonAsync(
            "/api/marketplace/connections/respond",
            new RespondToConnectionTokenRequest(rawToken, Approve: true));
        adminSelfTokenAttempt.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Verify VenueMarketplaceInvite email was logged to vendor
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var emailLog = await db.NotificationLogs
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(l => l.TenantId == _oasisTenantId
                                          && l.TemplateType == NotificationTemplates.VenueMarketplaceInvite
                                          && l.Recipient == "mei@bobaroyale.example");
            emailLog.Should().NotBeNull();
            emailLog!.Status.Should().Be("Sent");
        }

        // Act 2: Vendor accepts using the single-use email token on Platform Root
        using var tokenClient = CreateClient(PlatformHost);
        var acceptResp = await tokenClient.PostAsJsonAsync(
            "/api/marketplace/connections/respond",
            new RespondToConnectionTokenRequest(rawToken, Approve: true, Note: "Excited to return!"));
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var accepted = await acceptResp.Content.ReadFromJsonAsync<RespondToConnectionResponse>();
        accepted.Should().NotBeNull();
        accepted!.VenueVendorId.Should().Be(existingVenueVendorId);
        accepted.VenueVendorApprovalStatus.Should().Be(VenueVendorApprovalStatuses.Approved);

        // Assert: existing VenueVendor row reactivated (no duplicate row)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var links = await db.VenueVendors
                .IgnoreQueryFilters()
                .Where(v => v.TenantId == _oasisTenantId && v.VendorAccountId == profile.VendorAccountId)
                .ToListAsync();
            links.Should().HaveCount(1);
            links[0].Id.Should().Be(existingVenueVendorId);
            links[0].ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.Approved);
            links[0].IsVisibleOnStorefront.Should().BeTrue();
            links[0].SuspendedOrRemovedAtUtc.Should().BeNull();
        }

        // Act 3: replay blocked
        var replayResp = await tokenClient.PostAsJsonAsync(
            "/api/marketplace/connections/respond",
            new RespondToConnectionTokenRequest(rawToken, Approve: true));
        replayResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task VenueAdminDeclinesApplication_VendorRemainsListedInOpenMarketplace()
    {
        // Arrange
        using var vendorClient = CreateClient(PlatformHost);
        var profile = await RegisterVendorAsync(vendorClient, "Velvet Sound DJs", "dj@velvetsound.example", VendorCategories.Other);

        var applyResp = await vendorClient.PostAsJsonAsync(
            "/api/marketplace/connections/apply",
            new ApplyToVenuesRequest([_oasisTenantId], "Great wedding DJs."));
        applyResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var applied = await applyResp.Content.ReadFromJsonAsync<ApplyToVenuesResponse>();
        var requestId = applied!.Created[0].Request.Id;

        // Act: VenueAdmin declines via authenticated endpoint
        using var adminClient = CreateClient(OasisHost);
        await LoginAsync(adminClient, "owner@oasisgrandhall.com", TestPassword);

        var declineResp = await adminClient.PostAsJsonAsync(
            $"/api/admin/vendors/connections/{requestId}/respond",
            new RespondToConnectionRequest(Approve: false, Note: "Full DJ roster this season."));
        declineResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var declined = await declineResp.Content.ReadFromJsonAsync<RespondToConnectionResponse>();
        declined!.Request.Status.Should().Be(VendorConnectionStatuses.Declined);
        declined.VenueVendorId.Should().BeNull();

        // Assert: no VenueVendor created, and vendor stays listed in marketplace directory
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasLink = await db.VenueVendors
                .IgnoreQueryFilters()
                .AnyAsync(v => v.TenantId == _oasisTenantId && v.VendorAccountId == profile.VendorAccountId);
            hasLink.Should().BeFalse();
        }

        var dirResp = await adminClient.GetAsync("/api/marketplace/vendors");
        dirResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var directory = await dirResp.Content.ReadFromJsonAsync<List<MarketplaceVendorDirectoryItemDto>>();
        directory.Should().Contain(v => v.VendorAccountId == profile.VendorAccountId);
    }

    [Fact]
    public async Task DirectionAuthorizationAndExpiredTokens_AreStrictlyEnforced()
    {
        // Arrange: Vendor A applies (VendorToVenue), Vendor B gets invited (VenueToVendor)
        using var vendorAClient = CreateClient(PlatformHost);
        await RegisterVendorAsync(vendorAClient, "Alpha Florals", "alpha@florals.example", VendorCategories.Decorating);

        using var vendorBClient = CreateClient(PlatformHost);
        var vendorB = await RegisterVendorAsync(vendorBClient, "Beta Security", "beta@security.example", VendorCategories.Security);

        var applyResp = await vendorAClient.PostAsJsonAsync(
            "/api/marketplace/connections/apply",
            new ApplyToVenuesRequest([_oasisTenantId], ExpiryDays: 3));
        applyResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var appA = (await applyResp.Content.ReadFromJsonAsync<ApplyToVenuesResponse>())!.Created[0];

        var sentEmailA = _emailCapture.SentEmails
            .Last(e => string.Equals(e.ToEmail, "owner@oasisgrandhall.com", StringComparison.OrdinalIgnoreCase));
        var tokenA = ExtractTokenFromEmailBody(sentEmailA.PlainTextBody, "/admin/vendors/connections/respond");

        using var adminClient = CreateClient(OasisHost);
        await LoginAsync(adminClient, "owner@oasisgrandhall.com", TestPassword);

        var inviteResp = await adminClient.PostAsJsonAsync(
            $"/api/admin/vendors/marketplace/{vendorB.VendorAccountId}/invite",
            new InviteMarketplaceVendorRequest(ExpiryDays: 3));
        inviteResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var inviteB = await inviteResp.Content.ReadFromJsonAsync<CreatedVendorConnectionDto>();

        // Act & Assert 1: Vendor A cannot self-approve their own VendorToVenue application -> 403
        var selfApproveResp = await vendorAClient.PostAsJsonAsync(
            $"/api/marketplace/connections/{appA.Request.Id}/respond",
            new RespondToConnectionRequest(Approve: true));
        selfApproveResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Act & Assert 2: VenueAdmin cannot self-accept their own VenueToVendor invite -> 403
        var selfAcceptResp = await adminClient.PostAsJsonAsync(
            $"/api/admin/vendors/connections/{inviteB!.Request.Id}/respond",
            new RespondToConnectionRequest(Approve: true));
        selfAcceptResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Act & Assert 3: Advance time past expiry -> preview & respond both return 410 Gone
        _timeProvider.Advance(TimeSpan.FromDays(4));

        using var anonClient = CreateClient(PlatformHost);
        var expiredPreview = await anonClient.GetAsync($"/api/marketplace/connections/preview?token={Uri.EscapeDataString(tokenA)}");
        expiredPreview.StatusCode.Should().Be(HttpStatusCode.Gone);

        var expiredRespond = await anonClient.PostAsJsonAsync(
            "/api/marketplace/connections/respond",
            new RespondToConnectionTokenRequest(tokenA, Approve: true));
        expiredRespond.StatusCode.Should().Be(HttpStatusCode.Gone);
    }

    [Fact]
    public async Task DuplicatePendingApplicationReturnsConflict_AndUnlistedVendorInviteReturnsNotFound()
    {
        // Arrange: Vendor applies once
        using var vendorClient = CreateClient(PlatformHost);
        var vendor = await RegisterVendorAsync(vendorClient, "Golden Rentals", "gold@rentals.example", VendorCategories.Rentals);

        var firstApply = await vendorClient.PostAsJsonAsync(
            "/api/marketplace/connections/apply",
            new ApplyToVenuesRequest([_oasisTenantId]));
        firstApply.StatusCode.Should().Be(HttpStatusCode.Created);

        // Act 1: Duplicate application to same venue -> 409 Conflict
        var secondApply = await vendorClient.PostAsJsonAsync(
            "/api/marketplace/connections/apply",
            new ApplyToVenuesRequest([_oasisTenantId]));
        secondApply.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Act 2: Unlist vendor from marketplace, then VenueAdmin tries to invite -> 404 Not Found
        var unlistResp = await vendorClient.PutAsJsonAsync(
            "/api/marketplace/me",
            new UpdateVendorMarketplaceProfileRequest(
                BusinessName: vendor.BusinessName,
                ContactName: vendor.ContactName,
                PrimaryCategory: vendor.PrimaryCategory,
                Phone: vendor.Phone,
                WebsiteUrl: vendor.WebsiteUrl,
                Description: vendor.Description,
                Bio: vendor.Bio,
                ServiceAreaCity: vendor.ServiceAreaCity,
                ServiceAreaState: vendor.ServiceAreaState,
                ServiceAreaZip: vendor.ServiceAreaZip,
                ServiceRadiusMiles: vendor.ServiceRadiusMiles,
                YearsInBusiness: vendor.YearsInBusiness,
                PriceTier: vendor.PriceTier,
                IsListedInMarketplace: false));
        unlistResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using var adminClient = CreateClient(OasisHost);
        await LoginAsync(adminClient, "owner@oasisgrandhall.com", TestPassword);

        var inviteUnlisted = await adminClient.PostAsJsonAsync(
            $"/api/admin/vendors/marketplace/{vendor.VendorAccountId}/invite",
            new InviteMarketplaceVendorRequest());
        inviteUnlisted.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private HttpClient CreateClient(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri($"https://{host}")
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private static async Task<VendorMarketplaceProfileDto> RegisterVendorAsync(
        HttpClient platformClient,
        string businessName,
        string email,
        string category)
    {
        var response = await platformClient.PostAsJsonAsync(
            "/api/marketplace/register",
            new VendorSelfRegisterRequest(
                BusinessName: businessName,
                ContactName: "Vendor Owner",
                Email: email,
                Password: TestPassword,
                PrimaryCategory: category,
                Phone: "(405) 555-0190",
                WebsiteUrl: "https://vendor.example",
                Description: "Event services.",
                Bio: "Experienced team.",
                ServiceAreaCity: "Oklahoma City",
                ServiceAreaState: "OK",
                ServiceAreaZip: "73102",
                ServiceRadiusMiles: 50,
                YearsInBusiness: 5,
                PriceTier: "$$"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto = await response.Content.ReadFromJsonAsync<VendorMarketplaceProfileDto>();
        dto.Should().NotBeNull();
        return dto!;
    }

    private static async Task LoginAsync(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, password, RememberMe: false));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static string ExtractTokenFromEmailBody(string plainTextBody, string expectedPathPrefix)
    {
        var match = ActionLinkRegex().Match(plainTextBody);
        match.Success.Should().BeTrue($"expected an action link in email body:\n{plainTextBody}");
        var url = match.Value;
        url.Should().Contain(expectedPathPrefix);

        var uri = url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? new Uri(url)
            : new Uri($"https://example.local{url}");
        var query = QueryHelpers.ParseQuery(uri.Query);
        query.Should().ContainKey("token");
        return query["token"].ToString();
    }

    [GeneratedRegex(@"https?://[^\s]+/connections/respond\?token=[^\s]+|/[^\s]+/connections/respond\?token=[^\s]+", RegexOptions.CultureInvariant)]
    private static partial Regex ActionLinkRegex();

    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class CapturingNotificationProviderFactory : INotificationProviderFactory
    {
        private readonly CapturingEmailProvider _emailProvider = new();
        private readonly StubSmsProvider _smsProvider = new();

        public IReadOnlyCollection<EmailMessagePayload> SentEmails => _emailProvider.SentEmails;

        public IEmailProvider CreateEmailProvider(TenantNotificationConfig? tenantConfig) => _emailProvider;

        public ISmsProvider CreateSmsProvider(TenantNotificationConfig? tenantConfig) => _smsProvider;
    }

    private sealed class CapturingEmailProvider : IEmailProvider
    {
        public ConcurrentQueue<EmailMessagePayload> SentEmails { get; } = new();

        public string ProviderName => EmailProviders.Stub;

        public Task<ProviderDeliveryResult> SendAsync(EmailMessagePayload message, CancellationToken cancellationToken = default)
        {
            SentEmails.Enqueue(message);
            return Task.FromResult(new ProviderDeliveryResult(ProviderName, Succeeded: true, ExternalMessageId: $"cap-{Guid.NewGuid():N}"));
        }
    }

    private sealed class StubSmsProvider : ISmsProvider
    {
        public string ProviderName => SmsProviders.Stub;

        public Task<ProviderDeliveryResult> SendAsync(SmsMessagePayload message, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProviderDeliveryResult(ProviderName, Succeeded: true, ExternalMessageId: $"sms-{Guid.NewGuid():N}"));
    }
}
