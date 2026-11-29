namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public interface ITenantEntity
{
    Guid TenantId { get; set; }
}
