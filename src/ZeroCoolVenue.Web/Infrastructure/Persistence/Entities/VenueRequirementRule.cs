using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VenueRequirementRule : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string TriggerType { get; set; } = RequirementRuleTriggerTypes.CategorySelected;
    public string? TriggerCategory { get; set; }
    public int? TriggerGuestCountThreshold { get; set; }
    public string RequirementType { get; set; } = RequirementRuleRequirementTypes.RequireCategory;
    public string? RequiredCategory { get; set; }
    public string? RequiredDocumentType { get; set; }
    public string? AttestationText { get; set; }
    public string Severity { get; set; } = RequirementRuleSeverities.HardBlock;
    public int? DeadlineDaysBeforeEvent { get; set; }
    public int? QuantityPerGuests { get; set; }
    public int MinimumQuantity { get; set; } = 1;
    public int RuleVersion { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public bool IsSeedTemplate { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
}
