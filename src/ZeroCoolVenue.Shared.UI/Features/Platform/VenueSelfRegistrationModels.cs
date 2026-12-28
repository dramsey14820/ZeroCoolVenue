using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Shared.UI.Features.Platform;

public sealed record RegisterVenueRequest(
    string VenueName,
    string Slug,
    string OwnerFullName,
    string OwnerEmail,
    string Password,
    string TimeZoneId,
    string? ContactPhone,
    string? ContactEmail,
    string? AddressLine,
    string? CityStateZip,
    bool AcceptedTerms);

public sealed record SlugAvailabilityResponse(
    string NormalizedSlug,
    string SubdomainHost,
    bool IsAvailable,
    string? Reason = null);

public sealed record VenueSelfRegistrationResponse(
    Guid TenantId,
    string VenueName,
    string Slug,
    string SubdomainHost,
    string AdminUrl,
    Guid OwnerUserId,
    string OwnerEmail,
    bool IsSitePublished,
    VenueSubscriptionDto Subscription);

public sealed record VenueSelfRegistrationResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static VenueSelfRegistrationResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static VenueSelfRegistrationResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static VenueSelfRegistrationResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static VenueSelfRegistrationResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record VenueSelfRegistrationResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IVenueSelfRegistrationService
{
    Task<VenueSelfRegistrationResult<SlugAvailabilityResponse>> CheckSlugAvailabilityAsync(
        string? slug,
        CancellationToken cancellationToken = default);

    Task<VenueSelfRegistrationResult<VenueSelfRegistrationResponse>> RegisterVenueAsync(
        RegisterVenueRequest request,
        CancellationToken cancellationToken = default);
}
