using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Mobile;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupPaymentsService : ISetupPaymentsService
{
    private const string PaymentsJsonSection = "Payments";
    private const int MaxDisconnectReasonLength = 400;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly IStripeConnectClient _stripeConnectClient;
    private readonly ISetupExternalNavigationPolicy _navigationPolicy;
    private readonly PaymentOptions _paymentOptions;
    private readonly TenancyOptions _tenancyOptions;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupPaymentsService> _logger;

    public SetupPaymentsService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IStripeConnectClient stripeConnectClient,
        ISetupExternalNavigationPolicy navigationPolicy,
        IOptions<PaymentOptions> paymentOptions,
        IOptions<TenancyOptions> tenancyOptions,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<SetupPaymentsService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(stripeConnectClient);
        ArgumentNullException.ThrowIfNull(navigationPolicy);
        ArgumentNullException.ThrowIfNull(paymentOptions);
        ArgumentNullException.ThrowIfNull(tenancyOptions);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _stripeConnectClient = stripeConnectClient;
        _navigationPolicy = navigationPolicy;
        _paymentOptions = paymentOptions.Value;
        _tenancyOptions = tenancyOptions.Value;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SetupStripeStatusDto>> GetStatusAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var connection = await dbContext.VenueStripeConnections
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);

        var (isOwner, canEdit, _) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        var canManage = CanManageStripeConnection(isOwner, canEdit);

        return SetupResult.Ok(MapStatusDto(tenant, connection, isOwner, canEdit, canManage));
    }

    public async Task<SetupResult<StartStripeConnectResponse>> StartOrContinueConnectAsync(
        StartStripeConnectRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<StartStripeConnectResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (isOwner, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!CanManageStripeConnection(isOwner, canEdit))
        {
            return SetupResult.Fail<StartStripeConnectResponse>(
                StatusCodes.Status403Forbidden,
                "Only a Venue Owner can connect or manage Stripe payment accounts.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<StartStripeConnectResponse>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var connection = await dbContext.VenueStripeConnections
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);

        var nowUtc = _timeProvider.GetUtcNow();
        var needsNewAccount = connection is null
            || string.IsNullOrWhiteSpace(connection.StripeAccountId)
            || string.Equals(connection.State, StripeConnectionStates.Disconnected, StringComparison.Ordinal);

        string accountId;
        bool isLiveMode;
        if (needsNewAccount)
        {
            StripeConnectAccountStatus created;
            try
            {
                created = await _stripeConnectClient.CreateStandardAccountAsync(
                    tenant.Name,
                    tenant.ContactEmail,
                    tenant.Id,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
            {
                LogStripeUpstreamError(_logger, "CreateStandardAccount", tenantId, ex);
                return SetupResult.Fail<StartStripeConnectResponse>(
                    StatusCodes.Status502BadGateway,
                    "Unable to start Stripe onboarding right now. Please try again in a moment.");
            }

            accountId = created.AccountId;
            isLiveMode = created.IsLiveMode;

            if (connection is null)
            {
                connection = new VenueStripeConnection
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    StripeAccountId = accountId,
                    State = ComputeState(created.ChargesEnabled, created.DetailsSubmitted, created.RequirementsCurrentlyDue),
                    ChargesEnabled = created.ChargesEnabled,
                    PayoutsEnabled = created.PayoutsEnabled,
                    DetailsSubmitted = created.DetailsSubmitted,
                    RequirementsDueJson = JsonSerializer.Serialize(created.RequirementsCurrentlyDue),
                    IsLiveMode = isLiveMode,
                    ConnectedByUserId = _currentUserService.UserId,
                    ConnectedAtUtc = created.ChargesEnabled ? nowUtc : null,
                    LastRefreshedAtUtc = nowUtc,
                    UpdatedAtUtc = nowUtc
                };
                dbContext.VenueStripeConnections.Add(connection);
            }
            else
            {
                connection.StripeAccountId = accountId;
                connection.State = ComputeState(created.ChargesEnabled, created.DetailsSubmitted, created.RequirementsCurrentlyDue);
                connection.ChargesEnabled = created.ChargesEnabled;
                connection.PayoutsEnabled = created.PayoutsEnabled;
                connection.DetailsSubmitted = created.DetailsSubmitted;
                connection.RequirementsDueJson = JsonSerializer.Serialize(created.RequirementsCurrentlyDue);
                connection.IsLiveMode = isLiveMode;
                connection.ConnectedByUserId = _currentUserService.UserId;
                connection.ConnectedAtUtc = created.ChargesEnabled ? nowUtc : null;
                connection.DisconnectedByUserId = null;
                connection.DisconnectedAtUtc = null;
                connection.LastRefreshedAtUtc = nowUtc;
                connection.UpdatedAtUtc = nowUtc;
            }
        }
        else
        {
            accountId = connection!.StripeAccountId!;
            isLiveMode = connection.IsLiveMode;
            connection.UpdatedAtUtc = nowUtc;
        }

        var baseUri = ResolveVenueBaseUri(tenant, request?.ReturnBaseUrl);
        var returnUrl = _navigationPolicy.BuildReturnUrl(baseUri, SetupPaymentsCopy.CallbackPath, tenant.Slug);
        var refreshUrl = _navigationPolicy.BuildReturnUrl(baseUri, SetupPaymentsCopy.SetupPaymentsPath, tenant.Slug);

        StripeConnectAccountLinkResult link;
        try
        {
            link = await _stripeConnectClient.CreateAccountLinkAsync(
                accountId,
                returnUrl,
                refreshUrl,
                cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            LogStripeUpstreamError(_logger, "CreateAccountLink", tenantId, ex);
            return SetupResult.Fail<StartStripeConnectResponse>(
                StatusCodes.Status502BadGateway,
                "Unable to create a Stripe onboarding link right now. Please try again in a moment.");
        }

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "StripeConnectStarted",
            TargetType = "VenueStripeConnection",
            TargetKey = accountId,
            Summary = needsNewAccount
                ? $"Started Standard Stripe Connect onboarding ({accountId})."
                : $"Continued Standard Stripe Connect onboarding ({accountId}).",
            MetadataJson = JsonSerializer.Serialize(new
            {
                accountId,
                isLiveMode = link.IsLiveMode,
                isStubMode = link.IsStubMode
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        LogStripeConnectStarted(_logger, tenantId, accountId, link.IsLiveMode, link.IsStubMode);

        return SetupResult.Ok(new StartStripeConnectResponse(
            StripeAccountId: accountId,
            OnboardingUrl: link.OnboardingUrl,
            State: connection.State,
            IsLiveMode: link.IsLiveMode,
            IsStubMode: link.IsStubMode,
            ExpiresAtUtc: link.ExpiresAtUtc));
    }

    public async Task<SetupResult<SetupStripeStatusDto>> SyncStatusAsync(
        bool fromCallback = false,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (isOwner, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!CanManageStripeConnection(isOwner, canEdit))
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status403Forbidden,
                "Only a Venue Owner can refresh or sync Stripe account readiness.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var connection = await dbContext.VenueStripeConnections
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);

        if (connection is null
            || string.IsNullOrWhiteSpace(connection.StripeAccountId)
            || string.Equals(connection.State, StripeConnectionStates.Disconnected, StringComparison.Ordinal))
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status400BadRequest,
                "No active Stripe Connect onboarding account was found for this venue.");
        }

        StripeConnectAccountStatus liveStatus;
        try
        {
            liveStatus = await _stripeConnectClient.GetAccountStatusAsync(
                connection.StripeAccountId,
                cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            LogStripeUpstreamError(_logger, "GetAccountStatus", tenantId, ex);
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status502BadGateway,
                "Unable to refresh live status from Stripe right now. Please try again in a moment.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        ApplyLiveStatus(tenant, connection, liveStatus, nowUtc);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "StripeConnectSynced",
            TargetType = "VenueStripeConnection",
            TargetKey = connection.StripeAccountId,
            Summary = fromCallback
                ? $"Synced Stripe Connect account on onboarding return: {connection.State}."
                : $"Refreshed Stripe Connect account status: {connection.State}.",
            MetadataJson = JsonSerializer.Serialize(new
            {
                accountId = connection.StripeAccountId,
                state = connection.State,
                chargesEnabled = connection.ChargesEnabled,
                payoutsEnabled = connection.PayoutsEnabled,
                detailsSubmitted = connection.DetailsSubmitted,
                isLiveMode = connection.IsLiveMode,
                requirementsDueCount = liveStatus.RequirementsCurrentlyDue.Count
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        LogStripeStatusSynced(_logger, tenantId, connection.StripeAccountId, connection.State, connection.ChargesEnabled);

        return SetupResult.Ok(MapStatusDto(tenant, connection, isOwner, canEdit, canManage: true));
    }

    public async Task<SetupResult<SetupStripeStatusDto>> DisconnectAsync(
        DisconnectStripeRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (isOwner, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!CanManageStripeConnection(isOwner, canEdit))
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status403Forbidden,
                "Only a Venue Owner can disconnect Stripe payments.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var connection = await dbContext.VenueStripeConnections
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);

        if (connection is null
            || string.IsNullOrWhiteSpace(connection.StripeAccountId)
            || string.Equals(connection.State, StripeConnectionStates.Disconnected, StringComparison.Ordinal))
        {
            return SetupResult.Fail<SetupStripeStatusDto>(
                StatusCodes.Status400BadRequest,
                "This venue does not currently have a connected Stripe account.");
        }

        var previousAccountId = connection.StripeAccountId;
        await _stripeConnectClient.DeauthorizeOrDisconnectAsync(previousAccountId, cancellationToken);

        var nowUtc = _timeProvider.GetUtcNow();
        var reason = NormalizeOptional(request?.Reason, MaxDisconnectReasonLength);

        connection.State = StripeConnectionStates.Disconnected;
        connection.ChargesEnabled = false;
        connection.PayoutsEnabled = false;
        connection.DetailsSubmitted = false;
        connection.RequirementsDueJson = "[]";
        connection.DisconnectedByUserId = _currentUserService.UserId;
        connection.DisconnectedAtUtc = nowUtc;
        connection.LastRefreshedAtUtc = nowUtc;
        connection.UpdatedAtUtc = nowUtc;

        ClearTenantStripeConnectProvider(tenant);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "StripeDisconnected",
            TargetType = "VenueStripeConnection",
            TargetKey = previousAccountId,
            Summary = string.IsNullOrWhiteSpace(reason)
                ? $"Disconnected Stripe account ({previousAccountId})."
                : $"Disconnected Stripe account ({previousAccountId}): {reason}",
            MetadataJson = JsonSerializer.Serialize(new { previousAccountId, reason }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        LogStripeDisconnected(_logger, tenantId, previousAccountId);

        return SetupResult.Ok(MapStatusDto(tenant, connection, isOwner, canEdit, canManage: true));
    }

    private bool TryGetTenantId(out Guid tenantId)
    {
        if (_tenantContext.IsResolved && !_tenantContext.IsPlatformRoot && _tenantContext.TenantId.HasValue)
        {
            tenantId = _tenantContext.TenantId.Value;
            return true;
        }

        tenantId = Guid.Empty;
        return false;
    }

    private bool CanManageStripeConnection(bool isOwner, bool canEdit) =>
        isOwner || (_policyOptions.StaffCanCommitOwnerActions && canEdit);

    private async Task<(bool IsOwner, bool CanEdit, string ActorRole)> ResolveActorCapabilitiesAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.IsAdministrator)
        {
            return (IsOwner: true, CanEdit: true, ActorRole: AppRoles.Administrator);
        }

        if (!_currentUserService.UserId.HasValue)
        {
            return (IsOwner: false, CanEdit: false, ActorRole: "Unknown");
        }

        var membership = await _membershipService.GetMembershipAsync(
            _currentUserService.UserId.Value,
            tenantId,
            cancellationToken);

        if (membership is null || !membership.IsActive)
        {
            return (IsOwner: false, CanEdit: false, ActorRole: "None");
        }

        var isOwner = VenueMembershipRoles.IsOwner(membership.Role);
        var canEdit = VenueMembershipRoles.CanWrite(membership.Role);
        return (isOwner, canEdit, membership.Role);
    }

    private Uri ResolveVenueBaseUri(Tenant tenant, string? requestedReturnBaseUrl)
    {
        var baseDomain = string.IsNullOrWhiteSpace(_tenancyOptions.PlatformBaseDomain)
            ? "zerocoolvenue.com"
            : _tenancyOptions.PlatformBaseDomain.Trim().TrimStart('.');
        var canonicalHost = $"{tenant.Slug}.{baseDomain}";

        if (!string.IsNullOrWhiteSpace(requestedReturnBaseUrl)
            && Uri.TryCreate(requestedReturnBaseUrl.Trim(), UriKind.Absolute, out var candidate))
        {
            var isLocalHost = string.Equals(candidate.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.Host, "10.0.2.2", StringComparison.OrdinalIgnoreCase);

            var isAllowedLocal = isLocalHost
                && (string.Equals(candidate.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));

            var isAllowedVenueHttps = string.Equals(candidate.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(candidate.Host, canonicalHost, StringComparison.OrdinalIgnoreCase)
                    || tenant.Domains.Any(d =>
                        string.Equals(d.VerificationStatus, DomainVerificationStatuses.Verified, StringComparison.Ordinal)
                        && string.Equals(d.HostName, candidate.Host, StringComparison.OrdinalIgnoreCase)));

            if (isAllowedLocal || isAllowedVenueHttps)
            {
                return candidate;
            }
        }

        return new Uri($"https://{canonicalHost}", UriKind.Absolute);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stripe Connect upstream call {Operation} failed for tenant {TenantId}")]
    private static partial void LogStripeUpstreamError(ILogger logger, string operation, Guid tenantId, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Started Stripe Connect onboarding for tenant {TenantId} account {AccountId} (Live={IsLiveMode}, Stub={IsStubMode})")]
    private static partial void LogStripeConnectStarted(ILogger logger, Guid tenantId, string accountId, bool isLiveMode, bool isStubMode);

    [LoggerMessage(Level = LogLevel.Information, Message = "Synced Stripe Connect status for tenant {TenantId} account {AccountId}: {State} (ChargesEnabled={ChargesEnabled})")]
    private static partial void LogStripeStatusSynced(ILogger logger, Guid tenantId, string accountId, string state, bool chargesEnabled);

    [LoggerMessage(Level = LogLevel.Information, Message = "Disconnected Stripe Connect account {AccountId} for tenant {TenantId}")]
    private static partial void LogStripeDisconnected(ILogger logger, Guid tenantId, string accountId);
}
