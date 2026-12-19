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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class DomainVerificationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "www.zerocoolvenue.com";
    private const string StarlightSubdomain = "starlight-pavilion.zerocoolvenue.com";
    private const string StarlightCustomHost = "events.starlightpavilion.com";
    private const string OasisCustomHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private IDnsRecordLookup _dnsLookup = null!;

    private Guid _oasisTenantId;
    private Guid _oasisCustomDomainId;
    private Guid _starlightTenantId;
    private Guid _starlightSubdomainId;
    private Guid _starlightCustomDomainId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _dnsLookup = Substitute.For<IDnsRecordLookup>();
        _dnsLookup.GetTxtRecordsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new DnsLookupResult(true, []));
        _dnsLookup.GetCnameRecordsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new DnsLookupResult(true, []));

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));

                    services.RemoveAll<IDnsRecordLookup>();
                    services.AddSingleton(_dnsLookup);
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        var oasis = await db.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;
        _oasisCustomDomainId = oasis.Domains.Single(d => d.HostName == OasisCustomHost).Id;

        _starlightTenantId = Guid.NewGuid();
        _starlightSubdomainId = Guid.NewGuid();
        _starlightCustomDomainId = Guid.NewGuid();

        db.Tenants.Add(new Tenant
        {
            Id = _starlightTenantId,
            Name = "Starlight Pavilion",
            Slug = "starlight-pavilion",
            IsActive = true,
            MaxAdminSeats = 4,
            TimeZoneId = "America/Chicago",
            ContactEmail = "events@starlightpavilion.com",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Celestial Gatherings",
                PrimaryColor: "#1D3557",
                SecondaryColor: "#F8F9FA",
                AccentColor: "#D4AF37",
                TextColor: "#111111",
                HeadingFont: "\"Playfair Display\", serif",
                BodyFont: "\"Inter\", sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(50000, true, 30)),
            ProviderConfigJson = "{}",
            HomePageConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = _starlightSubdomainId,
                    TenantId = _starlightTenantId,
                    HostName = StarlightSubdomain,
                    IsPrimary = true,
                    SslVerified = true
                },
                new TenantDomain
                {
                    Id = _starlightCustomDomainId,
                    TenantId = _starlightTenantId,
                    HostName = StarlightCustomHost,
                    IsPrimary = false,
                    SslVerified = false
                }
            ]
        });
        await db.SaveChangesAsync();

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "owner@zerocoolvenue.com",
            password: TestPassword,
            fullName: "Platform Owner",
            role: AppRoles.Administrator,
            tenantId: null,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "admin@starlightpavilion.com",
            password: TestPassword,
            fullName: "Starlight Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _starlightTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task CustomDomain_WithMatchingTxtAndCname_VerifiesPromotesToPrimaryAndEnablesCanonicalRedirect()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);

        using var stateRequest = CreateAdminRequest(
            HttpMethod.Get,
            $"/api/superadmin/tenants/{_starlightTenantId}/domains/verification",
            adminCookie);
        var stateResponse = await client.SendAsync(stateRequest);
        stateResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var states = await stateResponse.Content.ReadFromJsonAsync<List<DomainVerificationStateResponse>>();
        states.Should().NotBeNull();
        var customState = states!.Single(s => s.DomainId == _starlightCustomDomainId);
        customState.IsPlatformManaged.Should().BeFalse();
        customState.TxtRecord.Should().NotBeNull();
        customState.TxtRecord!.HostName.Should().Be($"_zerocoolvenue-verify.{StarlightCustomHost}");
        customState.TxtRecord.ExpectedValue.Should().StartWith("zcv-verify=");
        customState.CnameRecord.Should().NotBeNull();
        customState.CnameRecord!.ExpectedValue.Should().Be("zerocoolvenue.com");

        _dnsLookup.GetTxtRecordsAsync(customState.TxtRecord.HostName, Arg.Any<CancellationToken>())
            .Returns(new DnsLookupResult(true, [customState.TxtRecord.ExpectedValue]));
        _dnsLookup.GetCnameRecordsAsync(StarlightCustomHost, Arg.Any<CancellationToken>())
            .Returns(new DnsLookupResult(true, ["zerocoolvenue.com"]));

        // Act 1: Verify DNS
        using var verifyRequest = CreateAdminRequest(
            HttpMethod.Post,
            $"/api/superadmin/tenants/{_starlightTenantId}/domains/{_starlightCustomDomainId}/verify",
            adminCookie);
        var verifyResponse = await client.SendAsync(verifyRequest);

        // Assert 1
        verifyResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var check = await verifyResponse.Content.ReadFromJsonAsync<DomainVerificationCheckResponse>();
        check.Should().NotBeNull();
        check!.Verified.Should().BeTrue();
        check.TxtVerified.Should().BeTrue();
        check.CnameVerified.Should().BeTrue();
        check.FailureReason.Should().BeNull();
        check.Domain.SslVerified.Should().BeTrue();
        check.Domain.VerificationStatus.Should().Be(DomainVerificationStatuses.Verified);
        check.Domain.VerifiedAtUtc.Should().NotBeNull();

        // Act 2: Promote to primary
        using var primaryRequest = CreateAdminRequest(
            HttpMethod.Patch,
            $"/api/superadmin/tenants/{_starlightTenantId}/domains/{_starlightCustomDomainId}/primary",
            adminCookie);
        var primaryResponse = await client.SendAsync(primaryRequest);

        // Assert 2
        primaryResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var promoted = await primaryResponse.Content.ReadFromJsonAsync<DomainVerificationStateResponse>();
        promoted.Should().NotBeNull();
        promoted!.IsPrimary.Should().BeTrue();

        // Act 3: Subdomain now 301-redirects to canonical verified custom domain
        using var redirectRequest = new HttpRequestMessage(HttpMethod.Get, "/");
        redirectRequest.Headers.Host = StarlightSubdomain;
        var redirectResponse = await client.SendAsync(redirectRequest);

        // Assert 3
        redirectResponse.StatusCode.Should().Be(HttpStatusCode.MovedPermanently);
        redirectResponse.Headers.Location?.ToString().Should().Be($"https://{StarlightCustomHost}/");
    }

    [Fact]
    public async Task CustomDomain_WithMismatchedCname_FailsVerificationAndRejectsPrimaryPromotion()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);

        using var stateRequest = CreateAdminRequest(
            HttpMethod.Get,
            $"/api/superadmin/tenants/{_starlightTenantId}/domains/verification",
            adminCookie);
        var states = await (await client.SendAsync(stateRequest))
            .Content.ReadFromJsonAsync<List<DomainVerificationStateResponse>>();
        var customState = states!.Single(s => s.DomainId == _starlightCustomDomainId);

        _dnsLookup.GetTxtRecordsAsync(customState.TxtRecord!.HostName, Arg.Any<CancellationToken>())
            .Returns(new DnsLookupResult(true, [customState.TxtRecord.ExpectedValue]));
        _dnsLookup.GetCnameRecordsAsync(StarlightCustomHost, Arg.Any<CancellationToken>())
            .Returns(new DnsLookupResult(true, ["otherhost.example.com"]));

        // Act
        using var verifyRequest = CreateAdminRequest(
            HttpMethod.Post,
            $"/api/superadmin/tenants/{_starlightTenantId}/domains/{_starlightCustomDomainId}/verify",
            adminCookie);
        var verifyResponse = await client.SendAsync(verifyRequest);

        // Assert
        verifyResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var check = await verifyResponse.Content.ReadFromJsonAsync<DomainVerificationCheckResponse>();
        check.Should().NotBeNull();
        check!.Verified.Should().BeFalse();
        check.TxtVerified.Should().BeTrue();
        check.CnameVerified.Should().BeFalse();
        check.FailureReason.Should().NotBeNullOrWhiteSpace();
        check.Domain.SslVerified.Should().BeFalse();
        check.Domain.VerificationStatus.Should().Be(DomainVerificationStatuses.Failed);

        using var primaryRequest = CreateAdminRequest(
            HttpMethod.Patch,
            $"/api/superadmin/tenants/{_starlightTenantId}/domains/{_starlightCustomDomainId}/primary",
            adminCookie);
        var primaryResponse = await client.SendAsync(primaryRequest);
        primaryResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PlatformManagedSubdomain_VerifiesImmediatelyWithoutExternalDnsLookup()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);
        _dnsLookup.ClearReceivedCalls();

        // Act
        using var verifyRequest = CreateAdminRequest(
            HttpMethod.Post,
            $"/api/superadmin/tenants/{_starlightTenantId}/domains/{_starlightSubdomainId}/verify",
            adminCookie);
        var verifyResponse = await client.SendAsync(verifyRequest);

        // Assert
        verifyResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var check = await verifyResponse.Content.ReadFromJsonAsync<DomainVerificationCheckResponse>();
        check.Should().NotBeNull();
        check!.Verified.Should().BeTrue();
        check.TxtVerified.Should().BeTrue();
        check.CnameVerified.Should().BeTrue();
        check.Domain.IsPlatformManaged.Should().BeTrue();
        check.Domain.SslVerified.Should().BeTrue();

        await _dnsLookup.DidNotReceive().GetTxtRecordsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _dnsLookup.DidNotReceive().GetCnameRecordsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolverTransportError_Returns503AndPreservesPreviouslyVerifiedDomain()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);

        _dnsLookup.GetTxtRecordsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new DnsLookupResult(false, [], "DNS lookup timed out."));
        _dnsLookup.GetCnameRecordsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new DnsLookupResult(false, [], "DNS lookup timed out."));

        // Act
        using var verifyRequest = CreateAdminRequest(
            HttpMethod.Post,
            $"/api/superadmin/tenants/{_oasisTenantId}/domains/{_oasisCustomDomainId}/verify",
            adminCookie);
        var verifyResponse = await client.SendAsync(verifyRequest);

        // Assert
        verifyResponse.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        using var stateRequest = CreateAdminRequest(
            HttpMethod.Get,
            $"/api/superadmin/tenants/{_oasisTenantId}/domains/verification",
            adminCookie);
        var states = await (await client.SendAsync(stateRequest))
            .Content.ReadFromJsonAsync<List<DomainVerificationStateResponse>>();
        var oasisDomain = states!.Single(s => s.DomainId == _oasisCustomDomainId);
        oasisDomain.SslVerified.Should().BeTrue();
        oasisDomain.LastVerificationAttemptUtc.Should().NotBeNull();
        oasisDomain.LastVerificationError.Should().Contain("timed out");
    }

    [Fact]
    public async Task DohDnsRecordLookup_ParsesCnameTxtNxdomainAndRejectsInvalidHosts()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(request =>
        {
            var query = request.RequestUri?.Query ?? string.Empty;
            if (query.Contains("type=CNAME", StringComparison.OrdinalIgnoreCase)
                && query.Contains("events.example.com", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("""{"Status":0,"Answer":[{"name":"events.example.com.","type":5,"TTL":300,"data":"ZeroCoolVenue.com."}]}""");
            }

            if (query.Contains("type=TXT", StringComparison.OrdinalIgnoreCase)
                && query.Contains("_zerocoolvenue-verify.events.example.com", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("""{"Status":0,"Answer":[{"name":"_zerocoolvenue-verify.events.example.com.","type":16,"TTL":300,"data":"\"zcv-verify=\" \"abc123\""}]}""");
            }

            if (query.Contains("missing.example.com", StringComparison.OrdinalIgnoreCase))
            {
                return JsonResponse("""{"Status":3}""");
            }

            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });

        using var httpClient = new HttpClient(handler);
        var httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(DohDnsRecordLookup.HttpClientName).Returns(httpClient);

        var lookup = new DohDnsRecordLookup(httpClientFactory, Options.Create(new TenancyOptions()));

        // Act
        var cname = await lookup.GetCnameRecordsAsync("events.example.com", CancellationToken.None);
        var txt = await lookup.GetTxtRecordsAsync("_zerocoolvenue-verify.events.example.com", CancellationToken.None);
        var nxdomain = await lookup.GetCnameRecordsAsync("missing.example.com", CancellationToken.None);
        var callsBeforeInvalid = handler.CallCount;
        var invalid = await lookup.GetCnameRecordsAsync("bad host/path", CancellationToken.None);

        // Assert
        cname.Succeeded.Should().BeTrue();
        cname.Records.Should().Equal("zerocoolvenue.com");

        txt.Succeeded.Should().BeTrue();
        txt.Records.Should().Equal("zcv-verify=abc123");

        nxdomain.Succeeded.Should().BeTrue();
        nxdomain.Records.Should().BeEmpty();

        invalid.Succeeded.Should().BeFalse();
        invalid.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        handler.CallCount.Should().Be(callsBeforeInvalid);
    }

    [Fact]
    public async Task CrossTenantDomainAndVenueAdminAuthorization_AreEnforced()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);
        var venueAdminCookie = await LoginAsync(client, StarlightSubdomain, "admin@starlightpavilion.com", TestPassword);

        // Act 1: Cross-tenant domain IDOR returns 404
        using var crossTenantRequest = CreateAdminRequest(
            HttpMethod.Post,
            $"/api/superadmin/tenants/{_starlightTenantId}/domains/{_oasisCustomDomainId}/verify",
            adminCookie);
        var crossTenantResponse = await client.SendAsync(crossTenantRequest);

        // Act 2: VenueAdmin calling SuperAdmin endpoint receives 403
        using var forbiddenRequest = CreateAdminRequest(
            HttpMethod.Post,
            $"/api/superadmin/tenants/{_starlightTenantId}/domains/{_starlightCustomDomainId}/verify",
            venueAdminCookie);
        var forbiddenResponse = await client.SendAsync(forbiddenRequest);

        // Assert
        crossTenantResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static HttpRequestMessage CreateAdminRequest(HttpMethod method, string url, string cookie)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Host = PlatformHost;
        request.Headers.Add("Cookie", cookie);
        return request;
    }

    private static async Task<string> LoginAsync(HttpClient client, string host, string email, string password)
    {
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(email, password))
        };
        loginRequest.Headers.Host = host;

        var response = await client.SendAsync(loginRequest);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookie = ExtractCookieHeader(response);
        cookie.Should().NotBeNullOrWhiteSpace();
        return cookie;
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static string ExtractCookieHeader(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return string.Empty;
        }

        return string.Join("; ", setCookies.Select(c => c.Split(';', 2)[0]));
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/dns-json")
        };

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(request));
        }
    }
}
