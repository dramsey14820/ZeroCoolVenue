using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class ReviewPhoto : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ReviewId { get; set; }
    public string StorageProvider { get; set; } = "LocalDisk";
    public string StorageKey { get; set; } = string.Empty;
    public string? ThumbnailStorageKey { get; set; }
    public string PublicUrl { get; set; } = string.Empty;
    public string? ThumbnailUrl { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public int SortOrder { get; set; }
    public bool ExifStripped { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public Review? Review { get; set; }
}
