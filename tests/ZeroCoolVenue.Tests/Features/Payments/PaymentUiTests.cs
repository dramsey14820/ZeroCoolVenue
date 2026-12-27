using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Storefront;

namespace ZeroCoolVenue.Tests.Features.Payments;

public sealed class PaymentUiTests : TestContext
{
    [Fact]
    public void PaymentPage_RendersDepositPolicyAndNonRefundableTermsCheckbox()
    {
        // Arrange
        var auth = this.AddTestAuthorization();
        auth.SetAuthorized("customer@oasisgrandhall.com");
        auth.SetPolicies(AppPolicies.RequireTenantAccess);

        var paymentService = Substitute.For<IPaymentService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();

        paymentService.GetPublicPolicyAsync(Arg.Any<CancellationToken>())
            .Returns(PaymentResult.Ok(new PublicPaymentPolicyResponse(
                VenueName: "Oasis Grand Hall",
                Provider: PaymentProviders.Stub,
                DepositAmountCents: 50000,
                DepositNonRefundable: true,
                BalanceDueDaysBeforeEvent: 30,
                Currency: "usd")));

        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not needed"));

        Services.AddSingleton(paymentService);
        Services.AddSingleton(storefrontService);

        // Act
        var cut = RenderComponent<PaymentPage>();

        // Assert
        cut.Markup.Should().Contain("$500.00");
        cut.Markup.Should().Contain("non-refundable");
        cut.Markup.Should().Contain("Proceed to Payment");
        cut.Find("[data-testid='payment-page-hero']").Should().NotBeNull();
        cut.Find("h1#payment-heading").TextContent.Should().Contain("Simple, secure payment");
        cut.Find(".payment-eyebrow").TextContent.Should().Contain("Venue Payment");
        var submitButton = cut.Find("button.btn-luxury[type='submit']");
        submitButton.TextContent.Should().Contain("Pay Now");
        submitButton.GetAttribute("title").Should().Be("Proceed to Payment");
    }

    [Fact]
    public void PaymentPage_WhenAnonymous_RendersSignInRequiredImmediately()
    {
        // Arrange
        this.AddTestAuthorization();

        var paymentService = Substitute.For<IPaymentService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();
        paymentService.GetPublicPolicyAsync(Arg.Any<CancellationToken>())
            .Returns(PaymentResult.Fail<PublicPaymentPolicyResponse>(404, "Not needed"));
        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not needed"));

        Services.AddSingleton(paymentService);
        Services.AddSingleton(storefrontService);

        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo("http://localhost/payment");

        // Act
        var cut = RenderComponent<PaymentPage>();

        // Assert
        cut.Find("[data-testid='signin-required-hero']").Should().NotBeNull();
        cut.Find("a.btn-luxury").GetAttribute("href").Should().Be("/login?ReturnUrl=%2Fpayment");
        cut.FindAll("form#payment-checkout-form").Should().BeEmpty();
    }

    [Fact]
    public void VenueAdminPayments_RendersProviderBadgeAndPaymentHistory()
    {
        // Arrange
        var paymentService = Substitute.For<IPaymentService>();

        paymentService.GetAdminConfigAsync(Arg.Any<CancellationToken>())
            .Returns(PaymentResult.Ok(new PaymentConfigResponse(
                Provider: PaymentProviders.StripeConnect,
                PublishableKey: "pk_test_123",
                ConnectedAccountId: "acct_oasis_123",
                HasSecretKey: false,
                HasWebhookSecret: true,
                DepositAmountCents: 50000,
                DepositNonRefundable: true,
                BalanceDueDaysBeforeEvent: 30)));

        IReadOnlyList<PaymentHistoryItemResponse> history =
        [
            new PaymentHistoryItemResponse(
                Id: Guid.NewGuid(),
                ReservationId: Guid.NewGuid(),
                LeadId: Guid.NewGuid(),
                Provider: PaymentProviders.StripeConnect,
                ExternalCheckoutId: "cs_test_1001",
                ExternalPaymentId: "pi_test_1001",
                PaymentType: PaymentTypes.Deposit,
                AmountCents: 50000,
                Currency: "usd",
                Status: PaymentStatuses.Succeeded,
                TermsAcceptedAtUtc: new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero),
                CreatedAtUtc: new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero))
        ];

        paymentService.GetAdminHistoryAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PaymentResult.Ok(history));

        Services.AddSingleton(paymentService);

        // Act
        var cut = RenderComponent<VenueAdminPayments>();

        // Assert
        cut.Markup.Should().Contain(PaymentProviders.StripeConnect);
        cut.Markup.Should().Contain("$500.00");
        cut.Markup.Should().Contain("cs_test_1001");
        cut.Markup.Should().Contain(PaymentStatuses.Succeeded);
        cut.Find(".eyebrow").TextContent.Should().Contain("Venue Administration");
        cut.Find("[data-testid='venue-admin-payments-hero']").Should().NotBeNull();
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(13);
        cut.Find("button.btn-luxury[type='submit']").TextContent.Should().Contain("Save Payment Configuration");
        cut.Find(".status-badge").TextContent.Should().Contain(PaymentStatuses.Succeeded);
    }
}
