using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class GalleryMedia : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string MediaType { get; set; } = "Image";
    public string StorageProvider { get; set; } = "LocalDisk";
    public string StorageKey { get; set; } = string.Empty;
    public string PublicUrl { get; set; } = string.Empty;
    public string? ThumbnailUrl { get; set; }
    public string AltText { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsPublished { get; set; } = true;
    public string UsageScope { get; set; } = "Gallery";
    public string? VideoProvider { get; set; }
    public string? EmbedUrl { get; set; }
    public string? PosterStorageKey { get; set; }
    public bool IsSample { get; set; }
    public DateTimeOffset? StockConfirmedAtUtc { get; set; }
    public Guid? StockConfirmedByUserId { get; set; }
    public string? MediaSlot { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
}
