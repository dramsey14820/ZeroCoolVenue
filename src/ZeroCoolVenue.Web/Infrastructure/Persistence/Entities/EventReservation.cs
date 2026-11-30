using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class EventReservation : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid LeadId { get; set; }
    public Guid? CustomerUserId { get; set; }
    public DateOnly EventDate { get; set; }
    public string SelectedSpaceIdsJson { get; set; } = "[]";
    public Guid? PackageId { get; set; }
    public string PackageName { get; set; } = string.Empty;
    public string SelectedOptionsJson { get; set; } = "[]";
    public string Status { get; set; } = string.Empty;
    public int TotalContractCents { get; set; }
    public int DepositPaidCents { get; set; }
    public DateOnly? BalanceDueDate { get; set; }
    public string? ExternalCalendarEventId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public Lead? Lead { get; set; }
    public EventPackage? Package { get; set; }
    public ApplicationUser? CustomerUser { get; set; }
}
