using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class ContentTranslation : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string CultureCode { get; set; } = string.Empty;
    public string DraftPayloadJson { get; set; } = "{}";
    public string? PublishedPayloadJson { get; set; }
    public bool IsStale { get; set; }
    public DateTimeOffset? SourceUpdatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
}
