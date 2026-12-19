using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed record DnsLookupResult(
    bool Succeeded,
    IReadOnlyList<string> Records,
    string? ErrorMessage = null);

public interface IDnsRecordLookup
{
    Task<DnsLookupResult> GetCnameRecordsAsync(string hostName, CancellationToken cancellationToken = default);
    Task<DnsLookupResult> GetTxtRecordsAsync(string hostName, CancellationToken cancellationToken = default);
}

public sealed partial class DohDnsRecordLookup : IDnsRecordLookup
{
    public const string HttpClientName = "DnsOverHttps";

    private const int CnameTypeCode = 5;
    private const int TxtTypeCode = 16;
    private const int DnsNoError = 0;
    private const int DnsNxDomain = 3;
    private const int MaxResponseBytes = 64 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TenancyOptions _tenancyOptions;

    public DohDnsRecordLookup(
        IHttpClientFactory httpClientFactory,
        IOptions<TenancyOptions> tenancyOptions)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(tenancyOptions);

        _httpClientFactory = httpClientFactory;
        _tenancyOptions = tenancyOptions.Value;
    }

    [GeneratedRegex("^[a-z0-9_.-]{1,255}$", RegexOptions.CultureInvariant)]
    private static partial Regex DnsHostCharsRegex();

    public Task<DnsLookupResult> GetCnameRecordsAsync(
        string hostName,
        CancellationToken cancellationToken = default) =>
        QueryAsync(hostName, "CNAME", CnameTypeCode, cancellationToken);

    public Task<DnsLookupResult> GetTxtRecordsAsync(
        string hostName,
        CancellationToken cancellationToken = default) =>
        QueryAsync(hostName, "TXT", TxtTypeCode, cancellationToken);

    private async Task<DnsLookupResult> QueryAsync(
        string hostName,
        string recordTypeName,
        int expectedTypeCode,
        CancellationToken cancellationToken)
    {
        var normalizedHost = NormalizeAndValidateHostName(hostName);
        if (normalizedHost is null)
        {
            return new DnsLookupResult(false, [], "Invalid DNS hostname.");
        }

        if (!Uri.TryCreate(_tenancyOptions.DnsOverHttpsEndpoint, UriKind.Absolute, out var endpointUri)
            || !string.Equals(endpointUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return new DnsLookupResult(false, [], "DNS-over-HTTPS endpoint must be a valid HTTPS URI.");
        }

        var separator = string.IsNullOrEmpty(endpointUri.Query) ? "?" : "&";
        var requestUri = $"{endpointUri.AbsoluteUri}{separator}name={Uri.EscapeDataString(normalizedHost)}&type={recordTypeName}";

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            request.Headers.TryAddWithoutValidation("Accept", "application/dns-json");

            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new DnsLookupResult(false, [], $"DNS resolver returned HTTP {(int)response.StatusCode}.");
            }

            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                return new DnsLookupResult(false, [], "DNS resolver response exceeded maximum allowed size.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var boundedBytes = await ReadBoundedAsync(stream, MaxResponseBytes, cancellationToken);
            if (boundedBytes is null)
            {
                return new DnsLookupResult(false, [], "DNS resolver response exceeded maximum allowed size.");
            }

            var payload = JsonSerializer.Deserialize<DohResponse>(boundedBytes, JsonOptions);
            if (payload is null)
            {
                return new DnsLookupResult(false, [], "DNS resolver returned an empty response.");
            }

            if (payload.Status == DnsNxDomain)
            {
                return new DnsLookupResult(true, []);
            }

            if (payload.Status != DnsNoError)
            {
                return new DnsLookupResult(false, [], $"DNS resolver returned status {payload.Status}.");
            }

            if (payload.Answer is null || payload.Answer.Count == 0)
            {
                return new DnsLookupResult(true, []);
            }

            var records = new List<string>();
            foreach (var answer in payload.Answer)
            {
                if (answer.Type != expectedTypeCode || string.IsNullOrWhiteSpace(answer.Data))
                {
                    continue;
                }

                var parsed = expectedTypeCode == TxtTypeCode
                    ? ParseTxtData(answer.Data)
                    : answer.Data.Trim().TrimEnd('.').ToLowerInvariant();

                if (!string.IsNullOrWhiteSpace(parsed))
                {
                    records.Add(parsed);
                }
            }

            return new DnsLookupResult(true, records);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new DnsLookupResult(false, [], "DNS lookup timed out.");
        }
        catch (HttpRequestException)
        {
            return new DnsLookupResult(false, [], "DNS resolver request failed.");
        }
        catch (JsonException)
        {
            return new DnsLookupResult(false, [], "DNS resolver returned malformed JSON.");
        }
    }

    private static async Task<byte[]?> ReadBoundedAsync(
        Stream stream,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        var totalRead = 0;

        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }
    }

    private static string? NormalizeAndValidateHostName(string? hostName)
    {
        if (string.IsNullOrWhiteSpace(hostName))
        {
            return null;
        }

        var normalized = hostName.Trim().TrimEnd('.').ToLowerInvariant();
        if (normalized.Length == 0 || normalized.Length > 255 || !normalized.Contains('.', StringComparison.Ordinal))
        {
            return null;
        }

        if (!DnsHostCharsRegex().IsMatch(normalized) || normalized.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        var labels = normalized.Split('.');
        foreach (var label in labels)
        {
            if (label.Length == 0 || label.Length > 63)
            {
                return null;
            }

            if (label.StartsWith('-') || label.EndsWith('-'))
            {
                return null;
            }
        }

        return normalized;
    }

    private static string ParseTxtData(string rawData)
    {
        var trimmed = rawData.Trim();
        if (!trimmed.Contains('"', StringComparison.Ordinal))
        {
            return trimmed;
        }

        var builder = new StringBuilder(trimmed.Length);
        var inQuotes = false;
        var escaping = false;

        foreach (var ch in trimmed)
        {
            if (escaping)
            {
                builder.Append(ch);
                escaping = false;
                continue;
            }

            if (inQuotes && ch == '\\')
            {
                escaping = true;
                continue;
            }

            if (ch == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (inQuotes)
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private sealed class DohResponse
    {
        [JsonPropertyName("Status")]
        public int Status { get; init; }

        [JsonPropertyName("Answer")]
        public List<DohAnswer>? Answer { get; init; }
    }

    private sealed class DohAnswer
    {
        [JsonPropertyName("type")]
        public int Type { get; init; }

        [JsonPropertyName("data")]
        public string? Data { get; init; }
    }
}
