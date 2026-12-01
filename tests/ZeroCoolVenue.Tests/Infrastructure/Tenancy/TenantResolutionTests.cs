using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Infrastructure.Tenancy;

public sealed class TenantResolutionTests : IAsyncLifetime, IAsyncDisposable
{
    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, TimeProvider.System, CancellationToken.None);

        var grandviewId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = grandviewId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            MaxAdminSeats = 4,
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
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = grandviewId,
                    HostName = "grandview.zerocoolvenue.com",
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });

        var suspendedId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = suspendedId,
            Name = "Suspended Hall",
            Slug = "suspended-hall",
            IsActive = false,
            MaxAdminSeats = 3,
            TimeZoneId = "America/Chicago",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Inactive Venue",
                PrimaryColor: "#333333",
                SecondaryColor: "#FFFFFF",
                AccentColor: "#999999",
                TextColor: "#111111",
                HeadingFont: "serif",
                BodyFont: "sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5], 9, 17, 60, 48)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(50000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = suspendedId,
                    HostName = "suspended.zerocoolvenue.com",
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task GetStorefront_WithOasisCustomDomainHost_RendersOasisBranding()
    {
        // Arrange
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = "oasisgrandhall.com";

        // Act
        var response = await client.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Oasis Grand Hall");
        html.Should().Contain("--brand-primary: #093d2f");
    }

    [Fact]
    public async Task GetStorefront_WithSecondTenantSubdomain_RendersIsolatedBranding()
    {
        // Arrange
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = "grandview.zerocoolvenue.com";

        // Act
        var response = await client.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Grandview Manor");
        html.Should().Contain("--brand-primary: #2E4A3B");
        html.Should().NotContain("Oasis Grand Hall");
    }

    [Theory]
    [InlineData("unknown.example.com")]
    [InlineData("suspended.zerocoolvenue.com")]
    public async Task GetStorefront_WithUnknownOrInactiveHost_Returns404WhileHealthRemains200(string host)
    {
        // Arrange
        using var client = _factory.CreateClient();
        using var rootRequest = new HttpRequestMessage(HttpMethod.Get, "/");
        rootRequest.Headers.Host = host;
        using var healthRequest = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        healthRequest.Headers.Host = host;

        // Act
        var rootResponse = await client.SendAsync(rootRequest);
        var healthResponse = await client.SendAsync(healthRequest);

        // Assert
        rootResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        healthResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
