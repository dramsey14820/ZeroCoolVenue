using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class SavedPackageModel : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CustomerUserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly? EventDate { get; set; }
    public string? EventType { get; set; }
    public int GuestCount { get; set; } = 100;
    public decimal EventDurationHours { get; set; } = 5m;
    public bool IncludesAlcoholService { get; set; }
    public Guid? SpaceId { get; set; }
    public string? SpaceName { get; set; }
    public Guid? PackageId { get; set; }
    public string? PackageName { get; set; }
    public int PackagePriceCents { get; set; }
    public string SelectedAddOnsJson { get; set; } = "[]";
    public int AddOnsTotalCents { get; set; }
    public int EstimatedTotalCents { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public ApplicationUser? CustomerUser { get; set; }
}
