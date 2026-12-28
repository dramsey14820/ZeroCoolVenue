using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class ContractTemplate : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public int VersionNumber { get; set; } = 1;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/pdf";
    public string StorageProvider { get; set; } = "LocalDisk";
    public string StorageKey { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public Guid? UploadedByUserId { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; }
    public Guid? SupersededByTemplateId { get; set; }
    public bool IsCurrent { get; set; } = true;

    public Tenant Tenant { get; set; } = null!;
}
