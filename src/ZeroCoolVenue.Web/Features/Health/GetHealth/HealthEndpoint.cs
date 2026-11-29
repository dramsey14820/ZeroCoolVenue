namespace ZeroCoolVenue.Web.Features.Health.GetHealth;

public sealed record HealthResponse(
    string Status,
    string Service,
    DateTimeOffset TimestampUtc);

public static class HealthEndpoint
{
    public static IEndpointRouteBuilder MapHealthEndpoint(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/health", (TimeProvider timeProvider) =>
        {
            var response = new HealthResponse(
                Status: "Healthy",
                Service: "ZeroCoolVenue.Web",
                TimestampUtc: timeProvider.GetUtcNow());

            return Results.Ok(response);
        });

        return endpoints;
    }
}
