namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public sealed record VenueRequirementRuleDto(
    Guid Id,
    string Name,
    string? Description,
    string TriggerType,
    string? TriggerCategory,
    int? TriggerGuestCountThreshold,
    string RequirementType,
    string? RequiredCategory,
    string? RequiredDocumentType,
    string? AttestationText,
    string Severity,
    int? DeadlineDaysBeforeEvent,
    int? QuantityPerGuests,
    int MinimumQuantity,
    int RuleVersion,
    bool IsActive,
    bool IsSeedTemplate,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertVenueRequirementRuleRequest(
    string Name,
    string? Description,
    string TriggerType,
    string? TriggerCategory,
    int? TriggerGuestCountThreshold,
    string RequirementType,
    string? RequiredCategory,
    string? RequiredDocumentType,
    string? AttestationText,
    string Severity,
    int? DeadlineDaysBeforeEvent,
    int? QuantityPerGuests,
    int MinimumQuantity = 1,
    bool IsActive = true);

public sealed record EvaluateCheckoutRulesRequest(
    DateOnly EventDate,
    int? GuestCount,
    bool IncludesAlcoholService,
    IReadOnlyList<CheckoutRuleLegCandidate> SelectedLegs,
    IReadOnlyList<Guid>? AcceptedAttestationRuleIds = null);

public sealed record CheckoutRuleLegCandidate(
    Guid VenueVendorId,
    string Category,
    int Quantity);

public sealed record VerifiedVendorDocumentSnapshot(
    Guid VenueVendorId,
    string DocumentType,
    DateOnly? ExpiresOn);

public sealed record EvaluatedRuleItemDto(
    Guid RuleId,
    string RuleName,
    string? Description,
    string RequirementType,
    string Severity,
    string? RequiredCategory,
    string? RequiredDocumentType,
    string? AttestationText,
    int RequiredQuantity,
    int CurrentQuantity,
    DateOnly? DeadlineDate,
    bool IsSatisfied,
    bool IsWaived,
    bool IsHardBlocked,
    string Message);

public sealed record RulesEvaluationResponse(
    int RuleSetVersion,
    string OverallComplianceStatus,
    bool HasHardBlock,
    string? Summary,
    IReadOnlyList<EvaluatedRuleItemDto> Items);

public sealed record ReservationRequirementWaiverDto(
    Guid Id,
    Guid ReservationId,
    Guid RuleId,
    string RuleName,
    Guid WaivedByUserId,
    string WaivedByName,
    string Reason,
    DateTimeOffset WaivedAtUtc);

public sealed record WaiveRequirementRequest(
    Guid RuleId,
    string Reason);

public sealed record ReservationComplianceReportDto(
    Guid ReservationId,
    DateOnly EventDate,
    int? AcceptedRuleSetVersion,
    string ComplianceStatus,
    string? ComplianceSummary,
    RulesEvaluationResponse Evaluation,
    IReadOnlyList<ReservationRequirementWaiverDto> Waivers);

public sealed record StoredRuleAcknowledgments(
    bool IncludesAlcoholService,
    IReadOnlyList<Guid> AcceptedAttestationRuleIds,
    DateTimeOffset RecordedAtUtc);

public static class VenueRequirementRuleEvaluator
{
    public static RulesEvaluationResponse Evaluate(
        IReadOnlyList<VenueRequirementRuleDto> activeRules,
        DateOnly eventDate,
        int? guestCount,
        bool includesAlcoholService,
        IReadOnlyList<CheckoutRuleLegCandidate> activeLegs,
        IReadOnlySet<string>? historicalCategories = null,
        IReadOnlyList<VerifiedVendorDocumentSnapshot>? verifiedDocuments = null,
        IReadOnlySet<Guid>? acceptedAttestationRuleIds = null,
        IReadOnlySet<Guid>? waivedRuleIds = null)
    {
        ArgumentNullException.ThrowIfNull(activeRules);
        ArgumentNullException.ThrowIfNull(activeLegs);

        var enabledRules = activeRules.Where(r => r.IsActive).ToList();
        if (enabledRules.Count == 0)
        {
            return new RulesEvaluationResponse(
                RuleSetVersion: 0,
                OverallComplianceStatus: ReservationComplianceStatuses.NotApplicable,
                HasHardBlock: false,
                Summary: null,
                Items: []);
        }

        var ruleSetVersion = enabledRules.Sum(r => Math.Max(1, r.RuleVersion));
        var effectiveGuestCount = Math.Max(0, guestCount ?? 0);
        var activeCategories = activeLegs.Select(l => l.Category).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var docs = verifiedDocuments ?? [];
        var acceptedAttestations = acceptedAttestationRuleIds ?? new HashSet<Guid>();
        var waivers = waivedRuleIds ?? new HashSet<Guid>();

        var evaluatedItems = new List<EvaluatedRuleItemDto>();

        foreach (var rule in enabledRules)
        {
            var isTriggered = IsRuleTriggered(rule, effectiveGuestCount, includesAlcoholService, activeCategories, historicalCategories);
            if (!isTriggered)
            {
                continue;
            }

            var isWaived = waivers.Contains(rule.Id);
            var isHardBlock = string.Equals(rule.Severity, RequirementRuleSeverities.HardBlock, StringComparison.Ordinal);
            DateOnly? deadlineDate = string.Equals(rule.Severity, RequirementRuleSeverities.Deadline, StringComparison.Ordinal)
                ? eventDate.AddDays(-Math.Max(0, rule.DeadlineDaysBeforeEvent ?? 14))
                : null;

            var requiredQty = ComputeRequiredQuantity(rule, effectiveGuestCount);
            var currentQty = 0;
            bool satisfied;
            string message;

            switch (rule.RequirementType)
            {
                case RequirementRuleRequirementTypes.RequireCategory:
                    var reqCat = rule.RequiredCategory ?? string.Empty;
                    currentQty = activeLegs
                        .Where(l => string.Equals(l.Category, reqCat, StringComparison.OrdinalIgnoreCase))
                        .Sum(l => Math.Max(1, l.Quantity));
                    satisfied = isWaived || currentQty >= requiredQty;
                    message = isWaived
                        ? $"{rule.Name}: waived by venue."
                        : satisfied
                            ? $"{rule.Name}: satisfied ({currentQty}/{requiredQty} {reqCat})."
                            : $"{rule.Name}: requires at least {requiredQty} {reqCat} (currently {currentQty}).";
                    break;

                case RequirementRuleRequirementTypes.RequireDocument:
                    var reqDoc = rule.RequiredDocumentType ?? VendorDocumentTypes.CertificateOfInsurance;
                    var relevantVendorIds = ResolveRelevantVendorIds(rule, activeLegs);
                    var validCount = relevantVendorIds.Count(vid =>
                        docs.Any(d =>
                            d.VenueVendorId == vid
                            && string.Equals(d.DocumentType, reqDoc, StringComparison.OrdinalIgnoreCase)
                            && (!d.ExpiresOn.HasValue || d.ExpiresOn.Value >= eventDate)));
                    requiredQty = Math.Max(1, relevantVendorIds.Count);
                    currentQty = validCount;
                    satisfied = isWaived || (relevantVendorIds.Count > 0 && validCount >= relevantVendorIds.Count);
                    message = isWaived
                        ? $"{rule.Name}: waived by venue."
                        : satisfied
                            ? $"{rule.Name}: valid {reqDoc} verified through {eventDate:yyyy-MM-dd}."
                            : deadlineDate.HasValue
                                ? $"{rule.Name}: verified {reqDoc} valid on {eventDate:yyyy-MM-dd} required by {deadlineDate:yyyy-MM-dd}."
                                : $"{rule.Name}: verified {reqDoc} valid on {eventDate:yyyy-MM-dd} is required.";
                    break;

                case RequirementRuleRequirementTypes.RequireAttestation:
                    requiredQty = 1;
                    currentQty = acceptedAttestations.Contains(rule.Id) ? 1 : 0;
                    satisfied = isWaived || currentQty >= 1;
                    message = isWaived
                        ? $"{rule.Name}: waived by venue."
                        : satisfied
                            ? $"{rule.Name}: acknowledgment accepted."
                            : $"{rule.Name}: customer acknowledgment required ({rule.AttestationText}).";
                    break;

                default:
                    satisfied = true;
                    message = $"{rule.Name}: evaluated.";
                    break;
            }

            var blocksNow = isHardBlock && !satisfied && !isWaived;
            evaluatedItems.Add(new EvaluatedRuleItemDto(
                RuleId: rule.Id,
                RuleName: rule.Name,
                Description: rule.Description,
                RequirementType: rule.RequirementType,
                Severity: rule.Severity,
                RequiredCategory: rule.RequiredCategory,
                RequiredDocumentType: rule.RequiredDocumentType,
                AttestationText: rule.AttestationText,
                RequiredQuantity: requiredQty,
                CurrentQuantity: currentQty,
                DeadlineDate: deadlineDate,
                IsSatisfied: satisfied,
                IsWaived: isWaived,
                IsHardBlocked: blocksNow,
                Message: message));
        }

        if (evaluatedItems.Count == 0)
        {
            return new RulesEvaluationResponse(
                RuleSetVersion: ruleSetVersion,
                OverallComplianceStatus: ReservationComplianceStatuses.NotApplicable,
                HasHardBlock: false,
                Summary: null,
                Items: evaluatedItems);
        }

        var hasHardBlock = evaluatedItems.Any(i => i.IsHardBlocked);
        var hasUnsatisfiedDeadline = evaluatedItems.Any(i => !i.IsSatisfied && !i.IsWaived && !i.IsHardBlocked);
        var hasAnyWaiver = evaluatedItems.Any(i => i.IsWaived);

        var overallStatus = hasHardBlock
            ? ReservationComplianceStatuses.NonCompliant
            : hasUnsatisfiedDeadline
                ? ReservationComplianceStatuses.ActionRequired
                : hasAnyWaiver
                    ? ReservationComplianceStatuses.Waived
                    : ReservationComplianceStatuses.Compliant;

        var unmetMessages = evaluatedItems.Where(i => !i.IsSatisfied && !i.IsWaived).Select(i => i.Message).ToList();
        string? summary = unmetMessages.Count > 0 ? string.Join(" | ", unmetMessages) : null;
        if (summary is not null && summary.Length > 500)
        {
            summary = summary[..500];
        }

        return new RulesEvaluationResponse(
            RuleSetVersion: ruleSetVersion,
            OverallComplianceStatus: overallStatus,
            HasHardBlock: hasHardBlock,
            Summary: summary,
            Items: evaluatedItems);
    }

    public static int ComputeRequiredQuantity(VenueRequirementRuleDto rule, int guestCount)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var floor = Math.Max(1, rule.MinimumQuantity);
        if (rule.QuantityPerGuests is > 0 && guestCount > 0)
        {
            var calculated = (int)Math.Ceiling(guestCount / (double)rule.QuantityPerGuests.Value);
            return Math.Max(floor, calculated);
        }

        return floor;
    }

    private static bool IsRuleTriggered(
        VenueRequirementRuleDto rule,
        int guestCount,
        bool includesAlcoholService,
        HashSet<string> activeCategories,
        IReadOnlySet<string>? historicalCategories) =>
        rule.TriggerType switch
        {
            RequirementRuleTriggerTypes.Always => true,
            RequirementRuleTriggerTypes.GuestCountExceeds => rule.TriggerGuestCountThreshold.HasValue
                && guestCount > rule.TriggerGuestCountThreshold.Value,
            RequirementRuleTriggerTypes.CategorySelected => !string.IsNullOrWhiteSpace(rule.TriggerCategory)
                && (activeCategories.Contains(rule.TriggerCategory)
                    || (historicalCategories?.Contains(rule.TriggerCategory) == true)
                    || (includesAlcoholService && string.Equals(rule.TriggerCategory, VendorCategories.Bartending, StringComparison.OrdinalIgnoreCase))),
            _ => false
        };

    private static List<Guid> ResolveRelevantVendorIds(
        VenueRequirementRuleDto rule,
        IReadOnlyList<CheckoutRuleLegCandidate> activeLegs)
    {
        if (string.Equals(rule.TriggerType, RequirementRuleTriggerTypes.CategorySelected, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(rule.TriggerCategory))
        {
            var matching = activeLegs
                .Where(l => string.Equals(l.Category, rule.TriggerCategory, StringComparison.OrdinalIgnoreCase))
                .Select(l => l.VenueVendorId)
                .Distinct()
                .ToList();
            if (matching.Count > 0)
            {
                return matching;
            }
        }

        return activeLegs.Select(l => l.VenueVendorId).Distinct().ToList();
    }
}

public interface IVenueRequirementRuleService
{
    Task<VendorResult<IReadOnlyList<VenueRequirementRuleDto>>> GetRulesAsync(
        bool includeInactive = true,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VenueRequirementRuleDto>> CreateRuleAsync(
        UpsertVenueRequirementRuleRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VenueRequirementRuleDto>> UpdateRuleAsync(
        Guid ruleId,
        UpsertVenueRequirementRuleRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VenueRequirementRuleDto>> SetRuleActiveAsync(
        Guid ruleId,
        bool isActive,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<VenueRequirementRuleDto>>> SeedOklahomaAlcoholTemplateAsync(
        CancellationToken cancellationToken = default);

    Task<VendorResult<RulesEvaluationResponse>> EvaluateCheckoutAsync(
        EvaluateCheckoutRulesRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<ReservationComplianceReportDto>> EvaluateReservationAsync(
        Guid reservationId,
        bool persistStatus = true,
        CancellationToken cancellationToken = default);

    Task<VendorResult<ReservationComplianceReportDto>> WaiveRuleForReservationAsync(
        Guid reservationId,
        WaiveRequirementRequest request,
        CancellationToken cancellationToken = default);
}
