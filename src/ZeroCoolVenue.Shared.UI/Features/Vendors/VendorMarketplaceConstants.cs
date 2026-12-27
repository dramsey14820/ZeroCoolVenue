namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public static class VendorCategories
{
    public const string Catering = "Catering";
    public const string Bartending = "Bartending";
    public const string Security = "Security";
    public const string Decorating = "Decorating";
    public const string Rentals = "Rentals";
    public const string Retail = "Retail";
    public const string Other = "Other";

    public static IReadOnlyList<string> All { get; } =
    [
        Catering,
        Bartending,
        Security,
        Decorating,
        Rentals,
        Retail,
        Other
    ];
}

public static class VenueVendorApprovalStatuses
{
    public const string Invited = "Invited";
    public const string PendingSetup = "PendingSetup";
    public const string Approved = "Approved";
    public const string Suspended = "Suspended";
    public const string Removed = "Removed";
}

public static class VendorInviteStatuses
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Expired = "Expired";
    public const string Revoked = "Revoked";
}

public static class VendorPricingModels
{
    public const string Flat = "Flat";
    public const string PerHour = "PerHour";
    public const string PerGuest = "PerGuest";
    public const string Quantity = "Quantity";
}

public static class VendorLegStatuses
{
    public const string PendingVendorConfirmation = "PendingVendorConfirmation";
    public const string Confirmed = "Confirmed";
    public const string Declined = "Declined";
    public const string Expired = "Expired";
    public const string Cancelled = "Cancelled";
}

public static class ReservationComplianceStatuses
{
    public const string NotApplicable = "NotApplicable";
    public const string Compliant = "Compliant";
    public const string ActionRequired = "ActionRequired";
    public const string NonCompliant = "NonCompliant";
    public const string Waived = "Waived";
}

public static class RequirementRuleTriggerTypes
{
    public const string CategorySelected = "CategorySelected";
    public const string GuestCountExceeds = "GuestCountExceeds";
    public const string Always = "Always";
}

public static class RequirementRuleRequirementTypes
{
    public const string RequireCategory = "RequireCategory";
    public const string RequireDocument = "RequireDocument";
    public const string RequireAttestation = "RequireAttestation";
}

public static class RequirementRuleSeverities
{
    public const string HardBlock = "HardBlock";
    public const string Deadline = "Deadline";
}

public static class VendorDocumentTypes
{
    public const string CertificateOfInsurance = "CertificateOfInsurance";
    public const string LiquorLiability = "LiquorLiability";
    public const string BartenderLicense = "BartenderLicense";
    public const string OtherLicense = "OtherLicense";
}

public static class VendorDocumentStatuses
{
    public const string Missing = "Missing";
    public const string Uploaded = "Uploaded";
    public const string Verified = "Verified";
    public const string Rejected = "Rejected";
    public const string Expired = "Expired";
}

public static class VendorCredentialScopes
{
    public const string Company = "Company";
    public const string NamedIndividual = "NamedIndividual";
}

public static class SettlementEntryTypes
{
    public const string LegCharge = "LegCharge";
    public const string LegRefund = "LegRefund";
    public const string FinalCountAdjustment = "FinalCountAdjustment";
    public const string ManualAdjustment = "ManualAdjustment";
}

/// <summary>
/// Configurable partial-failure policy seam (Default to confirm #1).
/// </summary>
public static class PartialFailurePolicies
{
    public const string VenueConfirmedVendorLegsPending = "VenueConfirmedVendorLegsPending";
    public const string HoldAllUntilConfirmed = "HoldAllUntilConfirmed";
}

/// <summary>
/// Configurable credential policy seam (Default to confirm #2).
/// </summary>
public static class CredentialPolicyModes
{
    public const string CompanyAndNamedIndividual = "CompanyAndNamedIndividual";
    public const string CompanyOnly = "CompanyOnly";
}

/// <summary>
/// Configurable per-leg cancellation policy template (Default to confirm #3).
/// Seed default: &gt;30 days = 100%, 14-30 days = 50%, &lt;14 days = 0%; vendor-initiated decline/cancel always 100%.
/// </summary>
public sealed record VendorCancellationPolicyTemplate(
    int FullRefundMinDaysBeforeEvent = 30,
    int PartialRefundMinDaysBeforeEvent = 14,
    int PartialRefundPercent = 50,
    int InsideWindowRefundPercent = 0,
    bool VendorInitiatedAlwaysFullRefund = true);

/// <summary>
/// Platform defaults for Curated Vendor Marketplace policy seams; venues can override via Tenant.VendorPolicyJson.
/// </summary>
public sealed class VendorMarketplacePolicyOptions
{
    public const string SectionName = "VendorMarketplace";

    public string PartialFailurePolicy { get; set; } = PartialFailurePolicies.VenueConfirmedVendorLegsPending;
    public int VendorConfirmationHoldHours { get; set; } = 48;
    public string CredentialPolicyMode { get; set; } = CredentialPolicyModes.CompanyAndNamedIndividual;
    public VendorCancellationPolicyTemplate DefaultCancellationPolicy { get; set; } = new();
    public int[] DocumentReminderDaysBeforeEvent { get; set; } = [45, 30, 14, 7];
    public int DefaultFinalCountDeadlineDaysBeforeEvent { get; set; } = 14;
    public string? PrivateDocumentRootPath { get; set; }
}
