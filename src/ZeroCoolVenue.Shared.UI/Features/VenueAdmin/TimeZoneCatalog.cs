namespace ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

public sealed record TimeZoneOption(string Id, string Label);

public sealed record TimeZoneGroup(string Region, IReadOnlyList<TimeZoneOption> Options);

/// <summary>
/// Curated, deterministic IANA time zone ids grouped by region. Intentionally not derived from
/// <see cref="TimeZoneInfo.GetSystemTimeZones"/> (which returns Windows ids on Windows hosts).
/// </summary>
public static class TimeZoneCatalog
{
    public static IReadOnlyList<TimeZoneGroup> Groups { get; } =
    [
        new("US & Canada",
        [
            new("America/New_York", "Eastern Time (America/New_York)"),
            new("America/Chicago", "Central Time (America/Chicago)"),
            new("America/Denver", "Mountain Time (America/Denver)"),
            new("America/Phoenix", "Arizona (America/Phoenix)"),
            new("America/Los_Angeles", "Pacific Time (America/Los_Angeles)"),
            new("America/Anchorage", "Alaska (America/Anchorage)"),
            new("Pacific/Honolulu", "Hawaii (Pacific/Honolulu)"),
            new("America/Halifax", "Atlantic Time (America/Halifax)"),
            new("America/Toronto", "Toronto (America/Toronto)"),
            new("America/Winnipeg", "Winnipeg (America/Winnipeg)"),
            new("America/Edmonton", "Edmonton (America/Edmonton)"),
            new("America/Vancouver", "Vancouver (America/Vancouver)")
        ]),
        new("Latin America",
        [
            new("America/Mexico_City", "Mexico City (America/Mexico_City)"),
            new("America/Puerto_Rico", "Puerto Rico (America/Puerto_Rico)"),
            new("America/Bogota", "Bogota (America/Bogota)"),
            new("America/Lima", "Lima (America/Lima)"),
            new("America/Sao_Paulo", "Sao Paulo (America/Sao_Paulo)"),
            new("America/Argentina/Buenos_Aires", "Buenos Aires (America/Argentina/Buenos_Aires)")
        ]),
        new("Europe",
        [
            new("Europe/London", "London (Europe/London)"),
            new("Europe/Dublin", "Dublin (Europe/Dublin)"),
            new("Europe/Paris", "Paris (Europe/Paris)"),
            new("Europe/Berlin", "Berlin (Europe/Berlin)"),
            new("Europe/Madrid", "Madrid (Europe/Madrid)"),
            new("Europe/Rome", "Rome (Europe/Rome)"),
            new("Europe/Amsterdam", "Amsterdam (Europe/Amsterdam)"),
            new("Europe/Athens", "Athens (Europe/Athens)"),
            new("Europe/Istanbul", "Istanbul (Europe/Istanbul)")
        ]),
        new("Africa & Middle East",
        [
            new("Africa/Cairo", "Cairo (Africa/Cairo)"),
            new("Africa/Johannesburg", "Johannesburg (Africa/Johannesburg)"),
            new("Africa/Lagos", "Lagos (Africa/Lagos)"),
            new("Africa/Nairobi", "Nairobi (Africa/Nairobi)"),
            new("Asia/Dubai", "Dubai (Asia/Dubai)"),
            new("Asia/Jerusalem", "Jerusalem (Asia/Jerusalem)")
        ]),
        new("Asia",
        [
            new("Asia/Kolkata", "India (Asia/Kolkata)"),
            new("Asia/Bangkok", "Bangkok (Asia/Bangkok)"),
            new("Asia/Singapore", "Singapore (Asia/Singapore)"),
            new("Asia/Hong_Kong", "Hong Kong (Asia/Hong_Kong)"),
            new("Asia/Shanghai", "Shanghai (Asia/Shanghai)"),
            new("Asia/Tokyo", "Tokyo (Asia/Tokyo)"),
            new("Asia/Seoul", "Seoul (Asia/Seoul)")
        ]),
        new("Australia & Pacific",
        [
            new("Australia/Perth", "Perth (Australia/Perth)"),
            new("Australia/Adelaide", "Adelaide (Australia/Adelaide)"),
            new("Australia/Sydney", "Sydney (Australia/Sydney)"),
            new("Pacific/Auckland", "Auckland (Pacific/Auckland)")
        ])
    ];

    public static bool IsInCatalog(string? id) =>
        !string.IsNullOrWhiteSpace(id)
        && Groups.Any(g => g.Options.Any(o => string.Equals(o.Id, id.Trim(), StringComparison.Ordinal)));
}
