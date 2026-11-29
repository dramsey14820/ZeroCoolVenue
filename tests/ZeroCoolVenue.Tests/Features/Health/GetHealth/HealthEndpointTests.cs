using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Health.GetHealth;

namespace ZeroCoolVenue.Tests.Features.Health.GetHealth;

public sealed class HealthEndpointTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 11, 28, 18, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetHealth_WhenCalled_ReturnsHealthyStatusWithUtcTimestamp()
    {
        // Arrange
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(new FixedTimeProvider(FixedUtcNow));
                });
            });
        using var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/health");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await response.Content.ReadFromJsonAsync<HealthResponse>();
        payload.Should().NotBeNull();
        payload!.Status.Should().Be("Healthy");
        payload.Service.Should().Be("ZeroCoolVenue.Web");
        payload.TimestampUtc.Should().Be(FixedUtcNow);
    }

    [Fact]
    public async Task PublicRootRoute_WhenRequested_ReturnsSsrStorefrontHtml()
    {
        // Arrange
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Oasis Grand Hall");
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
