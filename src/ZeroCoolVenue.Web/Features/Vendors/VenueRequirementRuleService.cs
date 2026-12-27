using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed class VenueRequirementRuleService : IVenueRequirementRuleService
{
    public const string LegalComplianceDisclaimer =
        "Notice: Requirement rules and license/document tracking support venue policy administration only and do not certify legal or insurance compliance. Review all venue rules with your attorney and insurance provider before launch.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> AllowedTriggers = new(StringComparer.Ordinal)
    {
        RequirementRuleTriggerTypes.CategorySelected,
        RequirementRuleTriggerTypes.GuestCountExceeds,
        RequirementRuleTriggerTypes.Always
    };

    private static readonly HashSet<string> AllowedRequirements = new(StringComparer.Ordinal)
    {
        RequirementRuleRequirementTypes.RequireCategory,
        RequirementRuleRequirementTypes.RequireDocument,
        RequirementRuleRequirementTypes.RequireAttestation
    };

    private static readonly HashSet<string> AllowedSeverities = new(StringComparer.Ordinal)
    {
        RequirementRuleSeverities.HardBlock,
        RequirementRuleSeverities.Deadline
    };

    private static readonly HashSet<string> AllowedCategories = new(VendorCategories.All, StringComparer.Ordinal);

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _timeProvider;

    public VenueRequirementRuleService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _timeProvider = timeProvider;
    }

    public async Task<VendorResult<IReadOnlyList<VenueRequirementRuleDto>>> GetRulesAsync(
        bool includeInactive = true,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<IReadOnlyList<VenueRequirementRuleDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        IQueryable<VenueRequirementRule> query = dbContext.VenueRequirementRules.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(r => r.IsActive);
        }

        var items = await query.ToListAsync(cancellationToken);
        var ordered = items
            .OrderByDescending(r => r.IsActive)
            .ThenBy(r => r.Severity)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(MapRule)
            .ToList();

        return VendorResult.Ok<IReadOnlyList<VenueRequirementRuleDto>>(ordered);
    }

    public async Task<VendorResult<VenueRequirementRuleDto>> CreateRuleAsync(
        UpsertVenueRequirementRuleRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validationError = ValidateRuleRequest(request);
        if (validationError is not null)
        {
            return VendorResult.Fail<VenueRequirementRuleDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<VenueRequirementRuleDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var now = _timeProvider.GetUtcNow();
        var rule = new VenueRequirementRule
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId!.Value,
            Name = request.Name.Trim(),
            Description = NormalizeOptional(request.Description, 1000),
            TriggerType = request.TriggerType.Trim(),
            TriggerCategory = NormalizeOptional(request.TriggerCategory, 40),
            TriggerGuestCountThreshold = request.TriggerGuestCountThreshold,
            RequirementType = request.RequirementType.Trim(),
            RequiredCategory = NormalizeOptional(request.RequiredCategory, 40),
            RequiredDocumentType = NormalizeOptional(request.RequiredDocumentType, 60),
            AttestationText = NormalizeOptional(request.AttestationText, 500),
            Severity = request.Severity.Trim(),
            DeadlineDaysBeforeEvent = request.DeadlineDaysBeforeEvent,
            QuantityPerGuests = request.QuantityPerGuests,
            MinimumQuantity = Math.Max(1, request.MinimumQuantity),
            RuleVersion = 1,
            IsActive = request.IsActive,
            IsSeedTemplate = false,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        dbContext.VenueRequirementRules.Add(rule);
        await dbContext.SaveChangesAsync(cancellationToken);

        return VendorResult.Ok(MapRule(rule), StatusCodes.Status201Created);
    }

    public async Task<VendorResult<VenueRequirementRuleDto>> UpdateRuleAsync(
        Guid ruleId,
        UpsertVenueRequirementRuleRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validationError = ValidateRuleRequest(request);
        if (validationError is not null)
        {
            return VendorResult.Fail<VenueRequirementRuleDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<VenueRequirementRuleDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var rule = await dbContext.VenueRequirementRules.FirstOrDefaultAsync(r => r.Id == ruleId, cancellationToken);
        if (rule is null)
        {
            return VendorResult.Fail<VenueRequirementRuleDto>(
                StatusCodes.Status404NotFound,
                "Requirement rule not found for this venue.");
        }

        rule.Name = request.Name.Trim();
        rule.Description = NormalizeOptional(request.Description, 1000);
        rule.TriggerType = request.TriggerType.Trim();
        rule.TriggerCategory = NormalizeOptional(request.TriggerCategory, 40);
        rule.TriggerGuestCountThreshold = request.TriggerGuestCountThreshold;
        rule.RequirementType = request.RequirementType.Trim();
        rule.RequiredCategory = NormalizeOptional(request.RequiredCategory, 40);
        rule.RequiredDocumentType = NormalizeOptional(request.RequiredDocumentType, 60);
        rule.AttestationText = NormalizeOptional(request.AttestationText, 500);
        rule.Severity = request.Severity.Trim();
        rule.DeadlineDaysBeforeEvent = request.DeadlineDaysBeforeEvent;
        rule.QuantityPerGuests = request.QuantityPerGuests;
        rule.MinimumQuantity = Math.Max(1, request.MinimumQuantity);
        rule.IsActive = request.IsActive;
        rule.RuleVersion += 1;
        rule.UpdatedAtUtc = _timeProvider.GetUtcNow();

        await dbContext.SaveChangesAsync(cancellationToken);
        return VendorResult.Ok(MapRule(rule));
    }

    public async Task<VendorResult<VenueRequirementRuleDto>> SetRuleActiveAsync(
        Guid ruleId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<VenueRequirementRuleDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var rule = await dbContext.VenueRequirementRules.FirstOrDefaultAsync(r => r.Id == ruleId, cancellationToken);
        if (rule is null)
        {
            return VendorResult.Fail<VenueRequirementRuleDto>(
                StatusCodes.Status404NotFound,
                "Requirement rule not found for this venue.");
        }

        rule.IsActive = isActive;
        rule.RuleVersion += 1;
        rule.UpdatedAtUtc = _timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken);

        return VendorResult.Ok(MapRule(rule));
    }

    public async Task<VendorResult<IReadOnlyList<VenueRequirementRuleDto>>> SeedOklahomaAlcoholTemplateAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<IReadOnlyList<VenueRequirementRuleDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var existingNames = (await dbContext.VenueRequirementRules
            .AsNoTracking()
            .Select(r => r.Name)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = _timeProvider.GetUtcNow();
        var seedRules = new List<VenueRequirementRule>
        {
            new()
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Name = "Alcohol Service — Licensed Bartender Required",
                Description = "Seed template aligned with Oklahoma's Marissa Murrow Act (ABLE Event Bartender License, effective July 1, 2026). Tracks venue rules and vendor licenses only; does not certify legal compliance.",
                TriggerType = RequirementRuleTriggerTypes.CategorySelected,
                TriggerCategory = VendorCategories.Bartending,
                RequirementType = RequirementRuleRequirementTypes.RequireCategory,
                RequiredCategory = VendorCategories.Bartending,
                Severity = RequirementRuleSeverities.HardBlock,
                QuantityPerGuests = 100,
                MinimumQuantity = 1,
                RuleVersion = 1,
                IsActive = true,
                IsSeedTemplate = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new()
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Name = "Alcohol Service — Event Security Required",
                Description = "Venue-policy and insurance-driven security staffing requirement (1 officer per 75 guests, minimum 1) whenever alcohol service is included. Not state law; confirm ratio with your insurer.",
                TriggerType = RequirementRuleTriggerTypes.CategorySelected,
                TriggerCategory = VendorCategories.Bartending,
                RequirementType = RequirementRuleRequirementTypes.RequireCategory,
                RequiredCategory = VendorCategories.Security,
                Severity = RequirementRuleSeverities.HardBlock,
                QuantityPerGuests = 75,
                MinimumQuantity = 1,
                RuleVersion = 1,
                IsActive = true,
                IsSeedTemplate = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new()
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Name = "Alcohol Service — Certificate of Insurance (COI) on File",
                Description = "Requires a venue-verified Certificate of Insurance valid through the event date by 14 days prior to the event. Software tracks documents only and does not certify insurance coverage.",
                TriggerType = RequirementRuleTriggerTypes.CategorySelected,
                TriggerCategory = VendorCategories.Bartending,
                RequirementType = RequirementRuleRequirementTypes.RequireDocument,
                RequiredDocumentType = VendorDocumentTypes.CertificateOfInsurance,
                Severity = RequirementRuleSeverities.Deadline,
                DeadlineDaysBeforeEvent = 14,
                MinimumQuantity = 1,
                RuleVersion = 1,
                IsActive = true,
                IsSeedTemplate = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            }
        };

        foreach (var candidate in seedRules)
        {
            if (!existingNames.Contains(candidate.Name))
            {
                dbContext.VenueRequirementRules.Add(candidate);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var allRules = await dbContext.VenueRequirementRules
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return VendorResult.Ok<IReadOnlyList<VenueRequirementRuleDto>>(
            allRules.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(MapRule).ToList());
    }

    public async Task<VendorResult<RulesEvaluationResponse>> EvaluateCheckoutAsync(
        EvaluateCheckoutRulesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<RulesEvaluationResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var activeRules = (await dbContext.VenueRequirementRules
            .AsNoTracking()
            .Where(r => r.IsActive)
            .ToListAsync(cancellationToken))
            .Select(MapRule)
            .ToList();

        var vendorIds = request.SelectedLegs.Select(l => l.VenueVendorId).Distinct().ToList();
        var verifiedDocs = vendorIds.Count == 0
            ? []
            : await dbContext.VendorDocuments
                .AsNoTracking()
                .Where(d => vendorIds.Contains(d.VenueVendorId) && d.VerificationStatus == VendorDocumentStatuses.Verified)
                .Select(d => new VerifiedVendorDocumentSnapshot(d.VenueVendorId, d.DocumentType, d.ExpiresOn))
                .ToListAsync(cancellationToken);

        var acceptedSet = request.AcceptedAttestationRuleIds?.ToHashSet() ?? [];
        var evaluation = VenueRequirementRuleEvaluator.Evaluate(
            activeRules,
            request.EventDate,
            request.GuestCount,
            request.IncludesAlcoholService,
            request.SelectedLegs,
            historicalCategories: null,
            verifiedDocuments: verifiedDocs,
            acceptedAttestationRuleIds: acceptedSet,
            waivedRuleIds: null);

        return VendorResult.Ok(evaluation);
    }

    public async Task<VendorResult<ReservationComplianceReportDto>> EvaluateReservationAsync(
        Guid reservationId,
        bool persistStatus = true,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<ReservationComplianceReportDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var reservation = await dbContext.EventReservations
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

        if (reservation is null)
        {
            return VendorResult.Fail<ReservationComplianceReportDto>(
                StatusCodes.Status404NotFound,
                "Event reservation not found for this venue.");
        }

        var activeRules = (await dbContext.VenueRequirementRules
            .AsNoTracking()
            .Where(r => r.IsActive)
            .ToListAsync(cancellationToken))
            .Select(MapRule)
            .ToList();

        var allLegs = await dbContext.ReservationVendorLegs
            .AsNoTracking()
            .Where(l => l.ReservationId == reservationId)
            .ToListAsync(cancellationToken);

        var activeLegs = allLegs
            .Where(l =>
                string.Equals(l.LegStatus, VendorLegStatuses.PendingVendorConfirmation, StringComparison.Ordinal)
                || string.Equals(l.LegStatus, VendorLegStatuses.Confirmed, StringComparison.Ordinal))
            .Select(l => new CheckoutRuleLegCandidate(l.VenueVendorId, l.CategorySnapshot, Math.Max(1, l.Quantity)))
            .ToList();

        var historicalCategories = allLegs
            .Select(l => l.CategorySnapshot)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var activeVendorIds = activeLegs.Select(l => l.VenueVendorId).Distinct().ToList();
        var verifiedDocs = activeVendorIds.Count == 0
            ? []
            : await dbContext.VendorDocuments
                .AsNoTracking()
                .Where(d => activeVendorIds.Contains(d.VenueVendorId) && d.VerificationStatus == VendorDocumentStatuses.Verified)
                .Select(d => new VerifiedVendorDocumentSnapshot(d.VenueVendorId, d.DocumentType, d.ExpiresOn))
                .ToListAsync(cancellationToken);

        var waivers = await dbContext.ReservationRequirementWaivers
            .AsNoTracking()
            .Include(w => w.Rule)
            .Where(w => w.ReservationId == reservationId)
            .ToListAsync(cancellationToken);

        var waivedIds = waivers.Select(w => w.RuleId).ToHashSet();
        var storedAcks = ParseStoredAcknowledgments(reservation.RuleAcknowledgmentsJson);

        var evaluation = VenueRequirementRuleEvaluator.Evaluate(
            activeRules,
            reservation.EventDate,
            reservation.GuestCount,
            storedAcks.IncludesAlcoholService,
            activeLegs,
            historicalCategories,
            verifiedDocs,
            storedAcks.AcceptedAttestationRuleIds.ToHashSet(),
            waivedIds);

        if (persistStatus)
        {
            reservation.ComplianceStatus = evaluation.OverallComplianceStatus;
            reservation.ComplianceSummary = evaluation.Summary;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var waiverDtos = waivers
            .OrderByDescending(w => w.WaivedAtUtc)
            .Select(w => new ReservationRequirementWaiverDto(
                w.Id,
                w.ReservationId,
                w.RuleId,
                w.Rule?.Name ?? "Rule",
                w.WaivedByUserId,
                w.WaivedByName,
                w.Reason,
                w.WaivedAtUtc))
            .ToList();

        return VendorResult.Ok(new ReservationComplianceReportDto(
            reservation.Id,
            reservation.EventDate,
            reservation.AcceptedRuleSetVersion,
            evaluation.OverallComplianceStatus,
            evaluation.Summary,
            evaluation,
            waiverDtos));
    }

    public async Task<VendorResult<ReservationComplianceReportDto>> WaiveRuleForReservationAsync(
        Guid reservationId,
        WaiveRequirementRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.RuleId == Guid.Empty)
        {
            return VendorResult.Fail<ReservationComplianceReportDto>(
                StatusCodes.Status400BadRequest,
                "RuleId is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length < 3 || request.Reason.Trim().Length > 1000)
        {
            return VendorResult.Fail<ReservationComplianceReportDto>(
                StatusCodes.Status400BadRequest,
                "A waiver reason between 3 and 1000 characters is required.");
        }

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            if (!await HasActiveTenantAsync(dbContext, cancellationToken))
            {
                return VendorResult.Fail<ReservationComplianceReportDto>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var reservationExists = await dbContext.EventReservations
                .AsNoTracking()
                .AnyAsync(r => r.Id == reservationId, cancellationToken);
            if (!reservationExists)
            {
                return VendorResult.Fail<ReservationComplianceReportDto>(
                    StatusCodes.Status404NotFound,
                    "Event reservation not found for this venue.");
            }

            var ruleExists = await dbContext.VenueRequirementRules
                .AsNoTracking()
                .AnyAsync(r => r.Id == request.RuleId, cancellationToken);
            if (!ruleExists)
            {
                return VendorResult.Fail<ReservationComplianceReportDto>(
                    StatusCodes.Status404NotFound,
                    "Requirement rule not found for this venue.");
            }

            var waiver = new ReservationRequirementWaiver
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantContext.TenantId!.Value,
                ReservationId = reservationId,
                RuleId = request.RuleId,
                WaivedByUserId = _currentUserService.UserId ?? Guid.Empty,
                WaivedByName = _currentUserService.FullName ?? _currentUserService.Email ?? "Venue Admin",
                Reason = request.Reason.Trim(),
                WaivedAtUtc = _timeProvider.GetUtcNow()
            };

            dbContext.ReservationRequirementWaivers.Add(waiver);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await EvaluateReservationAsync(reservationId, persistStatus: true, cancellationToken);
    }

    public static StoredRuleAcknowledgments ParseStoredAcknowledgments(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || string.Equals(json.Trim(), "[]", StringComparison.Ordinal))
        {
            return new StoredRuleAcknowledgments(false, [], default);
        }

        try
        {
            return JsonSerializer.Deserialize<StoredRuleAcknowledgments>(json, JsonOptions)
                ?? new StoredRuleAcknowledgments(false, [], default);
        }
        catch (JsonException)
        {
            return new StoredRuleAcknowledgments(false, [], default);
        }
    }

    private async Task<bool> HasActiveTenantAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return false;
        }

        var tenantId = _tenantContext.TenantId.Value;
        return await dbContext.Tenants.AsNoTracking().AnyAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
    }

    private static string? ValidateRuleRequest(UpsertVenueRequirementRuleRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length < 2 || request.Name.Trim().Length > 150)
        {
            return "Rule name must be between 2 and 150 characters.";
        }

        if (!AllowedTriggers.Contains(request.TriggerType?.Trim() ?? string.Empty))
        {
            return "TriggerType must be CategorySelected, GuestCountExceeds, or Always.";
        }

        if (!AllowedRequirements.Contains(request.RequirementType?.Trim() ?? string.Empty))
        {
            return "RequirementType must be RequireCategory, RequireDocument, or RequireAttestation.";
        }

        if (!AllowedSeverities.Contains(request.Severity?.Trim() ?? string.Empty))
        {
            return "Severity must be HardBlock or Deadline.";
        }

        if (string.Equals(request.TriggerType, RequirementRuleTriggerTypes.CategorySelected, StringComparison.Ordinal)
            && !AllowedCategories.Contains(request.TriggerCategory?.Trim() ?? string.Empty))
        {
            return "TriggerCategory must be a valid vendor category when TriggerType is CategorySelected.";
        }

        if (string.Equals(request.TriggerType, RequirementRuleTriggerTypes.GuestCountExceeds, StringComparison.Ordinal)
            && request.TriggerGuestCountThreshold is not (> 0 and <= 10000))
        {
            return "TriggerGuestCountThreshold must be between 1 and 10,000 when TriggerType is GuestCountExceeds.";
        }

        if (string.Equals(request.RequirementType, RequirementRuleRequirementTypes.RequireCategory, StringComparison.Ordinal)
            && !AllowedCategories.Contains(request.RequiredCategory?.Trim() ?? string.Empty))
        {
            return "RequiredCategory must be a valid vendor category when RequirementType is RequireCategory.";
        }

        if (string.Equals(request.RequirementType, RequirementRuleRequirementTypes.RequireDocument, StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(request.RequiredDocumentType))
        {
            return "RequiredDocumentType is required when RequirementType is RequireDocument.";
        }

        if (string.Equals(request.RequirementType, RequirementRuleRequirementTypes.RequireAttestation, StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(request.AttestationText))
        {
            return "AttestationText is required when RequirementType is RequireAttestation.";
        }

        if (request.MinimumQuantity is < 1 or > 100)
        {
            return "MinimumQuantity must be between 1 and 100.";
        }

        if (request.QuantityPerGuests is < 1 or > 5000)
        {
            return "QuantityPerGuests must be between 1 and 5,000.";
        }

        if (request.DeadlineDaysBeforeEvent is < 0 or > 365)
        {
            return "DeadlineDaysBeforeEvent must be between 0 and 365.";
        }

        return null;
    }

    private static VenueRequirementRuleDto MapRule(VenueRequirementRule r) =>
        new(
            r.Id,
            r.Name,
            r.Description,
            r.TriggerType,
            r.TriggerCategory,
            r.TriggerGuestCountThreshold,
            r.RequirementType,
            r.RequiredCategory,
            r.RequiredDocumentType,
            r.AttestationText,
            r.Severity,
            r.DeadlineDaysBeforeEvent,
            r.QuantityPerGuests,
            r.MinimumQuantity,
            r.RuleVersion,
            r.IsActive,
            r.IsSeedTemplate,
            r.CreatedAtUtc,
            r.UpdatedAtUtc);

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
