using ZeroCoolVenue.Shared.UI.Features.Auth;

namespace ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

public sealed record VenueBrandingDto(
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string HeadingFont,
    string BodyFont,
    string? LogoUrl = null,
    string? FaviconUrl = null,
    bool IncludeInOwnerPublicDirectory = false);

public sealed record VenueBookingRulesDto(
    IReadOnlyList<int> AllowedDaysOfWeek,
    int StartHourLocal,
    int EndHourLocal,
    int SlotDurationMinutes,
    int MinLeadHours);

public sealed record VenuePaymentRulesDto(
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent);

public sealed record VenueSettingsResponse(
    Guid TenantId,
    string Name,
    string Slug,
    string TimeZoneId,
    int MaxAdminSeats,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    VenueBrandingDto Branding,
    VenueBookingRulesDto BookingRules,
    VenuePaymentRulesDto PaymentRules);

public sealed record UpdateVenueSettingsRequest(
    string Name,
    string TimeZoneId,
    string? ContactPhone,
    string? ContactEmail,
    string? AddressLine,
    string? CityStateZip,
    VenueBrandingDto Branding,
    VenueBookingRulesDto BookingRules,
    VenuePaymentRulesDto PaymentRules);

public sealed record VenueTeamMemberResponse(
    Guid UserId,
    string FullName,
    string Email,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    string Role = VenueMembershipRoles.Owner,
    bool IsPrimaryOwner = false);

public sealed record VenueTeamResponse(
    Guid TenantId,
    int MaxAdminSeats,
    int UsedAdminSeats,
    IReadOnlyList<VenueTeamMemberResponse> Members);

public sealed record AddVenueAdminRequest(
    string FullName,
    string Email,
    string Password,
    string Role = VenueMembershipRoles.Manager);

public sealed record SetVenueAdminStatusRequest(bool IsActive);

public sealed record UpdateVenueMemberRoleRequest(string Role);

public sealed record VenueAdminResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static VenueAdminResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static VenueAdminResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static VenueAdminResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static VenueAdminResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record VenueAdminResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IVenueAdminService
{
    Task<VenueAdminResult<VenueSettingsResponse>> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task<VenueAdminResult<VenueSettingsResponse>> UpdateSettingsAsync(UpdateVenueSettingsRequest request, CancellationToken cancellationToken = default);
    Task<VenueAdminResult<VenueTeamResponse>> GetTeamAsync(CancellationToken cancellationToken = default);
    Task<VenueAdminResult<VenueTeamMemberResponse>> AddTeamMemberAsync(AddVenueAdminRequest request, CancellationToken cancellationToken = default);
    Task<VenueAdminResult<VenueTeamMemberResponse>> SetTeamMemberStatusAsync(Guid userId, SetVenueAdminStatusRequest request, CancellationToken cancellationToken = default);
    Task<VenueAdminResult<VenueTeamMemberResponse>> UpdateTeamMemberRoleAsync(Guid userId, UpdateVenueMemberRoleRequest request, CancellationToken cancellationToken = default);
}
