using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Storefront;

namespace ZeroCoolVenue.Shared.UI.Features.Payments;

public partial class PaymentPage
{
    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private IAuthorizationService AuthorizationService { get; set; } = null!;

    [SupplyParameterFromForm(FormName = "payment-checkout")]
    private CheckoutInputModel? Input { get; set; }

    private StorefrontVenueProfileResponse? _profile;
    private PublicPaymentPolicyResponse? _policy;
    private CheckoutSessionResponse? _checkout;
    private string? _errorMessage;

    protected override async Task OnInitializedAsync()
    {
        Input ??= new CheckoutInputModel();

        var snapshotResult = await StorefrontCatalogService.GetStorefrontSnapshotAsync(CancellationToken.None);
        if (snapshotResult.Succeeded)
        {
            _profile = snapshotResult.Value?.Profile;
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
                AcceptedNonRefundableTerms: acceptedTerms),
            CancellationToken.None);

        if (!result.Succeeded || result.Value is null)
        {
            _errorMessage = result.ErrorMessage ?? "Unable to create checkout session.";
            return;
        }

        _checkout = result.Value;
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

        [StringLength(150)]
        public string? PackageName { get; set; }

        public decimal? AmountDollars { get; set; }

        [StringLength(150)]
        public string? Signature { get; set; }

        public bool AcceptedNonRefundableTerms { get; set; }
    }
}
