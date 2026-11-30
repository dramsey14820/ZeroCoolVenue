using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

namespace ZeroCoolVenue.Tests.Infrastructure.Providers.Payments;

public sealed class PaymentProviderTests
{
    [Fact]
    public async Task StripePaymentProvider_ConnectAndApiKeysModes_SendExpectedHeadersAndVerifySignature()
    {
        // Arrange
        var capturedRequests = new List<HttpRequestMessage>();
        using var handler = new DelegateHttpMessageHandler(req =>
        {
            capturedRequests.Add(req);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{ "id": "cs_test_999", "url": "https://checkout.stripe.com/c/pay/cs_test_999" }""",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.stripe.com/v1/")
        };

        var httpClientFactory = Substitute.For<IHttpClientFactory>();
        httpClientFactory.CreateClient(StripePaymentProvider.HttpClientName).Returns(httpClient);

        var dpProvider = new EphemeralDataProtectionProvider();
        var protector = dpProvider.CreateProtector(PaymentProviderFactory.SecretProtectorPurpose);

        var factory = new PaymentProviderFactory(
            httpClientFactory,
            Options.Create(new PaymentOptions
            {
                PlatformStripeSecretKey = "sk_platform_test",
                PlatformStripeWebhookSecret = "whsec_platform_test"
            }),
            dpProvider,
            NullLoggerFactory.Instance);

        var connectProvider = factory.CreateProvider(new TenantPaymentProviderConfig(
            Provider: PaymentProviders.StripeConnect,
            ConnectedAccountId: "acct_oasis_123"));

        var apiKeysProvider = factory.CreateProvider(new TenantPaymentProviderConfig(
            Provider: PaymentProviders.StripeApiKeys,
            ProtectedSecretKey: protector.Protect("sk_tenant_secret"),
            ProtectedWebhookSecret: protector.Protect("whsec_tenant_secret")));

        var checkoutReq = new ProviderCheckoutRequest(
            PaymentTypes.Deposit,
            50000,
            "usd",
            "Oasis Grand Hall Deposit",
            "guest@example.com",
            "https://oasisgrandhall.com/payment?status=success",
            "https://oasisgrandhall.com/payment?status=cancel",
            new Dictionary<string, string> { ["tenant_id"] = "t1" });

        // Act
        var connectRes = await connectProvider.CreateCheckoutSessionAsync(checkoutReq);
        var apiKeysRes = await apiKeysProvider.CreateCheckoutSessionAsync(checkoutReq);

        var now = new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);
        const string payload = """{"type":"checkout.session.completed","data":{"object":{"id":"cs_test_999","payment_intent":"pi_777","payment_status":"paid"}}}""";
        var validSig = StripeSignatureVerifier.ComputeHeader(payload, "whsec_tenant_secret", now);
        var verified = apiKeysProvider.TryVerifyAndParseWebhook(payload, validSig, now, out var parsedEvent, out _);
        var tampered = apiKeysProvider.TryVerifyAndParseWebhook(payload + " ", validSig, now, out _, out _);

        // Assert
        connectRes.ExternalCheckoutId.Should().Be("cs_test_999");
        apiKeysRes.ExternalCheckoutId.Should().Be("cs_test_999");

        capturedRequests.Should().HaveCount(2);
        capturedRequests[0].Headers.Authorization!.Parameter.Should().Be("sk_platform_test");
        capturedRequests[0].Headers.GetValues("Stripe-Account").Should().ContainSingle("acct_oasis_123");

        capturedRequests[1].Headers.Authorization!.Parameter.Should().Be("sk_tenant_secret");
        capturedRequests[1].Headers.Contains("Stripe-Account").Should().BeFalse();

        verified.Should().BeTrue();
        parsedEvent.Should().NotBeNull();
        parsedEvent!.PaymentSucceeded.Should().BeTrue();
        parsedEvent.ExternalPaymentId.Should().Be("pi_777");
        tampered.Should().BeFalse();
    }

    private sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
