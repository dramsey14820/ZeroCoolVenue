using System.Security.Cryptography;
using System.Text;
using ZeroCoolVenue.Web.Features.Tours;

namespace ZeroCoolVenue.Web.Features.EventSheets;

public static class EventSheetTokenUtility
{
    public static string GenerateSecureToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    public static string HashToken(string rawToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim())));
    }

    public static DateTimeOffset ComputeEndOfDayUtc(DateOnly date, int addDays, string? venueTimeZoneId)
    {
        var tz = TourSlotEngine.ResolveTimeZone(venueTimeZoneId);
        var expiryLocalDate = date.AddDays(Math.Max(1, addDays));
        var localEnd = expiryLocalDate.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified);
        return ConvertVenueLocalToUtc(localEnd, tz);
    }

    public static DateTimeOffset ComputeVenueLocalToUtc(DateOnly date, TimeOnly timeLocal, string? venueTimeZoneId)
    {
        var tz = TourSlotEngine.ResolveTimeZone(venueTimeZoneId);
        var localDateTime = date.ToDateTime(timeLocal, DateTimeKind.Unspecified);
        return ConvertVenueLocalToUtc(localDateTime, tz);
    }

    public static DateOnly GetVenueLocalDate(DateTimeOffset utcNow, string? venueTimeZoneId)
    {
        var tz = TourSlotEngine.ResolveTimeZone(venueTimeZoneId);
        var local = TimeZoneInfo.ConvertTime(utcNow, tz);
        return DateOnly.FromDateTime(local.Date);
    }

    private static DateTimeOffset ConvertVenueLocalToUtc(DateTime unspecifiedLocal, TimeZoneInfo tz)
    {
        if (tz.IsInvalidTime(unspecifiedLocal))
        {
            unspecifiedLocal = unspecifiedLocal.AddHours(1);
        }

        var offset = tz.GetUtcOffset(unspecifiedLocal);
        return new DateTimeOffset(unspecifiedLocal, offset).ToUniversalTime();
    }
}
