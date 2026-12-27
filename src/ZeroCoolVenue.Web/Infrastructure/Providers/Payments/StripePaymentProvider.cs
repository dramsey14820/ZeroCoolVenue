using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

public sealed class StripePaymentProvider : IPaymentProvider
{
    public const string HttpClientName = "StripePayments";

    private readonly HttpClient _httpClient;
    private readonly string _providerMode;
    private readonly string _secretKey;
    private readonly string _webhookSecret;
    private readonly string? _connectedAccountId;

    public StripePaymentProvider(
        HttpClient httpClient,
        string providerMode,
        string secretKey,
        string webhookSecret,
        string? connectedAccountId = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerMode);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookSecret);

        _httpClient = httpClient;
        _providerMode = providerMode;
        _secretKey = secretKey.Trim();
        _webhookSecret = webhookSecret.Trim();
        _connectedAccountId = string.IsNullOrWhiteSpace(connectedAccountId) ? null : connectedAccountId.Trim();
    }

    public string ProviderName => _providerMode;

    public async Task<ProviderCheckoutResult> CreateCheckoutSessionAsync(
        ProviderCheckoutRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("mode", "payment"),
            new("success_url", request.SuccessUrl),
            new("cancel_url", request.CancelUrl),
            new("customer_email", request.CustomerEmail)
        };

        if (request.LineItems is { Count: > 0 })
        {
            for (var i = 0; i < request.LineItems.Count; i++)
            {
                var item = request.LineItems[i];
                formFields.Add(new KeyValuePair<string, string>($"line_items[{i}][quantity]", Math.Max(1, item.Quantity).ToString(CultureInfo.InvariantCulture)));
                formFields.Add(new KeyValuePair<string, string>($"line_items[{i}][price_data][currency]", request.Currency.ToLowerInvariant()));
                formFields.Add(new KeyValuePair<string, string>($"line_items[{i}][price_data][unit_amount]", item.UnitAmountCents.ToString(CultureInfo.InvariantCulture)));
                formFields.Add(new KeyValuePair<string, string>($"line_items[{i}][price_data][product_data][name]", item.Name));
                if (!string.IsNullOrWhiteSpace(item.Description))
                {
                    formFields.Add(new KeyValuePair<string, string>($"line_items[{i}][price_data][product_data][description]", item.Description));
                }
            }
        }
        else
        {
            formFields.Add(new KeyValuePair<string, string>("line_items[0][quantity]", "1"));
            formFields.Add(new KeyValuePair<string, string>("line_items[0][price_data][currency]", request.Currency.ToLowerInvariant()));
            formFields.Add(new KeyValuePair<string, string>("line_items[0][price_data][unit_amount]", request.AmountCents.ToString(CultureInfo.InvariantCulture)));
            formFields.Add(new KeyValuePair<string, string>("line_items[0][price_data][product_data][name]", request.Description));
        }

        foreach (var (key, value) in request.Metadata)
        {
            formFields.Add(new KeyValuePair<string, string>($"metadata[{key}]", value));
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "checkout/sessions");
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _secretKey);
        if (!string.IsNullOrWhiteSpace(_connectedAccountId))
        {
            httpRequest.Headers.Add("Stripe-Account", _connectedAccountId);
        }

        httpRequest.Content = new FormUrlEncodedContent(formFields);

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = doc.RootElement;

        var sessionId = root.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
        var url = root.TryGetProperty("url", out var urlProp) ? urlProp.GetString() : null;

        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException("Stripe Checkout Session response did not include 'id' and 'url'.");
        }

        return new ProviderCheckoutResult(ProviderName, sessionId, url);
    }

    public async Task<ProviderRefundResult> CreateRefundAsync(
        ProviderRefundRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ExternalPaymentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.IdempotencyKey);

        if (request.AmountCents <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Refund amount must be positive.");
        }

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("payment_intent", request.ExternalPaymentId.Trim()),
            new("amount", request.AmountCents.ToString(CultureInfo.InvariantCulture)),
            new("reason", string.IsNullOrWhiteSpace(request.Reason) ? "requested_by_customer" : request.Reason.Trim())
        };

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "refunds");
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _secretKey);
        httpRequest.Headers.Add("Idempotency-Key", request.IdempotencyKey.Trim());
        if (!string.IsNullOrWhiteSpace(_connectedAccountId))
        {
            httpRequest.Headers.Add("Stripe-Account", _connectedAccountId);
        }

        httpRequest.Content = new FormUrlEncodedContent(formFields);

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = doc.RootElement;

        var refundId = root.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
        var status = root.TryGetProperty("status", out var statusProp) ? statusProp.GetString() : "succeeded";

        if (string.IsNullOrWhiteSpace(refundId))
        {
            throw new InvalidOperationException("Stripe Refund response did not include 'id'.");
        }

        return new ProviderRefundResult(ProviderName, refundId, request.AmountCents, status ?? "succeeded");
    }

    public bool TryVerifyAndParseWebhook(
        string payload,
        string signatureHeader,
        DateTimeOffset utcNow,
        out VerifiedWebhookEvent? webhookEvent,
        out string? errorMessage)
    {
        webhookEvent = null;

        if (!StripeSignatureVerifier.TryVerify(payload, signatureHeader, _webhookSecret, utcNow, out errorMessage))
        {
            return false;
        }

        return StripeSignatureVerifier.TryParseStripeEvent(payload, out webhookEvent, out errorMessage);
    }
}
