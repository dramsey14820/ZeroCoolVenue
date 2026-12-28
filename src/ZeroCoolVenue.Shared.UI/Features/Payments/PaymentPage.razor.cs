using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PackageModeler;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Shared.UI.Features.Payments;

public partial class PaymentPage
{
    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private IAuthorizationService AuthorizationService { get; set; } = null!;

    [SupplyParameterFromQuery(Name = "modelId")]
    private Guid? ModelIdQuery { get; set; }

    [SupplyParameterFromForm(FormName = "payment-checkout")]
    private CheckoutInputModel? Input { get; set; }

    private StorefrontVenueProfileResponse? _profile;
    private IReadOnlyList<EventPackageResponse> _packages = [];
    private PublicVendorCatalogResponse? _vendorCatalog;
    private readonly Dictionary<Guid, int> _selectedAddOnQuantities = [];
    private PublicPaymentPolicyResponse? _policy;
    private CheckoutSessionResponse? _checkout;
    private string? _errorMessage;

    protected override async Task OnInitializedAsync()
    {
        Input ??= new CheckoutInputModel();

        var snapshotResult = await StorefrontCatalogService.GetStorefrontSnapshotAsync(CancellationToken.None);
        if (snapshotResult.Succeeded && snapshotResult.Value is not null)
        {
            _profile = snapshotResult.Value.Profile;
            _packages = snapshotResult.Value.Packages;
        }

        var vendorCatalogService = ServiceProvider.GetService<IVendorCatalogService>();
        if (vendorCatalogService is not null)
        {
            var catalogResult = await vendorCatalogService.GetPublicCatalogAsync(CancellationToken.None);
            if (catalogResult.Succeeded && catalogResult.Value is { Offerings.Count: > 0 })
            {
                _vendorCatalog = catalogResult.Value;
            }
        }

        var policyResult = await PaymentService.GetPublicPolicyAsync(CancellationToken.None);
        if (policyResult.Succeeded)
        {
            _policy = policyResult.Value;
        }
        else
        {
            _errorMessage = policyResult.ErrorMessage ?? "Unable to load payment policy.";
        }

        await TryPrefillFromSavedModelAsync();
    }

    private async Task TryPrefillFromSavedModelAsync()
    {
        if (Input is null || !ModelIdQuery.HasValue || ModelIdQuery.Value == Guid.Empty)
        {
            return;
        }

        if (AuthenticationStateTask is null)
        {
            return;
        }

        var authState = await AuthenticationStateTask;
        if (authState.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var modelerService = ServiceProvider.GetService<IPackageModelerService>();
        if (modelerService is null)
        {
            return;
        }

        var modelResult = await modelerService.GetMySavedModelByIdAsync(ModelIdQuery.Value, CancellationToken.None);
        if (!modelResult.Succeeded || modelResult.Value is null)
        {
            return;
        }

        var saved = modelResult.Value;
        Input.EventDate ??= saved.EventDate;
        if (string.IsNullOrWhiteSpace(Input.EventType) && !string.IsNullOrWhiteSpace(saved.EventType))
        {
            Input.EventType = saved.EventType;
        }

        Input.PackageId ??= saved.PackageId;
        if (string.IsNullOrWhiteSpace(Input.PackageName) && !string.IsNullOrWhiteSpace(saved.PackageName))
        {
            Input.PackageName = saved.PackageName;
        }

        Input.GuestCount = saved.GuestCount;
        Input.EventDurationHours = saved.EventDurationHours;
        Input.IncludesAlcoholService = saved.IncludesAlcoholService;

        if (_selectedAddOnQuantities.Count == 0)
        {
            foreach (var addOn in saved.VendorAddOns)
            {
                _selectedAddOnQuantities[addOn.OfferingId] = addOn.Quantity;
            }
        }
    }

    private bool IsPaymentOption(string option) =>
        string.Equals(Input?.PaymentType, option, StringComparison.OrdinalIgnoreCase);

    private void SelectPaymentOption(string option)
    {
        if (Input is not null)
        {
            Input.PaymentType = option;
        }
    }

    private string GetOptionCardClass(string option) =>
        IsPaymentOption(option) ? "payment-choice payment-choice--selected" : "payment-choice";

    private async Task HandleCheckoutAsync()
    {
        if (Input is null)
        {
            return;
        }

        if (AuthenticationStateTask is null)
        {
            _errorMessage = "Please sign in to submit a payment.";
            return;
        }

        var authState = await AuthenticationStateTask;
        if (authState.User.Identity?.IsAuthenticated != true)
        {
            _errorMessage = "Please sign in to submit a payment.";
            return;
        }

        var authResult = await AuthorizationService.AuthorizeAsync(
            authState.User,
            resource: null,
            policyName: AppPolicies.RequireTenantAccess);
        if (!authResult.Succeeded)
        {
            _errorMessage = "You do not have permission to submit a payment for this venue.";
            return;
        }

        _errorMessage = null;
        _checkout = null;

        var acceptedTerms = Input.AcceptedNonRefundableTerms || !string.IsNullOrWhiteSpace(Input.Signature);
        var paymentType = string.IsNullOrWhiteSpace(Input.PaymentType)
            ? PaymentTypes.Deposit
            : Input.PaymentType;

        var mergedSelections = new Dictionary<Guid, int>(_selectedAddOnQuantities);
        if (Input.SelectedAddOnOfferingIds is { Length: > 0 })
        {
            foreach (var offeringId in Input.SelectedAddOnOfferingIds)
            {
                if (offeringId == Guid.Empty)
                {
                    continue;
                }

                var qty = Input.AddOnQuantities is not null
                    && Input.AddOnQuantities.TryGetValue(offeringId, out var postedQty)
                    && postedQty > 0
                    ? postedQty
                    : 1;
                mergedSelections[offeringId] = qty;
            }
        }

        var selectedAddOns = mergedSelections
            .Where(kv => kv.Value > 0)
            .Select(kv => new CheckoutVendorAddOnInput(kv.Key, kv.Value))
            .ToList();

        var result = await PaymentService.CreateCheckoutSessionAsync(
            new CreateCheckoutRequest(
                PaymentType: paymentType,
                ReservationId: null,
                EventDate: Input.EventDate,
                FullName: Input.FullName,
                Email: Input.Email,
                Phone: Input.Phone,
                EventType: Input.EventType,
                PackageName: Input.PackageName,
                AcceptedNonRefundableTerms: acceptedTerms,
                PackageId: Input.PackageId,
                GuestCount: Input.GuestCount,
                EventDurationHours: Input.EventDurationHours,
                VendorAddOns: selectedAddOns.Count > 0 ? selectedAddOns : null,
                IncludesAlcoholService: Input.IncludesAlcoholService),
            CancellationToken.None);

        if (!result.Succeeded || result.Value is null)
        {
            _errorMessage = result.ErrorMessage ?? "Unable to create checkout session.";
            return;
        }

        _checkout = result.Value;
    }

    private int CalculateSelectedAddOnsSubtotalCents()
    {
        if (_vendorCatalog is null || _selectedAddOnQuantities.Count == 0)
        {
            return 0;
        }

        var total = 0;
        foreach (var offering in _vendorCatalog.Offerings)
        {
            if (!_selectedAddOnQuantities.TryGetValue(offering.OfferingId, out var qty) || qty <= 0)
            {
                continue;
            }

            var calc = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
                PricingModel: offering.PricingModel,
                UnitPriceCents: offering.UnitPriceCents,
                Quantity: qty,
                GuestCount: Input?.GuestCount ?? 50,
                DurationHours: Input?.EventDurationHours ?? 4m,
                MinimumGuestCount: offering.MinimumGuestCount,
                MinimumChargeCents: offering.MinimumChargeCents));
            total += calc.SubtotalCents;
        }

        return total;
    }

    private static string FormatCents(int cents) =>
        (cents / 100m).ToString("C2", CultureInfo.GetCultureInfo("en-US"));

    private sealed class CheckoutInputModel
    {
        public string PaymentType { get; set; } = PaymentTypes.Deposit;

        [Required]
        [StringLength(150, MinimumLength = 2)]
        public string FullName { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [StringLength(40)]
        public string? Phone { get; set; }

        [Required]
        public DateOnly? EventDate { get; set; }

        [StringLength(80)]
        public string? EventType { get; set; }

        public Guid? PackageId { get; set; }

        [StringLength(150)]
        public string? PackageName { get; set; }

        [Range(1, 10000)]
        public int? GuestCount { get; set; } = 75;

        [Range(0.5, 24)]
        public decimal? EventDurationHours { get; set; } = 5m;

        public Guid[]? SelectedAddOnOfferingIds { get; set; }

        public Dictionary<Guid, int>? AddOnQuantities { get; set; }

        public bool IncludesAlcoholService { get; set; }

        public decimal? AmountDollars { get; set; }

        [StringLength(150)]
        public string? Signature { get; set; }

        public bool AcceptedNonRefundableTerms { get; set; }
    }
}
