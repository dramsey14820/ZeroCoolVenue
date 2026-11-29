using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Notifications;

public sealed class NotificationEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";
    private const string SampleAcsConnectionString =
        "endpoint=https://oasis-prod.communication.azure.com/;accesskey=dGVzdC1hY2Nlc3Mta2V5LWJhc2U2NA==";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                        ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                        ["Notifications:SmtpHost"] = "localhost",
                        ["Notifications:SmtpPort"] = "1025",
                        ["Notifications:MailDevWebUiUrl"] = "http://localhost:1080",
                        ["Notifications:DefaultFromEmail"] = "noreply@zerocoolvenue.local",
                        ["Notifications:DefaultFromName"] = "ZeroCoolVenue",
                        ["Notifications:DefaultFromPhoneNumber"] = "+15550000000"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;
        oasis.ProviderConfigJson = """{"Storage":{"Provider":"LocalDisk","PublicBaseUrl":"/uploads"}}""";

        _grandviewTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            MaxAdminSeats = 3,
            TimeZoneId = "America/Chicago",
            ContactEmail = "events@grandviewmanor.com",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Historic Charm for Modern Events",
                PrimaryColor: "#2E4A3B",
                SecondaryColor: "#F4F6F4",
                AccentColor: "#D4AF37",
                TextColor: "#1F2421",
                HeadingFont: "'Playfair Display', serif",
                BodyFont: "'Inter', sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(75000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = _grandviewTenantId,
                    HostName = GrandviewHost,
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });
        await db.SaveChangesAsync();

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "admin@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Venue Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _oasisTenantId,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "bride@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Bride",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "admin@grandviewmanor.com",
            password: TestPassword,
            fullName: "Grandview Venue Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _grandviewTenantId,
            cancellationToken: CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    private HttpClient CreateHostClient(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string host, string email)
    {
        var client = CreateHostClient(host);
        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, TestPassword));
        loginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    [Fact]
    public async Task NotificationConfig_UpdateWithAcs_EncryptsConnectionStringAndPreservesStorageSection()
    {
        // Arrange
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        var updateRequest = new UpdateNotificationConfigRequest(
            EmailProvider: EmailProviders.Acs,
            SmsProvider: SmsProviders.Acs,
            FromEmail: "events@oasisgrandhall.com",
            FromName: "Oasis Grand Hall",
            ReplyToEmail: "concierge@oasisgrandhall.com",
            FromPhoneNumber: "+14055550199",
            AcsConnectionString: SampleAcsConnectionString);

        // Act
        var putResponse = await oasisAdmin.PutAsJsonAsync("/api/admin/notifications/config", updateRequest);
        var getResponse = await oasisAdmin.GetAsync("/api/admin/notifications/config");

        // Assert
        putResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var config = await getResponse.Content.ReadFromJsonAsync<NotificationConfigResponse>();
        config.Should().NotBeNull();
        config!.EmailProvider.Should().Be(EmailProviders.Acs);
        config.SmsProvider.Should().Be(SmsProviders.Acs);
        config.FromEmail.Should().Be("events@oasisgrandhall.com");
        config.FromPhoneNumber.Should().Be("+14055550199");
        config.HasAcsConnectionString.Should().BeTrue();

        var rawBody = await getResponse.Content.ReadAsStringAsync();
        rawBody.Should().NotContain(SampleAcsConnectionString);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == _oasisTenantId);
        tenant.ProviderConfigJson.Should().NotContain(SampleAcsConnectionString);
        tenant.ProviderConfigJson.Should().Contain("\"Storage\"");
        tenant.ProviderConfigJson.Should().Contain("\"LocalDisk\"");
        tenant.ProviderConfigJson.Should().Contain("\"Notifications\"");
    }

    [Fact]
    public async Task NotificationConfig_InvalidProviderOrMissingAcsCredsOrInvalidPhone_Returns400AndDoesNotModifyTenant()
    {
        // Arrange
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        var missingCredsRequest = new UpdateNotificationConfigRequest(
            EmailProvider: EmailProviders.Acs,
            SmsProvider: SmsProviders.Stub,
            FromEmail: "events@oasisgrandhall.com",
            FromName: "Oasis Grand Hall",
            ReplyToEmail: null,
            FromPhoneNumber: null,
            AcsConnectionString: null);

        var invalidPhoneRequest = new UpdateNotificationConfigRequest(
            EmailProvider: EmailProviders.Stub,
            SmsProvider: SmsProviders.Acs,
            FromEmail: "events@oasisgrandhall.com",
            FromName: "Oasis Grand Hall",
            ReplyToEmail: null,
            FromPhoneNumber: "405-555-0199",
            AcsConnectionString: SampleAcsConnectionString);

        var invalidProviderRequest = new UpdateNotificationConfigRequest(
            EmailProvider: "SendGrid",
            SmsProvider: SmsProviders.Stub,
            FromEmail: "events@oasisgrandhall.com",
            FromName: "Oasis Grand Hall",
            ReplyToEmail: null,
            FromPhoneNumber: null,
            AcsConnectionString: null);

        // Act
        var missingCredsResponse = await oasisAdmin.PutAsJsonAsync("/api/admin/notifications/config", missingCredsRequest);
        var invalidPhoneResponse = await oasisAdmin.PutAsJsonAsync("/api/admin/notifications/config", invalidPhoneRequest);
        var invalidProviderResponse = await oasisAdmin.PutAsJsonAsync("/api/admin/notifications/config", invalidProviderRequest);

        // Assert
        missingCredsResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        invalidPhoneResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        invalidProviderResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var currentConfig = await oasisAdmin.GetFromJsonAsync<NotificationConfigResponse>("/api/admin/notifications/config");
        currentConfig.Should().NotBeNull();
        currentConfig!.EmailProvider.Should().Be(EmailProviders.Stub);
        currentConfig.SmsProvider.Should().Be(SmsProviders.Stub);
        currentConfig.HasAcsConnectionString.Should().BeFalse();
    }

    [Fact]
    public async Task TestNotification_DispatchesEmailAndSmsViaStubAndIsolatesLogsPerTenant()
    {
        // Arrange
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");

        // Act
        var emailResponse = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/notifications/test",
            new SendTestNotificationRequest(NotificationChannels.Email, "guest@example.com"));
        var smsResponse = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/notifications/test",
            new SendTestNotificationRequest(NotificationChannels.Sms, "+14055550101"));

        // Assert
        emailResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        smsResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var emailDispatch = await emailResponse.Content.ReadFromJsonAsync<NotificationDispatchResponse>();
        var smsDispatch = await smsResponse.Content.ReadFromJsonAsync<NotificationDispatchResponse>();

        emailDispatch.Should().NotBeNull();
        emailDispatch!.Status.Should().Be("Sent");
        emailDispatch.Channel.Should().Be(NotificationChannels.Email);
        emailDispatch.Provider.Should().Be(EmailProviders.Stub);
        emailDispatch.ExternalMessageId.Should().NotBeNullOrWhiteSpace();

        smsDispatch.Should().NotBeNull();
        smsDispatch!.Status.Should().Be("Sent");
        smsDispatch.Channel.Should().Be(NotificationChannels.Sms);
        smsDispatch.Provider.Should().Be(SmsProviders.Stub);
        smsDispatch.ExternalMessageId.Should().NotBeNullOrWhiteSpace();

        var oasisLogs = await oasisAdmin.GetFromJsonAsync<List<NotificationLogResponse>>("/api/admin/notifications/logs");
        oasisLogs.Should().NotBeNull();
        oasisLogs!.Should().HaveCount(2);
        oasisLogs[0].CreatedAtUtc.Should().BeOnOrAfter(oasisLogs[1].CreatedAtUtc);

        var grandviewLogs = await grandviewAdmin.GetFromJsonAsync<List<NotificationLogResponse>>("/api/admin/notifications/logs");
        grandviewLogs.Should().NotBeNull();
        grandviewLogs!.Should().BeEmpty();
    }

    [Fact]
    public async Task AdminNotificationEndpoints_AnonymousCustomerAndCrossTenantAdmin_AreBlocked()
    {
        // Arrange
        using var anonymousClient = CreateHostClient(OasisHost);
        using var customerClient = await CreateAuthenticatedClientAsync(OasisHost, "bride@oasisgrandhall.com");
        using var crossTenantAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");
        crossTenantAdmin.DefaultRequestHeaders.Host = OasisHost;

        // Act
        var anonResponse = await anonymousClient.GetAsync("/api/admin/notifications/config");
        var customerResponse = await customerClient.GetAsync("/api/admin/notifications/config");
        var crossTenantResponse = await crossTenantAdmin.GetAsync("/api/admin/notifications/config");

        // Assert
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        customerResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        crossTenantResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
