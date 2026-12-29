using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupPaymentsService
{
    public async Task<SetupResult<StripeConnectWebhookResultDto>> ProcessConnectWebhookAsync(
        string payload,
        string signatureHeader,
        CancellationToken cancellationToken = default)
    {
        var webhookSecret = ResolveConnectWebhookSecret();
        var nowUtc = _timeProvider.GetUtcNow();

        if (!StripeSignatureVerifier.TryVerify(payload ?? string.Empty, signatureHeader ?? string.Empty, webhookSecret, nowUtc, out var sigError))
        {
            return SetupResult.Fail<StripeConnectWebhookResultDto>(
                StatusCodes.Status400BadRequest,
                sigError ?? "Stripe Connect webhook signature verification failed.");
        }

        if (!TryParseConnectWebhookEvent(payload!, out var parsedEvent, out var parseError)
            || parsedEvent is null)
        {
            return SetupResult.Fail<StripeConnectWebhookResultDto>(
                StatusCodes.Status400BadRequest,
                parseError ?? "Invalid Stripe Connect webhook payload.");
        }

        if (!string.Equals(parsedEvent.EventType, "account.updated", StringComparison.Ordinal))
        {
            return SetupResult.Ok(new StripeConnectWebhookResultDto(
                Processed: false,
                EventType: parsedEvent.EventType,
                StripeAccountId: parsedEvent.AccountId,
                TenantId: null,
                NewState: null,
                ChargesEnabled: false));
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var connection = await dbContext.VenueStripeConnections
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                c => c.StripeAccountId == parsedEvent.AccountId
                     && c.State != StripeConnectionStates.Disconnected,
                cancellationToken);

        if (connection is null)
        {
            LogUnknownConnectWebhookAccount(_logger, parsedEvent.AccountId);
            return SetupResult.Fail<StripeConnectWebhookResultDto>(
                StatusCodes.Status404NotFound,
                "No active venue Stripe connection matches the webhook account.");
        }

        if (_tenantContext.IsResolved
            && !_tenantContext.IsPlatformRoot
            && _tenantContext.TenantId.HasValue
            && _tenantContext.TenantId.Value != connection.TenantId)
        {
            LogCrossTenantConnectWebhookRejected(_logger, parsedEvent.AccountId, _tenantContext.TenantId.Value, connection.TenantId);
            return SetupResult.Fail<StripeConnectWebhookResultDto>(
                StatusCodes.Status403Forbidden,
                "Webhook account does not belong to the active venue.");
        }

        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == connection.TenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<StripeConnectWebhookResultDto>(
                StatusCodes.Status404NotFound,
                "Owning venue tenant was not found.");
        }

        ApplyLiveStatus(tenant, connection, parsedEvent.Status, nowUtc);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = connection.TenantId,
            ActorUserId = null,
            ActorRole = "StripeWebhook",
            IsAdminAssist = false,
            Action = "StripeWebhookSynced",
            TargetType = "VenueStripeConnection",
            TargetKey = connection.StripeAccountId,
            Summary = $"Stripe account.updated webhook set state to {connection.State} (charges_enabled={connection.ChargesEnabled}).",
            MetadataJson = JsonSerializer.Serialize(new
            {
                eventId = parsedEvent.EventId,
                accountId = parsedEvent.AccountId,
                state = connection.State,
                chargesEnabled = connection.ChargesEnabled,
                payoutsEnabled = connection.PayoutsEnabled,
                requirementsDueCount = parsedEvent.Status.RequirementsCurrentlyDue.Count
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        LogConnectWebhookProcessed(_logger, connection.TenantId, parsedEvent.AccountId, connection.State, connection.ChargesEnabled);

        return SetupResult.Ok(new StripeConnectWebhookResultDto(
            Processed: true,
            EventType: parsedEvent.EventType,
            StripeAccountId: parsedEvent.AccountId,
            TenantId: connection.TenantId,
            NewState: connection.State,
            ChargesEnabled: connection.ChargesEnabled));
    }

    private string ResolveConnectWebhookSecret()
    {
        if (!string.IsNullOrWhiteSpace(_paymentOptions.PlatformStripeConnectWebhookSecret))
        {
            return _paymentOptions.PlatformStripeConnectWebhookSecret.Trim();
        }

        if (!string.IsNullOrWhiteSpace(_paymentOptions.PlatformStripeWebhookSecret))
        {
            return _paymentOptions.PlatformStripeWebhookSecret.Trim();
        }

        // Fail closed when real Stripe credentials are configured; only allow the
        // local stub webhook secret when running in Stub mode.
        return _stripeConnectClient.IsStubMode
            ? _paymentOptions.StubWebhookSecret
            : string.Empty;
    }

    private static bool TryParseConnectWebhookEvent(
        string payload,
        out ParsedConnectWebhookEvent? parsed,
        out string? errorMessage)
    {
        parsed = null;
        errorMessage = null;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;

            var eventType = root.TryGetProperty("type", out var typeProp) ? typeProp.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(eventType))
            {
                errorMessage = "Stripe Connect webhook payload is missing 'type'.";
                return false;
            }

            var eventId = root.TryGetProperty("id", out var idProp) ? idProp.GetString()?.Trim() : null;
            var eventAccount = root.TryGetProperty("account", out var acctProp) ? acctProp.GetString()?.Trim() : null;
            var eventLiveMode = root.TryGetProperty("livemode", out var liveProp)
                                && liveProp.ValueKind == JsonValueKind.True;

            if (!string.Equals(eventType, "account.updated", StringComparison.Ordinal))
            {
                parsed = new ParsedConnectWebhookEvent(
                    EventId: eventId ?? string.Empty,
                    EventType: eventType,
                    AccountId: eventAccount ?? string.Empty,
                    Status: new StripeConnectAccountStatus(eventAccount ?? string.Empty, false, false, false, eventLiveMode, []));
                return true;
            }

            if (string.IsNullOrWhiteSpace(eventAccount))
            {
                errorMessage = "Stripe Connect account.updated webhook is missing top-level 'account'.";
                return false;
            }

            if (!root.TryGetProperty("data", out var dataProp)
                || !dataProp.TryGetProperty("object", out var objProp)
                || objProp.ValueKind != JsonValueKind.Object)
            {
                errorMessage = "Stripe Connect webhook payload is missing 'data.object'.";
                return false;
            }

            var status = StripeConnectClient.ParseAccountStatus(objProp, eventLiveMode);
            if (!string.Equals(eventAccount, status.AccountId, StringComparison.Ordinal))
            {
                errorMessage = "Stripe Connect webhook 'account' does not match 'data.object.id'.";
                return false;
            }

            parsed = new ParsedConnectWebhookEvent(
                EventId: eventId ?? string.Empty,
                EventType: eventType,
                AccountId: eventAccount,
                Status: status);
            return true;
        }
        catch (JsonException)
        {
            errorMessage = "Stripe Connect webhook payload is not valid JSON.";
            return false;
        }
        catch (InvalidOperationException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private static string ComputeState(bool chargesEnabled, bool detailsSubmitted, IReadOnlyList<string> requirementsDue)
    {
        if (chargesEnabled)
        {
            return StripeConnectionStates.Connected;
        }

        return detailsSubmitted && requirementsDue.Count > 0
            ? StripeConnectionStates.ActionNeeded
            : StripeConnectionStates.Incomplete;
    }

    private static void ApplyLiveStatus(
        Tenant tenant,
        VenueStripeConnection connection,
        StripeConnectAccountStatus liveStatus,
        DateTimeOffset nowUtc)
    {
        var newState = ComputeState(liveStatus.ChargesEnabled, liveStatus.DetailsSubmitted, liveStatus.RequirementsCurrentlyDue);
        connection.State = newState;
        connection.ChargesEnabled = liveStatus.ChargesEnabled;
        connection.PayoutsEnabled = liveStatus.PayoutsEnabled;
        connection.DetailsSubmitted = liveStatus.DetailsSubmitted;
        connection.RequirementsDueJson = JsonSerializer.Serialize(liveStatus.RequirementsCurrentlyDue);
        connection.IsLiveMode = liveStatus.IsLiveMode;
        connection.LastRefreshedAtUtc = nowUtc;
        connection.UpdatedAtUtc = nowUtc;

        if (liveStatus.ChargesEnabled)
        {
            connection.ConnectedAtUtc ??= nowUtc;
            SetTenantStripeConnectProvider(tenant, liveStatus.AccountId);
        }
    }

    private static void SetTenantStripeConnectProvider(Tenant tenant, string accountId)
    {
        var root = ParseJsonObject(tenant.ProviderConfigJson);
        var existingPayments = ParseExistingPayments(root);

        var updated = new TenantPaymentProviderConfig(
            Provider: PaymentProviders.StripeConnect,
            PublishableKey: existingPayments?.PublishableKey,
            ConnectedAccountId: accountId,
            ProtectedSecretKey: null,
            ProtectedWebhookSecret: existingPayments?.ProtectedWebhookSecret);

        root[PaymentsJsonSection] = JsonSerializer.SerializeToNode(updated);
        tenant.ProviderConfigJson = root.ToJsonString();
    }

    private static void ClearTenantStripeConnectProvider(Tenant tenant)
    {
        var root = ParseJsonObject(tenant.ProviderConfigJson);
        var existingPayments = ParseExistingPayments(root);

        var updated = new TenantPaymentProviderConfig(
            Provider: PaymentProviders.Stub,
            PublishableKey: existingPayments?.PublishableKey,
            ConnectedAccountId: null,
            ProtectedSecretKey: null,
            ProtectedWebhookSecret: existingPayments?.ProtectedWebhookSecret);

        root[PaymentsJsonSection] = JsonSerializer.SerializeToNode(updated);
        tenant.ProviderConfigJson = root.ToJsonString();
    }

    private static JsonObject ParseJsonObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(json) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject();
        }
    }

    private static TenantPaymentProviderConfig? ParseExistingPayments(JsonObject root)
    {
        if (!root.TryGetPropertyValue(PaymentsJsonSection, out var section) || section is null)
        {
            return null;
        }

        try
        {
            return section.Deserialize<TenantPaymentProviderConfig>(JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private SetupStripeStatusDto MapStatusDto(
        Tenant tenant,
        VenueStripeConnection? connection,
        bool isOwner,
        bool canEdit,
        bool canManage)
    {
        var state = connection?.State ?? StripeConnectionStates.NotConnected;
        var isStub = _stripeConnectClient.IsStubMode;
        var isLive = !isStub && (connection?.IsLiveMode ?? _stripeConnectClient.IsLiveKeyMode);
        var requirementsDue = DeserializeStringList(connection?.RequirementsDueJson);
        var chargesEnabled = connection?.ChargesEnabled ?? false;
        var payoutsEnabled = connection?.PayoutsEnabled ?? false;
        var detailsSubmitted = connection?.DetailsSubmitted ?? false;
        var blocksGoLive = !(string.Equals(state, StripeConnectionStates.Connected, StringComparison.Ordinal) && chargesEnabled);

        var envLabel = isStub
            ? "Local Stub (Test Mode)"
            : isLive
                ? "Live Mode"
                : "Test Mode";

        var envWarning = isStub
            ? SetupPaymentsCopy.StubModeWarning
            : isLive
                ? SetupPaymentsCopy.LiveModeNotice
                : SetupPaymentsCopy.TestModeWarning;

        var guidance = state switch
        {
            StripeConnectionStates.Connected when chargesEnabled =>
                "Your venue's Stripe account is connected and ready to accept customer deposits and balances.",
            StripeConnectionStates.ActionNeeded =>
                "Stripe needs additional verification details before your venue can accept charges. Continue in Stripe to complete the required items below.",
            StripeConnectionStates.Incomplete =>
                "Stripe onboarding has been started but is not yet finished. Click Continue Stripe Setup to complete verification.",
            StripeConnectionStates.Disconnected =>
                "Stripe was disconnected for this venue. Reconnect a Stripe account before requesting go-live.",
            _ =>
                "Connect your venue's own Stripe account in a few guided steps—never paste API secret keys."
        };

        return new SetupStripeStatusDto(
            TenantId: tenant.Id,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            State: state,
            StripeAccountId: string.Equals(state, StripeConnectionStates.Disconnected, StringComparison.Ordinal)
                ? null
                : connection?.StripeAccountId,
            ChargesEnabled: chargesEnabled,
            PayoutsEnabled: payoutsEnabled,
            DetailsSubmitted: detailsSubmitted,
            RequirementsDue: requirementsDue,
            IsLiveMode: isLive,
            IsStubMode: isStub,
            EnvironmentModeLabel: envLabel,
            EnvironmentWarning: envWarning,
            MoneyFlowDisclosure: SetupPaymentsCopy.MoneyFlowDisclosure,
            CanManageConnection: canManage,
            IsOwner: isOwner,
            CanEdit: canEdit,
            BlocksGoLive: blocksGoLive,
            StatusGuidance: guidance,
            ConnectedAtUtc: connection?.ConnectedAtUtc,
            DisconnectedAtUtc: connection?.DisconnectedAtUtc,
            LastRefreshedAtUtc: connection?.LastRefreshedAtUtc);
    }

    private static List<string> DeserializeStringList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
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

    private sealed record ParsedConnectWebhookEvent(
        string EventId,
        string EventType,
        string AccountId,
        StripeConnectAccountStatus Status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected Stripe Connect webhook for unknown or disconnected account {AccountId}")]
    private static partial void LogUnknownConnectWebhookAccount(ILogger logger, string accountId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected cross-tenant Stripe Connect webhook for account {AccountId}: active tenant {ActiveTenantId} != owning tenant {OwningTenantId}")]
    private static partial void LogCrossTenantConnectWebhookRejected(ILogger logger, string accountId, Guid activeTenantId, Guid owningTenantId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Processed Stripe Connect account.updated webhook for tenant {TenantId} account {AccountId}: {State} (ChargesEnabled={ChargesEnabled})")]
    private static partial void LogConnectWebhookProcessed(ILogger logger, Guid tenantId, string accountId, string state, bool chargesEnabled);
}
