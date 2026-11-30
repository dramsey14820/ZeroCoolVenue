using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

public static class StripeSignatureVerifier
{
    private const long DefaultToleranceSeconds = 300;

    public static string ComputeHeader(string payload, string webhookSecret, DateTimeOffset timestampUtc)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookSecret);

        var unixTs = timestampUtc.ToUnixTimeSeconds();
        var signatureHex = ComputeSignatureHex(unixTs, payload, webhookSecret);
        return $"t={unixTs},v1={signatureHex}";
    }

    public static bool TryVerify(
        string payload,
        string signatureHeader,
        string webhookSecret,
        DateTimeOffset utcNow,
        out string? errorMessage)
    {
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(signatureHeader))
        {
            errorMessage = "Missing Stripe-Signature header.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(webhookSecret))
        {
            errorMessage = "Webhook signing secret is not configured.";
            return false;
        }

        long? timestamp = null;
        var v1Signatures = new List<string>();

        foreach (var part in signatureHeader.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var idx = part.IndexOf('=', StringComparison.Ordinal);
            if (idx <= 0 || idx >= part.Length - 1)
            {
                continue;
            }

            var key = part[..idx].Trim();
            var value = part[(idx + 1)..].Trim();

            if (string.Equals(key, "t", StringComparison.Ordinal)
                && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTs))
            {
                timestamp = parsedTs;
            }
            else if (string.Equals(key, "v1", StringComparison.Ordinal))
            {
                v1Signatures.Add(value);
            }
        }

        if (!timestamp.HasValue || v1Signatures.Count == 0)
        {
            errorMessage = "Invalid Stripe-Signature header format.";
            return false;
        }

        var deltaSeconds = Math.Abs(utcNow.ToUnixTimeSeconds() - timestamp.Value);
        if (deltaSeconds > DefaultToleranceSeconds)
        {
            errorMessage = "Stripe webhook signature timestamp is outside the allowed tolerance window.";
            return false;
        }

        var expectedBytes = Convert.FromHexString(ComputeSignatureHex(timestamp.Value, payload, webhookSecret));
        foreach (var sig in v1Signatures)
        {
            try
            {
                var candidateBytes = Convert.FromHexString(sig);
                if (candidateBytes.Length == expectedBytes.Length
                    && CryptographicOperations.FixedTimeEquals(candidateBytes, expectedBytes))
                {
                    return true;
                }
            }
            catch (FormatException)
            {
            }
        }

        errorMessage = "Stripe webhook signature verification failed.";
        return false;
    }

    public static bool TryParseStripeEvent(string payload, out VerifiedWebhookEvent? webhookEvent, out string? errorMessage)
    {
        webhookEvent = null;
        errorMessage = null;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;

            var eventType = root.TryGetProperty("type", out var typeProp) ? typeProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(eventType))
            {
                errorMessage = "Webhook payload is missing event 'type'.";
                return false;
            }

            if (!root.TryGetProperty("data", out var dataProp)
                || !dataProp.TryGetProperty("object", out var objProp))
            {
                errorMessage = "Webhook payload is missing 'data.object'.";
                return false;
            }

            var externalCheckoutId = objProp.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(externalCheckoutId))
            {
                errorMessage = "Webhook payload is missing checkout session 'id'.";
                return false;
            }

            var externalPaymentId = objProp.TryGetProperty("payment_intent", out var piProp)
                ? piProp.GetString()
                : null;

            var paymentStatus = objProp.TryGetProperty("payment_status", out var psProp)
                ? psProp.GetString()
                : null;

            var succeeded = string.Equals(eventType, "checkout.session.completed", StringComparison.Ordinal)
                            && (string.IsNullOrWhiteSpace(paymentStatus)
                                || string.Equals(paymentStatus, "paid", StringComparison.OrdinalIgnoreCase));

            webhookEvent = new VerifiedWebhookEvent(
                EventType: eventType,
                ExternalCheckoutId: externalCheckoutId,
                ExternalPaymentId: string.IsNullOrWhiteSpace(externalPaymentId) ? $"pi_{externalCheckoutId}" : externalPaymentId,
                PaymentSucceeded: succeeded);
            return true;
        }
        catch (JsonException)
        {
            errorMessage = "Webhook payload is not valid JSON.";
            return false;
        }
    }

    private static string ComputeSignatureHex(long timestamp, string payload, string secret)
    {
        var signedPayload = $"{timestamp}.{payload}";
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var payloadBytes = Encoding.UTF8.GetBytes(signedPayload);
        var hash = HMACSHA256.HashData(keyBytes, payloadBytes);
        return Convert.ToHexStringLower(hash);
    }
}
