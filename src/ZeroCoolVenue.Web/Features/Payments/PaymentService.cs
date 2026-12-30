using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Payments;

public sealed partial class PaymentService : IPaymentService
{
    private const string PaymentsJsonSection = "Payments";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly TenantPaymentRules DefaultPaymentRules = new(
        DepositAmountCents: 50000,
        DepositNonRefundable: true,
        BalanceDueDaysBeforeEvent: 30);

    private static readonly HashSet<string> SupportedProviders = new(StringComparer.Ordinal)
    {
        PaymentProviders.Stub,
        PaymentProviders.StripeConnect,
        PaymentProviders.StripeApiKeys
    };

    private static readonly HashSet<string> SupportedPaymentTypes = new(StringComparer.Ordinal)
    {
        PaymentTypes.Deposit,
        PaymentTypes.Balance
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPaymentProviderFactory _providerFactory;
    private readonly INotificationService _notificationService;
    private readonly PaymentOptions _options;
    private readonly VendorMarketplacePolicyOptions _vendorPolicyDefaults;
    private readonly IVendorBookingRequestService? _vendorBookingRequestService;
    private readonly IVenueRequirementRuleService? _requirementRuleService;
    private readonly IVenueMembershipService? _membershipService;
    private readonly IVendorAvailabilityService? _vendorAvailabilityService;
    private readonly ILanguageContext? _languageContext;
    private readonly IEventSheetLifecycleService? _eventSheetLifecycleService;
    private readonly IDataProtector _protector;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PaymentService> _logger;

    public PaymentService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IPaymentProviderFactory providerFactory,
        INotificationService notificationService,
        IOptions<PaymentOptions> options,
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider timeProvider,
        ILogger<PaymentService> logger,
        IOptions<VendorMarketplacePolicyOptions>? vendorPolicyOptions = null,
        IVendorBookingRequestService? vendorBookingRequestService = null,
        IVenueRequirementRuleService? requirementRuleService = null,
        IVenueMembershipService? membershipService = null,
        IVendorAvailabilityService? vendorAvailabilityService = null,
        ILanguageContext? languageContext = null,
        IEventSheetLifecycleService? eventSheetLifecycleService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(providerFactory);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _providerFactory = providerFactory;
        _notificationService = notificationService;
        _options = options.Value;
        _vendorPolicyDefaults = vendorPolicyOptions?.Value ?? new VendorMarketplacePolicyOptions();
        _vendorBookingRequestService = vendorBookingRequestService;
        _requirementRuleService = requirementRuleService;
        _membershipService = membershipService;
        _vendorAvailabilityService = vendorAvailabilityService;
        _languageContext = languageContext;
        _eventSheetLifecycleService = eventSheetLifecycleService;
        _protector = dataProtectionProvider.CreateProtector(PaymentProviderFactory.SecretProtectorPurpose);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<PaymentResult<PublicPaymentPolicyResponse>> GetPublicPolicyAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        if (tenant is null)
        {
            return PaymentResult.Fail<PublicPaymentPolicyResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var providerConfig = ParseProviderConfig(tenant.ProviderConfigJson);
        var paymentRules = DeserializePaymentRules(tenant.PaymentRulesJson);

        return PaymentResult.Ok(new PublicPaymentPolicyResponse(
            VenueName: tenant.Name,
            Provider: providerConfig.Provider,
            DepositAmountCents: paymentRules.DepositAmountCents,
            DepositNonRefundable: paymentRules.DepositNonRefundable,
            BalanceDueDaysBeforeEvent: paymentRules.BalanceDueDaysBeforeEvent,
            Currency: _options.DefaultCurrency));
    }

    public async Task<PaymentResult<PaymentConfigResponse>> GetAdminConfigAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        if (tenant is null)
        {
            return PaymentResult.Fail<PaymentConfigResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var providerConfig = ParseProviderConfig(tenant.ProviderConfigJson);
        var paymentRules = DeserializePaymentRules(tenant.PaymentRulesJson);
        return PaymentResult.Ok(MapAdminConfig(providerConfig, paymentRules));
    }

    public async Task<PaymentResult<PaymentConfigResponse>> UpdateAdminConfigAsync(
        UpdatePaymentConfigRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: false, cancellationToken);
        if (tenant is null)
        {
            return PaymentResult.Fail<PaymentConfigResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var provider = request.Provider?.Trim() ?? string.Empty;
        if (!SupportedProviders.Contains(provider))
        {
            return PaymentResult.Fail<PaymentConfigResponse>(
                StatusCodes.Status400BadRequest,
                "Provider must be Stub, StripeConnect, or StripeApiKeys.");
        }

        var existing = ParseProviderConfig(tenant.ProviderConfigJson);
        var publishableKey = NormalizeOptional(request.PublishableKey, 200);
        var connectedAccountId = NormalizeOptional(request.ConnectedAccountId, 100);
        var protectedSecretKey = !string.IsNullOrWhiteSpace(request.SecretKey)
            ? _protector.Protect(request.SecretKey.Trim())
            : existing.ProtectedSecretKey;
        var protectedWebhookSecret = !string.IsNullOrWhiteSpace(request.WebhookSecret)
            ? _protector.Protect(request.WebhookSecret.Trim())
            : existing.ProtectedWebhookSecret;

        if (string.Equals(provider, PaymentProviders.StripeConnect, StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(connectedAccountId))
        {
            return PaymentResult.Fail<PaymentConfigResponse>(
                StatusCodes.Status400BadRequest,
                "StripeConnect requires a ConnectedAccountId (e.g. acct_...).");
        }

        if (string.Equals(provider, PaymentProviders.StripeApiKeys, StringComparison.Ordinal)
            && (string.IsNullOrWhiteSpace(protectedSecretKey) || string.IsNullOrWhiteSpace(protectedWebhookSecret)))
        {
            return PaymentResult.Fail<PaymentConfigResponse>(
                StatusCodes.Status400BadRequest,
                "StripeApiKeys requires both SecretKey and WebhookSecret.");
        }

        var updated = new TenantPaymentProviderConfig(
            Provider: provider,
            PublishableKey: publishableKey,
            ConnectedAccountId: connectedAccountId,
            ProtectedSecretKey: protectedSecretKey,
            ProtectedWebhookSecret: protectedWebhookSecret);

        tenant.ProviderConfigJson = MergePaymentsSection(tenant.ProviderConfigJson, updated);
        await dbContext.SaveChangesAsync(cancellationToken);

        var paymentRules = DeserializePaymentRules(tenant.PaymentRulesJson);
        return PaymentResult.Ok(MapAdminConfig(updated, paymentRules));
    }

    public async Task<PaymentResult<CheckoutSessionResponse>> CreateCheckoutSessionAsync(
        CreateCheckoutRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Tenant? tenant;
        await using (var readContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(readContext, asNoTracking: true, cancellationToken);
        }

        if (tenant is null)
        {
            return PaymentResult.Fail<CheckoutSessionResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        if (!tenant.IsSitePublished)
        {
            return PaymentResult.Fail<CheckoutSessionResponse>(
                StatusCodes.Status403Forbidden,
                "This venue is not live yet and cannot accept customer payments.");
        }

        if (!request.AcceptedNonRefundableTerms)
        {
            return PaymentResult.Fail<CheckoutSessionResponse>(
                StatusCodes.Status400BadRequest,
                "You must accept the non-refundable deposit terms before proceeding to checkout.");
        }

        var paymentType = request.PaymentType?.Trim() ?? string.Empty;
        if (!SupportedPaymentTypes.Contains(paymentType))
        {
            return PaymentResult.Fail<CheckoutSessionResponse>(
                StatusCodes.Status400BadRequest,
                "PaymentType must be Deposit or Balance.");
        }

        var contactError = ValidateContact(request.FullName, request.Email);
        if (contactError is not null)
        {
            return PaymentResult.Fail<CheckoutSessionResponse>(StatusCodes.Status400BadRequest, contactError);
        }

        var paymentRules = DeserializePaymentRules(tenant.PaymentRulesJson);
        var vendorPolicy = VendorCatalogService.ResolveVenuePolicy(tenant.VendorPolicyJson, _vendorPolicyDefaults);
        var nowUtc = _timeProvider.GetUtcNow();
        var linkedCustomerId = ResolveLinkedCustomerUserId(tenant.Id);
        var requestedAddOns = request.VendorAddOns?.Where(a => a.VendorOfferingId != Guid.Empty).ToList() ?? [];

        if (request.GuestCount is < 1 or > 10000)
        {
            return PaymentResult.Fail<CheckoutSessionResponse>(
                StatusCodes.Status400BadRequest,
                "GuestCount must be between 1 and 10,000.");
        }

        if (request.EventDurationHours is < 0.5m or > 24m)
        {
            return PaymentResult.Fail<CheckoutSessionResponse>(
                StatusCodes.Status400BadRequest,
                "EventDurationHours must be between 0.5 and 24 hours.");
        }

        EventReservation? reservation;
        Lead? lead;
        int amountCents;
        List<ProviderCheckoutLineItem>? providerLineItems = null;
        List<CheckoutLineItemDto>? responseLineItems = null;

        await using (var prepContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            if (request.ReservationId.HasValue)
            {
                if (requestedAddOns.Count > 0)
                {
                    return PaymentResult.Fail<CheckoutSessionResponse>(
                        StatusCodes.Status400BadRequest,
                        "Vendor add-ons can only be attached during package checkout.");
                }

                reservation = await prepContext.EventReservations
                    .AsNoTracking()
                    .Include(r => r.Lead)
                    .FirstOrDefaultAsync(r => r.Id == request.ReservationId.Value, cancellationToken);

                if (reservation is null)
                {
                    return PaymentResult.Fail<CheckoutSessionResponse>(
                        StatusCodes.Status404NotFound,
                        "Event reservation not found for this venue.");
                }

                var checkoutAuthFailure = await AuthorizeExistingReservationCheckoutAsync(
                    tenant.Id,
                    reservation.Id,
                    reservation.CustomerUserId,
                    cancellationToken);
                if (checkoutAuthFailure is not null)
                {
                    return checkoutAuthFailure;
                }

                lead = reservation.Lead;
                if (string.Equals(paymentType, PaymentTypes.Deposit, StringComparison.Ordinal))
                {
                    amountCents = Math.Max(100, paymentRules.DepositAmountCents);
                }
                else
                {
                    var remaining = reservation.TotalContractCents - reservation.DepositPaidCents;
                    if (remaining <= 0)
                    {
                        return PaymentResult.Fail<CheckoutSessionResponse>(
                            StatusCodes.Status400BadRequest,
                            "This reservation has no remaining balance due.");
                    }

                    amountCents = remaining;
                }
            }
            else
            {
                if (!string.Equals(paymentType, PaymentTypes.Deposit, StringComparison.Ordinal))
                {
                    return PaymentResult.Fail<CheckoutSessionResponse>(
                        StatusCodes.Status400BadRequest,
                        "Balance payments require an existing ReservationId.");
                }

                if (!request.EventDate.HasValue)
                {
                    return PaymentResult.Fail<CheckoutSessionResponse>(
                        StatusCodes.Status400BadRequest,
                        "EventDate is required to create a new deposit checkout.");
                }

                var dateAlreadyHeld = await prepContext.EventReservations
                    .AsNoTracking()
                    .AnyAsync(
                        r => r.EventDate == request.EventDate.Value
                             && (r.Status == ReservationStatuses.DateHeld || r.Status == ReservationStatuses.Contracted),
                        cancellationToken);

                if (dateAlreadyHeld)
                {
                    return PaymentResult.Fail<CheckoutSessionResponse>(
                        StatusCodes.Status409Conflict,
                        "This event date is already held or contracted.");
                }

                var eventDate = request.EventDate.Value;
                EventPackage? selectedPackage = null;
                if (request.PackageId.HasValue)
                {
                    var candidatePackage = await prepContext.EventPackages
                        .AsNoTracking()
                        .FirstOrDefaultAsync(p => p.Id == request.PackageId.Value, cancellationToken);
                    if (candidatePackage is null || !candidatePackage.IsActive)
                    {
                        return PaymentResult.Fail<CheckoutSessionResponse>(
                            StatusCodes.Status400BadRequest,
                            "Selected event package is not available for this venue.");
                    }

                    if (candidatePackage.IsSample || candidatePackage.IsDraft)
                    {
                        return PaymentResult.Fail<CheckoutSessionResponse>(
                            StatusCodes.Status400BadRequest,
                            "Sample or draft event packages cannot be booked.");
                    }

                    selectedPackage = candidatePackage;
                }
                else if (!string.IsNullOrWhiteSpace(request.PackageName))
                {
                    var trimmedPkgName = request.PackageName.Trim();
                    var namedPackages = await prepContext.EventPackages
                        .AsNoTracking()
                        .Where(p => p.Name == trimmedPkgName)
                        .ToListAsync(cancellationToken);

                    selectedPackage = namedPackages.FirstOrDefault(p => p.IsActive && !p.IsSample && !p.IsDraft);
                    if (selectedPackage is null && namedPackages.Any(p => p.IsSample || p.IsDraft))
                    {
                        return PaymentResult.Fail<CheckoutSessionResponse>(
                            StatusCodes.Status400BadRequest,
                            "Sample or draft event packages cannot be booked.");
                    }
                }

                var resolvedPackageName = selectedPackage?.Name
                    ?? NormalizeOptional(request.PackageName, 150)
                    ?? "Event Date Hold";

                var pendingLegs = new List<ReservationVendorLeg>();

                if (requestedAddOns.Count > 0)
                {
                    var requestedIds = requestedAddOns.Select(a => a.VendorOfferingId).Distinct().ToList();
                    var dbOfferings = await prepContext.VendorOfferings
                        .AsNoTracking()
                        .Include(o => o.VenueVendor)
                        .ThenInclude(v => v!.VendorAccount)
                        .Where(o => requestedIds.Contains(o.Id))
                        .ToListAsync(cancellationToken);

                    var offeringMap = dbOfferings.ToDictionary(o => o.Id);

                    IReadOnlyDictionary<Guid, VendorDateAvailabilityDto>? vendorAvailabilityByAccount = null;
                    if (_vendorAvailabilityService is not null && dbOfferings.Count > 0)
                    {
                        var accountIds = dbOfferings
                            .Where(o => o.VenueVendor is not null)
                            .Select(o => o.VenueVendor!.VendorAccountId)
                            .Distinct()
                            .ToList();

                        vendorAvailabilityByAccount = await _vendorAvailabilityService.EvaluateForDateAsync(
                            accountIds,
                            eventDate,
                            cancellationToken);
                    }
                    var todayLocal = GetVenueLocalDate(nowUtc, tenant.TimeZoneId);
                    var qtyTotalsByOffering = new Dictionary<Guid, int>();

                    var basePackageCents = selectedPackage is { PriceCents: > 0 }
                        ? selectedPackage.PriceCents.Value
                        : Math.Max(100, paymentRules.DepositAmountCents);

                    providerLineItems =
                    [
                        new ProviderCheckoutLineItem(
                            Name: $"{tenant.Name} — {resolvedPackageName} ({eventDate:yyyy-MM-dd})",
                            UnitAmountCents: basePackageCents,
                            Quantity: 1,
                            Description: "Venue rental package")
                    ];

                    responseLineItems =
                    [
                        new CheckoutLineItemDto(
                            Label: resolvedPackageName,
                            Category: "VenuePackage",
                            AmountCents: basePackageCents,
                            Quantity: 1)
                    ];

                    long totalCents = basePackageCents;
                    var holdExpiresAtUtc = nowUtc.AddHours(Math.Max(1, vendorPolicy.VendorConfirmationHoldHours));

                    foreach (var addOn in requestedAddOns)
                    {
                        if (addOn.Quantity < 1)
                        {
                            return PaymentResult.Fail<CheckoutSessionResponse>(
                                StatusCodes.Status400BadRequest,
                                "Add-on quantity must be at least 1.");
                        }

                        if (!offeringMap.TryGetValue(addOn.VendorOfferingId, out var offering)
                            || !offering.IsActive
                            || !offering.IsVisibleOnStorefront
                            || offering.VenueVendor is null
                            || !string.Equals(offering.VenueVendor.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal)
                            || !offering.VenueVendor.IsVisibleOnStorefront)
                        {
                            return PaymentResult.Fail<CheckoutSessionResponse>(
                                StatusCodes.Status400BadRequest,
                                "One or more selected vendor add-ons are not currently available for this venue.");
                        }

                        var cumulativeQty = qtyTotalsByOffering.GetValueOrDefault(offering.Id) + addOn.Quantity;
                        qtyTotalsByOffering[offering.Id] = cumulativeQty;
                        if (offering.MaxQuantity.HasValue && cumulativeQty > offering.MaxQuantity.Value)
                        {
                            return PaymentResult.Fail<CheckoutSessionResponse>(
                                StatusCodes.Status400BadRequest,
                                $"Quantity for '{offering.Name}' exceeds the maximum allowed ({offering.MaxQuantity.Value}).");
                        }

                        var earliestDate = todayLocal.AddDays(Math.Max(0, offering.LeadTimeDays));
                        if (eventDate < earliestDate)
                        {
                            return PaymentResult.Fail<CheckoutSessionResponse>(
                                StatusCodes.Status400BadRequest,
                                $"'{offering.Name}' requires at least {offering.LeadTimeDays} days advance notice.");
                        }

                        if (vendorAvailabilityByAccount is not null
                            && vendorAvailabilityByAccount.TryGetValue(offering.VenueVendor.VendorAccountId, out var vendorAvailability)
                            && !vendorAvailability.IsAvailable)
                        {
                            var unavailableVendorName = !string.IsNullOrWhiteSpace(offering.VenueVendor.DisplayNameOverride)
                                ? offering.VenueVendor.DisplayNameOverride
                                : offering.VenueVendor.VendorAccount?.BusinessName ?? offering.Name;

                            return PaymentResult.Fail<CheckoutSessionResponse>(
                                StatusCodes.Status409Conflict,
                                $"'{unavailableVendorName}' is not available on {eventDate:yyyy-MM-dd}: {vendorAvailability.Message ?? vendorAvailability.Reason}");
                        }

                        if (string.Equals(offering.PricingModel, VendorPricingModels.PerGuest, StringComparison.Ordinal)
                            && !request.GuestCount.HasValue)
                        {
                            return PaymentResult.Fail<CheckoutSessionResponse>(
                                StatusCodes.Status400BadRequest,
                                $"GuestCount is required when booking per-guest offering '{offering.Name}'.");
                        }

                        var calc = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
                            PricingModel: offering.PricingModel,
                            UnitPriceCents: offering.UnitPriceCents,
                            Quantity: addOn.Quantity,
                            GuestCount: request.GuestCount,
                            DurationHours: request.EventDurationHours ?? 4m,
                            MinimumGuestCount: offering.MinimumGuestCount,
                            MinimumChargeCents: offering.MinimumChargeCents));

                        var vendorDisplayName = !string.IsNullOrWhiteSpace(offering.VenueVendor.DisplayNameOverride)
                            ? offering.VenueVendor.DisplayNameOverride
                            : offering.VenueVendor.VendorAccount?.BusinessName ?? "Preferred Vendor";

                        DateOnly? finalCountDeadline = string.Equals(offering.PricingModel, VendorPricingModels.PerGuest, StringComparison.Ordinal)
                            ? eventDate.AddDays(-Math.Max(0, offering.FinalCountDeadlineDaysBeforeEvent ?? vendorPolicy.DefaultFinalCountDeadlineDaysBeforeEvent))
                            : null;

                        var leg = new ReservationVendorLeg
                        {
                            Id = Guid.NewGuid(),
                            TenantId = tenant.Id,
                            VenueVendorId = offering.VenueVendorId,
                            VendorOfferingId = offering.Id,
                            OfferingNameSnapshot = offering.Name,
                            VendorNameSnapshot = vendorDisplayName,
                            CategorySnapshot = offering.Category,
                            PricingModelSnapshot = offering.PricingModel,
                            UnitPriceCentsSnapshot = offering.UnitPriceCents,
                            Quantity = addOn.Quantity,
                            GuestCountSnapshot = string.Equals(offering.PricingModel, VendorPricingModels.PerGuest, StringComparison.Ordinal)
                                ? calc.EffectiveGuestCount
                                : request.GuestCount,
                            DurationHoursSnapshot = calc.EffectiveDurationHours,
                            MinimumGuestCountSnapshot = offering.MinimumGuestCount,
                            MinimumChargeCentsSnapshot = offering.MinimumChargeCents,
                            SubtotalCents = calc.SubtotalCents,
                            RefundedCents = 0,
                            LegStatus = VendorLegStatuses.PendingVendorConfirmation,
                            HoldExpiresAtUtc = holdExpiresAtUtc,
                            FinalCountDeadlineDate = finalCountDeadline,
                            CreatedAtUtc = nowUtc,
                            UpdatedAtUtc = nowUtc
                        };

                        pendingLegs.Add(leg);
                        totalCents += calc.SubtotalCents;

                        providerLineItems.Add(new ProviderCheckoutLineItem(
                            Name: $"{offering.Name} ({vendorDisplayName})",
                            UnitAmountCents: calc.SubtotalCents,
                            Quantity: 1,
                            Description: BuildAddOnLineDescription(offering.Category, offering.PricingModel, addOn.Quantity, calc)));

                        responseLineItems.Add(new CheckoutLineItemDto(
                            Label: $"{offering.Name} — {vendorDisplayName}",
                            Category: offering.Category,
                            AmountCents: calc.SubtotalCents,
                            Quantity: addOn.Quantity,
                            VendorLegId: leg.Id,
                            LegStatus: leg.LegStatus));
                    }

                    amountCents = (int)Math.Clamp(totalCents, 100L, int.MaxValue);
                }
                else
                {
                    amountCents = Math.Max(100, paymentRules.DepositAmountCents);
                }

                // Evaluate per-venue requirement rules before creating reservation/payment
                int? acceptedRuleSetVersion = null;
                var complianceStatus = ReservationComplianceStatuses.NotApplicable;
                string? complianceSummary = null;
                var ruleAcknowledgmentsJson = "[]";

                if (_requirementRuleService is not null)
                {
                    var legCandidates = pendingLegs
                        .Select(l => new CheckoutRuleLegCandidate(l.VenueVendorId, l.CategorySnapshot, l.Quantity))
                        .ToList();

                    var evalResult = await _requirementRuleService.EvaluateCheckoutAsync(
                        new EvaluateCheckoutRulesRequest(
                            EventDate: eventDate,
                            GuestCount: request.GuestCount,
                            IncludesAlcoholService: request.IncludesAlcoholService,
                            SelectedLegs: legCandidates,
                            AcceptedAttestationRuleIds: request.AcceptedAttestationRuleIds),
                        cancellationToken);

                    if (evalResult.Succeeded && evalResult.Value is not null)
                    {
                        var eval = evalResult.Value;
                        if (eval.HasHardBlock)
                        {
                            var blocking = string.Join(" ", eval.Items.Where(i => i.IsHardBlocked).Select(i => i.Message));
                            return PaymentResult.Fail<CheckoutSessionResponse>(
                                StatusCodes.Status400BadRequest,
                                $"Checkout blocked by venue requirements: {blocking}");
                        }

                        if (eval.RuleSetVersion > 0)
                        {
                            acceptedRuleSetVersion = eval.RuleSetVersion;
                            complianceStatus = eval.OverallComplianceStatus;
                            complianceSummary = eval.Summary;
                            ruleAcknowledgmentsJson = JsonSerializer.Serialize(new StoredRuleAcknowledgments(
                                IncludesAlcoholService: request.IncludesAlcoholService,
                                AcceptedAttestationRuleIds: request.AcceptedAttestationRuleIds ?? [],
                                RecordedAtUtc: nowUtc));
                        }
                    }
                }

                lead = new Lead
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    CustomerUserId = linkedCustomerId,
                    FullName = request.FullName.Trim(),
                    Email = request.Email.Trim(),
                    Phone = NormalizeOptional(request.Phone, 40),
                    EventType = NormalizeOptional(request.EventType, 80),
                    PreferredEventDate = eventDate,
                    GuestCountRange = request.GuestCount?.ToString(CultureInfo.InvariantCulture),
                    Source = LeadSources.Inquiry,
                    Status = LeadStatuses.New,
                    CreatedAtUtc = nowUtc
                };

                reservation = new EventReservation
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    LeadId = lead.Id,
                    CustomerUserId = linkedCustomerId,
                    EventDate = eventDate,
                    GuestCount = request.GuestCount,
                    EventDurationHours = request.EventDurationHours,
                    SelectedSpaceIdsJson = "[]",
                    PackageId = selectedPackage?.Id,
                    PackageName = resolvedPackageName,
                    SelectedOptionsJson = "[]",
                    Status = ReservationStatuses.PendingDeposit,
                    ComplianceStatus = complianceStatus,
                    ComplianceSummary = complianceSummary,
                    AcceptedRuleSetVersion = acceptedRuleSetVersion,
                    RuleAcknowledgmentsJson = ruleAcknowledgmentsJson,
                    TotalContractCents = amountCents,
                    DepositPaidCents = 0,
                    BookingLocale = NormalizeOptional(_languageContext?.CurrentCultureCode, 20),
                    CreatedAtUtc = nowUtc,
                    Lead = lead
                };

                foreach (var leg in pendingLegs)
                {
                    leg.ReservationId = reservation.Id;
                }

                prepContext.Leads.Add(lead);
                prepContext.EventReservations.Add(reservation);
                if (pendingLegs.Count > 0)
                {
                    prepContext.ReservationVendorLegs.AddRange(pendingLegs);
                }

                await prepContext.SaveChangesAsync(cancellationToken);
            }
        }

        var providerConfig = ParseProviderConfig(tenant.ProviderConfigJson);
        IPaymentProvider provider;
        try
        {
            provider = _providerFactory.CreateProvider(providerConfig);
        }
        catch (InvalidOperationException ex)
        {
            return PaymentResult.Fail<CheckoutSessionResponse>(StatusCodes.Status400BadRequest, ex.Message);
        }

        var successUrl = NormalizeRedirectUrl(request.SuccessUrl, "/payment?status=success");
        var cancelUrl = NormalizeRedirectUrl(request.CancelUrl, "/payment?status=cancelled");
        var description = $"{tenant.Name} — {paymentType} ({reservation.EventDate:yyyy-MM-dd})";

        var checkoutResult = await provider.CreateCheckoutSessionAsync(
            new ProviderCheckoutRequest(
                PaymentType: paymentType,
                AmountCents: amountCents,
                Currency: _options.DefaultCurrency,
                Description: description,
                CustomerEmail: request.Email.Trim(),
                SuccessUrl: successUrl,
                CancelUrl: cancelUrl,
                Metadata: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tenant_id"] = tenant.Id.ToString("D"),
                    ["reservation_id"] = reservation.Id.ToString("D"),
                    ["payment_type"] = paymentType
                },
                LineItems: providerLineItems),
            cancellationToken);

        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            ReservationId = reservation.Id,
            CustomerUserId = linkedCustomerId ?? reservation.CustomerUserId,
            LeadId = lead?.Id ?? reservation.LeadId,
            Provider = checkoutResult.ProviderName,
            ExternalCheckoutId = checkoutResult.ExternalCheckoutId,
            PaymentType = paymentType,
            AmountCents = amountCents,
            Currency = _options.DefaultCurrency,
            Status = PaymentStatuses.Pending,
            TermsAcceptedAtUtc = nowUtc,
            CreatedAtUtc = nowUtc
        };

        await using (var writeContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            writeContext.Payments.Add(payment);
            await writeContext.SaveChangesAsync(cancellationToken);
        }

        return PaymentResult.Ok(
            new CheckoutSessionResponse(
                PaymentId: payment.Id,
                ReservationId: payment.ReservationId,
                LeadId: payment.LeadId,
                Provider: payment.Provider,
                ExternalCheckoutId: payment.ExternalCheckoutId,
                CheckoutUrl: checkoutResult.CheckoutUrl,
                PaymentType: payment.PaymentType,
                AmountCents: payment.AmountCents,
                Currency: payment.Currency,
                Status: payment.Status,
                CreatedAtUtc: payment.CreatedAtUtc,
                LineItems: responseLineItems),
            StatusCodes.Status201Created);
    }

    public async Task<PaymentResult<WebhookProcessingResponse>> ProcessStripeWebhookAsync(
        string payload,
        string signatureHeader,
        CancellationToken cancellationToken = default)
    {
        Tenant? tenant;
        await using (var readContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(readContext, asNoTracking: true, cancellationToken);
        }

        if (tenant is null)
        {
            return PaymentResult.Fail<WebhookProcessingResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var providerConfig = ParseProviderConfig(tenant.ProviderConfigJson);
        IPaymentProvider provider;
        try
        {
            provider = _providerFactory.CreateProvider(providerConfig);
        }
        catch (InvalidOperationException ex)
        {
            return PaymentResult.Fail<WebhookProcessingResponse>(StatusCodes.Status400BadRequest, ex.Message);
        }

        if (!provider.TryVerifyAndParseWebhook(
                payload,
                signatureHeader,
                _timeProvider.GetUtcNow(),
                out var webhookEvent,
                out var verifyError)
            || webhookEvent is null)
        {
            return PaymentResult.Fail<WebhookProcessingResponse>(
                StatusCodes.Status400BadRequest,
                verifyError ?? "Invalid webhook signature.");
        }

        if (!webhookEvent.PaymentSucceeded)
        {
            return PaymentResult.Ok(new WebhookProcessingResponse(
                Processed: false,
                AlreadyProcessed: false,
                EventType: webhookEvent.EventType,
                PaymentId: null,
                PaymentStatus: null,
                ReservationId: null,
                ReservationStatus: null));
        }

        Payment? payment;
        string? guestName = null;
        string? guestEmail = null;
        string? guestPhone = null;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            payment = await dbContext.Payments
                .Include(p => p.Reservation)
                .Include(p => p.Lead)
                .FirstOrDefaultAsync(p => p.ExternalCheckoutId == webhookEvent.ExternalCheckoutId, cancellationToken);

            if (payment is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return PaymentResult.Fail<WebhookProcessingResponse>(
                    StatusCodes.Status404NotFound,
                    "Payment record matching webhook checkout session was not found.");
            }

            if (string.Equals(payment.Status, PaymentStatuses.Succeeded, StringComparison.Ordinal))
            {
                await transaction.RollbackAsync(cancellationToken);
                return PaymentResult.Ok(new WebhookProcessingResponse(
                    Processed: true,
                    AlreadyProcessed: true,
                    EventType: webhookEvent.EventType,
                    PaymentId: payment.Id,
                    PaymentStatus: payment.Status,
                    ReservationId: payment.ReservationId,
                    ReservationStatus: payment.Reservation?.Status));
            }

            payment.Status = PaymentStatuses.Succeeded;
            payment.ExternalPaymentId = webhookEvent.ExternalPaymentId;

            if (payment.Reservation is not null)
            {
                var paymentRules = DeserializePaymentRules(tenant.PaymentRulesJson);
                payment.Reservation.DepositPaidCents += payment.AmountCents;

                if (string.Equals(payment.Reservation.Status, ReservationStatuses.PendingDeposit, StringComparison.Ordinal))
                {
                    payment.Reservation.Status = ReservationStatuses.DateHeld;
                    payment.Reservation.BalanceDueDate = payment.Reservation.EventDate
                        .AddDays(-Math.Max(0, paymentRules.BalanceDueDaysBeforeEvent));
                }

                if (payment.Lead is not null)
                {
                    payment.Lead.Status = LeadStatuses.Booked;
                }
            }

            guestName = payment.Lead?.FullName;
            guestEmail = payment.Lead?.Email;
            guestPhone = payment.Lead?.Phone;

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await TrySendReceiptNotificationsAsync(
            tenant.Id,
            guestName,
            guestEmail,
            guestPhone,
            payment.AmountCents,
            payment.ExternalPaymentId ?? payment.ExternalCheckoutId,
            cancellationToken);

        if (_vendorBookingRequestService is not null && payment.ReservationId.HasValue)
        {
            try
            {
                await _vendorBookingRequestService.NotifyPendingLegsForReservationAsync(
                    payment.ReservationId.Value,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogReceiptNotificationFailed(_logger, "VendorBookingRequest", tenant.Id, ex);
            }
        }

        if (_eventSheetLifecycleService is not null
            && payment.ReservationId.HasValue
            && payment.Reservation is not null
            && EventSheetBackfiller.ConfirmedReservationStatuses.Contains(payment.Reservation.Status))
        {
            try
            {
                await _eventSheetLifecycleService.EnsureSheetForReservationAsync(
                    payment.ReservationId.Value,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogReceiptNotificationFailed(_logger, "EventSheetAutoCreate", tenant.Id, ex);
            }
        }

        return PaymentResult.Ok(new WebhookProcessingResponse(
            Processed: true,
            AlreadyProcessed: false,
            EventType: webhookEvent.EventType,
            PaymentId: payment.Id,
            PaymentStatus: payment.Status,
            ReservationId: payment.ReservationId,
            ReservationStatus: payment.Reservation?.Status));
    }

    public async Task<PaymentResult<IReadOnlyList<PaymentHistoryItemResponse>>> GetAdminHistoryAsync(
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        if (tenant is null)
        {
            return PaymentResult.Fail<IReadOnlyList<PaymentHistoryItemResponse>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var clampedTake = Math.Clamp(take, 1, 200);
        var items = await dbContext.Payments
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var ordered = items
            .OrderByDescending(p => p.CreatedAtUtc)
            .Take(clampedTake)
            .Select(p => new PaymentHistoryItemResponse(
                Id: p.Id,
                ReservationId: p.ReservationId,
                LeadId: p.LeadId,
                Provider: p.Provider,
                ExternalCheckoutId: p.ExternalCheckoutId,
                ExternalPaymentId: p.ExternalPaymentId,
                PaymentType: p.PaymentType,
                AmountCents: p.AmountCents,
                Currency: p.Currency,
                Status: p.Status,
                TermsAcceptedAtUtc: p.TermsAcceptedAtUtc,
                CreatedAtUtc: p.CreatedAtUtc))
            .ToList();

        return PaymentResult.Ok<IReadOnlyList<PaymentHistoryItemResponse>>(ordered);
    }

    private async Task<Tenant?> GetActiveTenantAsync(
        AppDbContext dbContext,
        bool asNoTracking,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        var tenantId = _tenantContext.TenantId.Value;
        IQueryable<Tenant> query = dbContext.Tenants;
        if (asNoTracking)
        {
            query = query.AsNoTracking();
        }

        return await query.FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
    }

    private async Task<PaymentResult<CheckoutSessionResponse>?> AuthorizeExistingReservationCheckoutAsync(
        Guid tenantId,
        Guid reservationId,
        Guid? reservationCustomerUserId,
        CancellationToken cancellationToken)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return PaymentResult.Fail<CheckoutSessionResponse>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required to create a checkout session for an existing reservation.");
        }

        if (_currentUserService.IsAdministrator)
        {
            return null;
        }

        var currentUserId = _currentUserService.UserId.Value;

        if (_membershipService is not null)
        {
            var isVenueManager = await _membershipService.HasAccessAsync(
                currentUserId,
                tenantId,
                VenueMembershipRoles.Manager,
                cancellationToken);
            if (isVenueManager)
            {
                return null;
            }
        }
        else if (_currentUserService.IsInRole(AppRoles.VenueAdmin)
                 && _currentUserService.TenantId.HasValue
                 && _currentUserService.TenantId.Value == tenantId)
        {
            return null;
        }

        if (_currentUserService.IsInRole(AppRoles.VenueCustomer)
            && _currentUserService.TenantId.HasValue
            && _currentUserService.TenantId.Value == tenantId
            && reservationCustomerUserId.HasValue
            && reservationCustomerUserId.Value == currentUserId)
        {
            return null;
        }

        LogUnauthorizedReservationCheckout(_logger, currentUserId, reservationId, tenantId);
        return PaymentResult.Fail<CheckoutSessionResponse>(
            StatusCodes.Status403Forbidden,
            "You do not have permission to create a checkout session for this reservation.");
    }

    private Guid? ResolveLinkedCustomerUserId(Guid tenantId)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return null;
        }

        if (_currentUserService.TenantId != tenantId)
        {
            return null;
        }

        return _currentUserService.Roles.Contains(AppRoles.VenueCustomer, StringComparer.Ordinal)
            ? _currentUserService.UserId.Value
            : null;
    }

    private async Task TrySendReceiptNotificationsAsync(
        Guid tenantId,
        string? guestName,
        string? guestEmail,
        string? guestPhone,
        int amountCents,
        string paymentReference,
        CancellationToken cancellationToken)
    {
        var amountDisplay = (amountCents / 100m).ToString("C2", CultureInfo.GetCultureInfo("en-US"));
        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GuestName"] = string.IsNullOrWhiteSpace(guestName) ? "Guest" : guestName,
            ["AmountDisplay"] = amountDisplay,
            ["PaymentReference"] = paymentReference
        };

        if (!string.IsNullOrWhiteSpace(guestEmail))
        {
            try
            {
                await _notificationService.SendTemplatedEmailAsync(
                    new SendTemplatedEmailRequest(guestEmail, NotificationTemplates.PaymentReceipt, tokens, guestName),
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogReceiptNotificationFailed(_logger, "Email", tenantId, ex);
            }
        }

        if (!string.IsNullOrWhiteSpace(guestPhone) && E164PhoneRegex().IsMatch(guestPhone))
        {
            try
            {
                await _notificationService.SendTemplatedSmsAsync(
                    new SendTemplatedSmsRequest(guestPhone, NotificationTemplates.PaymentReceipt, tokens),
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogReceiptNotificationFailed(_logger, "Sms", tenantId, ex);
            }
        }
    }

    private TenantPaymentProviderConfig ParseProviderConfig(string? json)
    {
        var fallback = new TenantPaymentProviderConfig(_options.DefaultProvider);
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallback;
        }

        try
        {
            var root = JsonNode.Parse(json) as JsonObject;
            if (root is null || !root.TryGetPropertyValue(PaymentsJsonSection, out var section) || section is null)
            {
                return fallback;
            }

            var parsed = section.Deserialize<TenantPaymentProviderConfig>(JsonOptions);
            if (parsed is null)
            {
                return fallback;
            }

            var provider = string.IsNullOrWhiteSpace(parsed.Provider) ? _options.DefaultProvider : parsed.Provider.Trim();
            return parsed with { Provider = provider };
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static string MergePaymentsSection(string existingJson, TenantPaymentProviderConfig config)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(string.IsNullOrWhiteSpace(existingJson) ? "{}" : existingJson) as JsonObject
                   ?? new JsonObject();
        }
        catch (JsonException)
        {
            root = new JsonObject();
        }

        root[PaymentsJsonSection] = JsonSerializer.SerializeToNode(config);
        return root.ToJsonString();
    }

    private static TenantPaymentRules DeserializePaymentRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return DefaultPaymentRules;
        }

        try
        {
            return JsonSerializer.Deserialize<TenantPaymentRules>(json, JsonOptions) ?? DefaultPaymentRules;
        }
        catch (JsonException)
        {
            return DefaultPaymentRules;
        }
    }

    private static PaymentConfigResponse MapAdminConfig(TenantPaymentProviderConfig config, TenantPaymentRules rules) =>
        new(
            Provider: config.Provider,
            PublishableKey: config.PublishableKey,
            ConnectedAccountId: config.ConnectedAccountId,
            HasSecretKey: !string.IsNullOrWhiteSpace(config.ProtectedSecretKey),
            HasWebhookSecret: !string.IsNullOrWhiteSpace(config.ProtectedWebhookSecret),
            DepositAmountCents: rules.DepositAmountCents,
            DepositNonRefundable: rules.DepositNonRefundable,
            BalanceDueDaysBeforeEvent: rules.BalanceDueDaysBeforeEvent);

    private static string? ValidateContact(string? fullName, string? email)
    {
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Trim().Length < 2 || fullName.Trim().Length > 150)
        {
            return "Full name must be between 2 and 150 characters.";
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            return "A valid email address is required.";
        }

        var trimmed = email.Trim();
        if (trimmed.Length > 254 || trimmed.Contains('\r', StringComparison.Ordinal) || trimmed.Contains('\n', StringComparison.Ordinal))
        {
            return "A valid email address is required.";
        }

        if (!MailAddress.TryCreate(trimmed, out var parsed)
            || !string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return "A valid email address is required.";
        }

        return null;
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static DateOnly GetVenueLocalDate(DateTimeOffset utcNow, string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
                return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return DateOnly.FromDateTime(utcNow.UtcDateTime);
    }

    private static string BuildAddOnLineDescription(
        string category,
        string pricingModel,
        int quantity,
        OfferingPriceCalculationResult calc) =>
        pricingModel switch
        {
            VendorPricingModels.PerGuest => $"{category} · {calc.EffectiveGuestCount} guests (qty {quantity}) · Request-to-book",
            VendorPricingModels.PerHour => $"{category} · {calc.EffectiveDurationHours:0.##} hrs (qty {quantity}) · Request-to-book",
            VendorPricingModels.Quantity => $"{category} · Qty {quantity} · Request-to-book",
            _ => $"{category} · Flat (qty {quantity}) · Request-to-book"
        };

    private static string NormalizeRedirectUrl(string? candidate, string fallback)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return fallback;
        }

        var trimmed = candidate.Trim();
        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return trimmed;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
        {
            return trimmed;
        }

        return fallback;
    }

    [GeneratedRegex(@"^\+[1-9]\d{7,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex E164PhoneRegex();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment receipt {Channel} notification failed for tenant {TenantId}")]
    private static partial void LogReceiptNotificationFailed(ILogger logger, string channel, Guid tenantId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Denied unauthorized checkout attempt by user {UserId} for reservation {ReservationId} on tenant {TenantId}")]
    private static partial void LogUnauthorizedReservationCheckout(ILogger logger, Guid userId, Guid reservationId, Guid tenantId);
}
