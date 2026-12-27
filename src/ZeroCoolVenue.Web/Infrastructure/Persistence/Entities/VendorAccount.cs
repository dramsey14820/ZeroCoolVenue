namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

/// <summary>
/// Platform-level vendor business/login identity. Intentionally not ITenantEntity so one vendor login
/// can be invited and independently approved at multiple venues over time.
/// </summary>
public sealed class VendorAccount
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? WebsiteUrl { get; set; }
    public string? Description { get; set; }
    public string? LogoUrl { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public ApplicationUser? User { get; set; }
    public ICollection<VenueVendor> VenueVendors { get; init; } = [];
}
