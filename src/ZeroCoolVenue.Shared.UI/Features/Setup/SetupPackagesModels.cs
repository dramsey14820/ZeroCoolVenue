using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public sealed record SetupPaymentRulesDto(
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent);

public sealed record SetupPackageItemDto(
    Guid Id,
    string Slug,
    string Name,
    string GuestTierLabel,
    string? DurationLabel,
    string? Description,
    IReadOnlyList<string> IncludedSpaces,
    IReadOnlyList<string> Features,
    string PriceDisplay,
    int? PriceCents,
    int SortOrder,
    bool IsActive,
    bool IsSample,
    bool IsDraft,
    bool IsBookable);

public sealed record SetupAddOnItemDto(
    Guid Id,
    string Name,
    string Description,
    string PricingModel,
    int UnitPriceCents,
    bool IsSample,
    bool IsDraft,
    bool IsActive,
    int SortOrder,
    DateTimeOffset UpdatedAtUtc);

public sealed record SetupPackageExampleDto(
    string Key,
    string Name,
    string GuestTierLabel,
    string DurationLabel,
    string Description,
    int PriceCents,
    IReadOnlyList<string> Features);

public sealed record SetupAddOnExampleDto(
    string Key,
    string Name,
    string Description,
    string PricingModel,
    int UnitPriceCents);

public sealed record SetupPackagesOverviewDto(
    string VenueName,
    bool CanEdit,
    bool IsPackagesStepComplete,
    bool IsAddOnsStepComplete,
    int RealActivePackageCount,
    int DraftOrSamplePackageCount,
    int RealActiveAddOnCount,
    int DraftOrSampleAddOnCount,
    string FeeDisclosureTitle,
    string FeeDisclosureBody,
    SetupPaymentRulesDto PaymentRules,
    IReadOnlyList<SetupPackageItemDto> Packages,
    IReadOnlyList<SetupAddOnItemDto> AddOns,
    IReadOnlyList<SetupPackageExampleDto> PackageExamples,
    IReadOnlyList<SetupAddOnExampleDto> AddOnExamples);

public sealed record SaveSetupPackageRequest(
    string Name,
    string? GuestTierLabel = null,
    string? DurationLabel = null,
    string? Description = null,
    int? PriceCents = null,
    string? PriceDisplay = null,
    string? Slug = null,
    IReadOnlyList<string>? IncludedSpaces = null,
    IReadOnlyList<string>? Features = null,
    int SortOrder = 0,
    bool IsActive = true,
    bool IsSample = false,
    bool IsDraft = false);

public sealed record SaveSetupAddOnRequest(
    string Name,
    string? Description = null,
    string PricingModel = VendorPricingModels.Flat,
    int UnitPriceCents = 0,
    int SortOrder = 0,
    bool IsActive = true,
    bool IsSample = false,
    bool IsDraft = false);

public sealed record UpdateSetupPaymentRulesRequest(
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent);

public interface ISetupPackagesService
{
    Task<SetupResult<SetupPackagesOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPackageItemDto>> CreatePackageAsync(
        SaveSetupPackageRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPackageItemDto>> UpdatePackageAsync(
        Guid packageId,
        SaveSetupPackageRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPackagesOverviewDto>> DeletePackageAsync(
        Guid packageId,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPaymentRulesDto>> UpdatePaymentRulesAsync(
        UpdateSetupPaymentRulesRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupAddOnItemDto>> CreateAddOnAsync(
        SaveSetupAddOnRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupAddOnItemDto>> UpdateAddOnAsync(
        Guid addOnId,
        SaveSetupAddOnRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPackagesOverviewDto>> DeleteAddOnAsync(
        Guid addOnId,
        CancellationToken cancellationToken = default);
}

public static class SetupPackageExamples
{
    public const string FeeDisclosureTitle =
        "You keep 100% of customer payments — ZeroCoolVenue takes 0% commission";

    public const string FeeDisclosureBody =
        "Your venue is the merchant of record: every package deposit, balance, and add-on payment goes directly into your own Stripe account (standard Stripe card processing fees apply). ZeroCoolVenue never takes split payouts or per-booking commissions—only your separate monthly SaaS subscription.";

    public static readonly IReadOnlyList<SetupPackageExampleDto> Packages =
    [
        new SetupPackageExampleDto(
            Key: "half-day-celebration",
            Name: "Half-Day Celebration",
            GuestTierLabel: "Up to 100 guests",
            DurationLabel: "5 hours",
            Description: "Ideal for bridal showers, milestone birthdays, corporate lunches, and intimate receptions.",
            PriceCents: 220000,
            Features:
            [
                "5 hours total access including setup and cleanup",
                "Round banquet tables and standard chairs included",
                "On-site venue coordinator for arrival and departure"
            ]),
        new SetupPackageExampleDto(
            Key: "full-day-wedding",
            Name: "Full-Day Wedding & Reception",
            GuestTierLabel: "Up to 200 guests",
            DurationLabel: "10 hours",
            Description: "Complete ceremony and reception access with getting-ready suites and flexible layout setup.",
            PriceCents: 550000,
            Features:
            [
                "10 hours exclusive venue access",
                "Ceremony space + main reception hall",
                "Private getting-ready suites included",
                "Tables, chairs, and custom floor-plan setup"
            ]),
        new SetupPackageExampleDto(
            Key: "weekend-buyout",
            Name: "Full Weekend Experience",
            GuestTierLabel: "Up to 250 guests",
            DurationLabel: "Fri–Sun",
            Description: "Stress-free rehearsal dinner, full wedding day, and Sunday morning teardown.",
            PriceCents: 850000,
            Features:
            [
                "Friday afternoon rehearsal access",
                "All-day Saturday exclusive venue rental",
                "Sunday morning vendor pickup window",
                "Priority rehearsal and walk-through scheduling"
            ])
    ];

    public static readonly IReadOnlyList<SetupAddOnExampleDto> AddOns =
    [
        new SetupAddOnExampleDto(
            Key: "extra-hour",
            Name: "Additional Event Hour",
            Description: "Extend your venue rental past standard package hours.",
            PricingModel: VendorPricingModels.PerHour,
            UnitPriceCents: 30000),
        new SetupAddOnExampleDto(
            Key: "linens-tableware",
            Name: "Floor-Length Linens & Table Settings",
            Description: "Venue-owned white or ivory linens, napkins, and table setup.",
            PricingModel: VendorPricingModels.Flat,
            UnitPriceCents: 45000),
        new SetupAddOnExampleDto(
            Key: "lighting-av",
            Name: "In-House Uplighting & Wireless Mic System",
            Description: "Built-in architectural uplighting, speakers, and two wireless microphones.",
            PricingModel: VendorPricingModels.Flat,
            UnitPriceCents: 35000),
        new SetupAddOnExampleDto(
            Key: "extra-seating",
            Name: "Additional Guest Seating & Place Settings",
            Description: "Add extra guests beyond your base package tier.",
            PricingModel: VendorPricingModels.PerGuest,
            UnitPriceCents: 1500)
    ];
}
