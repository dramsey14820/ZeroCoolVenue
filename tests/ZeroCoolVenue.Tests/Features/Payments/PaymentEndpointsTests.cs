using System.Net;
using System.Net.Http.Json;
using System.Text;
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
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Payments;

public sealed class PaymentEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";
    private const string StubWebhookSecret = "whsec_stub_test_secret";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                        ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                        ["Payments:DefaultProvider"] = PaymentProviders.Stub,
                        ["Payments:StubWebhookSecret"] = StubWebhookSecret
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(fixedTime);

                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, fixedTime, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;
        oasis.ProviderConfigJson = """{"Storage":{"Provider":"LocalDisk"},"Notifications":{"EmailProvider":"Stub","SmsProvider":"Stub"},"Calendar":{"Provider":"Stub"}}""";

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
                Tagline: "Historic Charm",
                PrimaryColor: "#2E4A3B",
                SecondaryColor: "#F4F6F4",
                AccentColor: "#D4AF37",
                TextColor: "#1F2421",
                HeadingFont: "'Playfair Display', serif",
                BodyFont: "'Inter', sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(75000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = fixedTime.GetUtcNow(),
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
            fixedTime,
            "admin@oasisgrandhall.com",
            TestPassword,
            "Oasis Admin",
            AppRoles.VenueAdmin,
            _oasisTenantId);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            fixedTime,
            "admin@grandviewmanor.com",
            TestPassword,
            "Grandview Admin",
            AppRoles.VenueAdmin,
            _grandviewTenantId);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task CheckoutAndWebhook_EnforcesTermsVerifiesSignatureAndIdempotentlyHoldsDate()
    {
        // Arrange
        using var anonClient = CreateClient(OasisHost);
        using var client = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        // Act 0: Anonymous checkout -> 401 Unauthorized
        var anonCheckoutResp = await anonClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: new DateOnly(2027, 8, 14),
                FullName: "Harper Lane",
                Email: "harper@example.com",
                Phone: "+14055550188",
                EventType: "Wedding",
                PackageName: "Signature Grand Package",
                AcceptedNonRefundableTerms: true));
        anonCheckoutResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Act 1: Terms not accepted -> 400 Bad Request
        var rejectedResp = await client.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: new DateOnly(2027, 8, 14),
                FullName: "Harper Lane",
                Email: "harper@example.com",
                Phone: "+14055550188",
                EventType: "Wedding",
                PackageName: "Signature Grand Package",
                AcceptedNonRefundableTerms: false));
        rejectedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act 2: Terms accepted -> 201 Created ($500 deposit)
        var checkoutResp = await client.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: new DateOnly(2027, 8, 14),
                FullName: "Harper Lane",
                Email: "harper@example.com",
                Phone: "+14055550188",
                EventType: "Wedding",
                PackageName: "Signature Grand Package",
                AcceptedNonRefundableTerms: true));
        checkoutResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var session = await checkoutResp.Content.ReadFromJsonAsync<CheckoutSessionResponse>();
        session.Should().NotBeNull();
        session!.AmountCents.Should().Be(50000);
        session.Status.Should().Be(PaymentStatuses.Pending);

        var webhookPayload = JsonSerializer.Serialize(new
        {
            type = "checkout.session.completed",
            data = new
            {
                @object = new
                {
                    id = session.ExternalCheckoutId,
                    payment_intent = "pi_oasis_001",
                    payment_status = "paid"
                }
            }
        });

        // Act 3: Invalid signature -> 400 Bad Request
        using var badSigReq = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhooks/stripe")
        {
            Content = new StringContent(webhookPayload, Encoding.UTF8, "application/json")
        };
        badSigReq.Headers.Add("Stripe-Signature", "t=12345,v1=deadbeef");
        var badSigResp = await anonClient.SendAsync(badSigReq);
        badSigResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act 4: Valid signed webhook -> 200 OK, DateHeld, BalanceDueDate = 2027-07-15, PaymentReceipt sent
        var validSig = StripeSignatureVerifier.ComputeHeader(webhookPayload, StubWebhookSecret, FixedUtcNow);
        using var goodReq1 = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhooks/stripe")
        {
            Content = new StringContent(webhookPayload, Encoding.UTF8, "application/json")
        };
        goodReq1.Headers.Add("Stripe-Signature", validSig);
        var goodResp1 = await anonClient.SendAsync(goodReq1);
        goodResp1.StatusCode.Should().Be(HttpStatusCode.OK);
        var processed1 = await goodResp1.Content.ReadFromJsonAsync<WebhookProcessingResponse>();
        processed1.Should().NotBeNull();
        processed1!.Processed.Should().BeTrue();
        processed1.AlreadyProcessed.Should().BeFalse();
        processed1.PaymentStatus.Should().Be(PaymentStatuses.Succeeded);
        processed1.ReservationStatus.Should().Be(ReservationStatuses.DateHeld);

        // Act 5: Replay exact same webhook -> idempotent 200 OK with AlreadyProcessed = true
        using var goodReq2 = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhooks/stripe")
        {
            Content = new StringContent(webhookPayload, Encoding.UTF8, "application/json")
        };
        goodReq2.Headers.Add("Stripe-Signature", validSig);
        var goodResp2 = await anonClient.SendAsync(goodReq2);
        goodResp2.StatusCode.Should().Be(HttpStatusCode.OK);
        var processed2 = await goodResp2.Content.ReadFromJsonAsync<WebhookProcessingResponse>();
        processed2!.AlreadyProcessed.Should().BeTrue();

        // Assert DB state & notifications
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var reservation = await db.EventReservations.IgnoreQueryFilters().SingleAsync(r => r.Id == session.ReservationId);
        reservation.Status.Should().Be(ReservationStatuses.DateHeld);
        reservation.DepositPaidCents.Should().Be(50000); // Not double-counted!
        reservation.BalanceDueDate.Should().Be(new DateOnly(2027, 7, 15)); // 30 days before 2027-08-14

        var receiptLogs = await db.NotificationLogs
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == _oasisTenantId && l.TemplateType == NotificationTemplates.PaymentReceipt)
            .ToListAsync();
        receiptLogs.Should().HaveCount(2); // Email + SMS
    }

    [Fact]
    public async Task AdminPaymentConfig_EncryptsSecretsPreservesOtherSectionsAndBlocksCrossTenantCallers()
    {
        // Arrange
        using var anonClient = CreateClient(OasisHost);
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");

        const string secretKey = "sk_live_oasis_super_secret_987";
        const string webhookSecret = "whsec_oasis_super_secret_654";

        // Act
        var putResp = await oasisAdmin.PutAsJsonAsync(
            "/api/admin/payments/config",
            new UpdatePaymentConfigRequest(
                Provider: PaymentProviders.StripeApiKeys,
                PublishableKey: "pk_live_oasis_123",
                ConnectedAccountId: null,
                SecretKey: secretKey,
                WebhookSecret: webhookSecret));

        var config = await oasisAdmin.GetFromJsonAsync<PaymentConfigResponse>("/api/admin/payments/config");
        var anonResp = await anonClient.GetAsync("/api/admin/payments/config");

        using var crossTenantReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/payments/config");
        crossTenantReq.Headers.Host = OasisHost;
        var crossTenantResp = await grandviewAdmin.SendAsync(crossTenantReq);

        // Assert
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        config.Should().NotBeNull();
        config!.Provider.Should().Be(PaymentProviders.StripeApiKeys);
        config.HasSecretKey.Should().BeTrue();
        config.HasWebhookSecret.Should().BeTrue();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == _oasisTenantId);
        tenant.ProviderConfigJson.Should().NotContain(secretKey);
        tenant.ProviderConfigJson.Should().NotContain(webhookSecret);
        tenant.ProviderConfigJson.Should().Contain("\"Storage\"");
        tenant.ProviderConfigJson.Should().Contain("\"Notifications\"");
        tenant.ProviderConfigJson.Should().Contain("\"Calendar\"");
        tenant.ProviderConfigJson.Should().Contain("\"Payments\"");

        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        crossTenantResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private HttpClient CreateClient(string host)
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
        var client = CreateClient(host);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
