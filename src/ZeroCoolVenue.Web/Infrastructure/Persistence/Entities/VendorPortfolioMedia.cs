namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

/// <summary>
/// Portfolio photo or video owned by a platform-level VendorAccount across the Open Vendor Marketplace.
/// </summary>
public sealed class VendorPortfolioMedia
{
    public Guid Id { get; set; }
    public Guid VendorAccountId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Caption { get; set; }
    public string MediaKind { get; set; } = "Image";
    public string StorageProvider { get; set; } = "LocalDisk";
    public string StorageKey { get; set; } = string.Empty;
    public string PublicUrl { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public int SortOrder { get; set; }
    public bool IsCover { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public VendorAccount? VendorAccount { get; set; }
}
