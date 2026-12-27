namespace ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

public static class SaasBillingModes
{
    public const string PerVenue = "PerVenue";
    public const string MultiVenueBundle = "MultiVenueBundle";
}

public static class VenueSubscriptionStatuses
{
    public const string Active = "Active";
    public const string Trialing = "Trialing";
    public const string PastDue = "PastDue";
    public const string Lapsed = "Lapsed";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlyList<string> All =
    [
        Active,
        Trialing,
        PastDue,
        Lapsed,
        Cancelled
    ];

    public static bool IsValid(string? status) =>
        !string.IsNullOrWhiteSpace(status) && All.Contains(status.Trim(), StringComparer.Ordinal);
}

public sealed class SaasPlanTierOptions
{
    public string PlanCode { get; set; } = "standard-venue";
    public string DisplayName { get; set; } = "Standard Venue Plan";
    public int MinVenueCount { get; set; } = 1;
    public int? MaxVenueCount { get; set; }
    public int MonthlyPriceCentsPerVenue { get; set; } = 9900;
    public int DiscountPercent { get; set; }
}

/// <summary>
/// Configuration seam for ZeroCoolVenue software/SaaS subscription pricing.
/// Policy default: per-venue subscription at standard rate; bundle tiers can be enabled via configuration
/// without schema or checkout rework. ZeroCoolVenue collects only its software fee — never venue customer funds.
/// </summary>
public sealed class SaasBillingOptions
{
    public const string SectionName = "SaasBilling";

    public string BillingMode { get; set; } = SaasBillingModes.PerVenue;
    public string DefaultPlanCode { get; set; } = "standard-venue";
    public string DefaultProvider { get; set; } = "Stub";
    public string Currency { get; set; } = "usd";
    public bool SuspendTenantOnLapse { get; set; } = true;
    public List<SaasPlanTierOptions> PricingTiers { get; set; } =
    [
        new SaasPlanTierOptions
        {
            PlanCode = "standard-venue",
            DisplayName = "Standard Venue Plan",
            MinVenueCount = 1,
            MaxVenueCount = null,
            MonthlyPriceCentsPerVenue = 9900,
            DiscountPercent = 0
        }
    ];
}

public sealed record SaasPricingQuoteDto(
    string BillingMode,
    string PlanCode,
    string DisplayName,
    int VenueCount,
    int BaseMonthlyPriceCentsPerVenue,
    int DiscountPercent,
    int EffectiveMonthlyPriceCentsPerVenue,
    string Currency);

public sealed record VenueSubscriptionDto(
    Guid Id,
    Guid TenantId,
    Guid? BillingOwnerUserId,
    string BillingMode,
    string PlanCode,
    string Status,
    int MonthlyPriceCents,
    string Currency,
    string Provider,
    string? ExternalSubscriptionId,
    DateTimeOffset CurrentPeriodStartUtc,
    DateTimeOffset CurrentPeriodEndUtc,
    DateTimeOffset? LapsedAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpdateVenueSubscriptionStatusRequest(
    string Status,
    string? PlanCode = null);

public interface ISaasBillingService
{
    SaasPricingQuoteDto QuoteForVenue(int ownerVenueCount, string? requestedPlanCode = null);

    Task<PlatformResult<VenueSubscriptionDto>> StartVenueSubscriptionAsync(
        Guid tenantId,
        Guid? billingOwnerUserId,
        string? planCode = null,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<VenueSubscriptionDto>> GetVenueSubscriptionAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<VenueSubscriptionDto>> UpdateSubscriptionStatusAsync(
        Guid tenantId,
        UpdateVenueSubscriptionStatusRequest request,
        CancellationToken cancellationToken = default);
}
