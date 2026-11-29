using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed record TenantThemeConfig(
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string HeadingFont,
    string BodyFont,
    string? LogoUrl = null,
    string? FaviconUrl = null);

public sealed record TenantBookingRules(
    IReadOnlyList<int> AllowedDaysOfWeek,
    int StartHourLocal,
    int EndHourLocal,
    int SlotDurationMinutes,
    int MinLeadHours);

public sealed record TenantPaymentRules(
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent);

public sealed record ResolvedTenant(
    Guid TenantId,
    string Slug,
    string Name,
    string TimeZoneId,
    bool IsActive,
    TenantThemeSnapshot Theme);

public sealed class TenancyOptions
{
    public const string SectionName = "Tenancy";

    public string FallbackSlug { get; set; } = "oasis-grand-hall";
}
