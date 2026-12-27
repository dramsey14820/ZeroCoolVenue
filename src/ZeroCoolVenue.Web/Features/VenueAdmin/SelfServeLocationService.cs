using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.VenueAdmin;

public sealed partial class SelfServeLocationService : ISelfServeLocationService
{
    private const string SelfServeDisabledMessage =
        "Self-serve location creation is currently disabled. Contact platform support to add a new location.";

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly ISaasBillingService _saasBillingService;
    private readonly IPlatformMultiVenueService _platformMultiVenueService;
    private readonly MultiVenueOptions _multiVenueOptions;
    private readonly ILogger<SelfServeLocationService> _logger;

    public SelfServeLocationService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        ISaasBillingService saasBillingService,
        IPlatformMultiVenueService platformMultiVenueService,
        IOptions<MultiVenueOptions> multiVenueOptions,
        ILogger<SelfServeLocationService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(saasBillingService);
        ArgumentNullException.ThrowIfNull(platformMultiVenueService);
        ArgumentNullException.ThrowIfNull(multiVenueOptions);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _saasBillingService = saasBillingService;
        _platformMultiVenueService = platformMultiVenueService;
        _multiVenueOptions = multiVenueOptions.Value;
        _logger = logger;
    }

    public bool IsSelfServeEnabled => _multiVenueOptions.AllowSelfServeVenueCreation;

    public async Task<VenueAdminResult<SelfServeLocationQuoteResponse>> GetAddLocationQuoteAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VenueAdminResult.Fail<SelfServeLocationQuoteResponse>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        var venues = await _membershipService.GetUserVenuesAsync(
            _currentUserService.UserId.Value,
            includeInactiveTenants: false,
            cancellationToken);

        var ownedCount = venues.Count(v => VenueMembershipRoles.IsOwner(v.Role));
        var projectedCount = Math.Max(1, ownedCount) + 1;
        var quote = _saasBillingService.QuoteForVenue(projectedCount);

        return VenueAdminResult.Ok(new SelfServeLocationQuoteResponse(
            SelfServeEnabled: _multiVenueOptions.AllowSelfServeVenueCreation,
            CurrentOwnedVenueCount: ownedCount,
            ProjectedVenueCount: projectedCount,
            Quote: quote,
            DisabledReason: _multiVenueOptions.AllowSelfServeVenueCreation ? null : SelfServeDisabledMessage));
    }

    public async Task<VenueAdminResult<SelfServeAddLocationResponse>> CreateLocationWithSaasCheckoutAsync(
        SelfServeAddLocationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VenueAdminResult.Fail<SelfServeAddLocationResponse>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        var currentUserId = _currentUserService.UserId.Value;

        if (!_multiVenueOptions.AllowSelfServeVenueCreation)
        {
            LogSelfServeBlocked(_logger, currentUserId, "disabled-by-config");
            return VenueAdminResult.Fail<SelfServeAddLocationResponse>(
                StatusCodes.Status403Forbidden,
                SelfServeDisabledMessage);
        }

        if (_currentUserService.IsAdministrator || _currentUserService.IsInRole(AppRoles.Vendor))
        {
            LogSelfServeBlocked(_logger, currentUserId, "unsupported-account-role");
            return VenueAdminResult.Fail<SelfServeAddLocationResponse>(
                StatusCodes.Status403Forbidden,
                "Only venue owner accounts can add locations through self-serve checkout.");
        }

        if (_tenantContext.IsResolved && _tenantContext.TenantId.HasValue)
        {
            var isOwnerOfActive = await _membershipService.HasAccessAsync(
                currentUserId,
                _tenantContext.TenantId.Value,
                VenueMembershipRoles.Owner,
                cancellationToken);
            if (!isOwnerOfActive)
            {
                LogSelfServeBlocked(_logger, currentUserId, "not-owner-of-active-venue");
                return VenueAdminResult.Fail<SelfServeAddLocationResponse>(
                    StatusCodes.Status403Forbidden,
                    "Only an Owner of the active venue can purchase and add a new location.");
            }
        }

        var accessibleVenues = await _membershipService.GetUserVenuesAsync(
            currentUserId,
            includeInactiveTenants: false,
            cancellationToken);
        var ownedCount = accessibleVenues.Count(v => VenueMembershipRoles.IsOwner(v.Role));
        if (ownedCount == 0)
        {
            LogSelfServeBlocked(_logger, currentUserId, "no-owned-venues");
            return VenueAdminResult.Fail<SelfServeAddLocationResponse>(
                StatusCodes.Status403Forbidden,
                "Only an active venue Owner can add a new location.");
        }

        if (!request.AcceptedSaasTerms)
        {
            return VenueAdminResult.Fail<SelfServeAddLocationResponse>(
                StatusCodes.Status400BadRequest,
                "You must accept the ZeroCoolVenue software subscription terms to add a location.");
        }

        string? ownerEmail;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            ownerEmail = await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == currentUserId && u.IsActive)
                .Select(u => u.Email)
                .FirstOrDefaultAsync(cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(ownerEmail))
        {
            return VenueAdminResult.Fail<SelfServeAddLocationResponse>(
                StatusCodes.Status404NotFound,
                "Active owner account email was not found.");
        }

        var projectedCount = ownedCount + 1;
        var quote = _saasBillingService.QuoteForVenue(projectedCount);

        var provisionResult = await _platformMultiVenueService.AddVenueForExistingOwnerAsync(
            new AddVenueForOwnerRequest(
                OwnerEmail: ownerEmail,
                Name: request.Name,
                Slug: request.Slug,
                PrimaryHostName: request.PrimaryHostName,
                TimeZoneId: string.IsNullOrWhiteSpace(request.TimeZoneId) ? "America/Chicago" : request.TimeZoneId,
                ContactPhone: request.ContactPhone,
                ContactEmail: request.ContactEmail,
                AddressLine: request.AddressLine,
                CityStateZip: request.CityStateZip,
                PlanCode: quote.PlanCode),
            cancellationToken);

        if (!provisionResult.Succeeded || provisionResult.Value is null)
        {
            return VenueAdminResult.Fail<SelfServeAddLocationResponse>(
                provisionResult.StatusCode,
                provisionResult.ErrorMessage ?? "Unable to create new venue location.");
        }

        var createdVenue = provisionResult.Value;
        var subResult = await _saasBillingService.GetVenueSubscriptionAsync(createdVenue.Id, cancellationToken);
        if (!subResult.Succeeded || subResult.Value is null)
        {
            return VenueAdminResult.Fail<SelfServeAddLocationResponse>(
                StatusCodes.Status500InternalServerError,
                "Venue was created but its SaaS subscription could not be loaded.");
        }

        var rawSessionId = $"cs_saas_{createdVenue.Slug}_{Guid.NewGuid():N}";
        var sessionId = rawSessionId.Length <= 64 ? rawSessionId : rawSessionId[..64];

        LogSelfServeCreated(_logger, currentUserId, createdVenue.Id, createdVenue.Slug, quote.PlanCode, quote.EffectiveMonthlyPriceCentsPerVenue);

        return VenueAdminResult.Ok(
            new SelfServeAddLocationResponse(
                CheckoutSessionId: sessionId,
                AppliedQuote: quote,
                Venue: createdVenue,
                Subscription: subResult.Value),
            StatusCodes.Status201Created);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Blocked self-serve add-location attempt by user {UserId}: {Reason}")]
    private static partial void LogSelfServeBlocked(ILogger logger, Guid userId, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Owner {UserId} provisioned self-serve location {TenantId} ({Slug}) on plan {PlanCode} at {PriceCents} cents/mo")]
    private static partial void LogSelfServeCreated(ILogger logger, Guid userId, Guid tenantId, string slug, string planCode, int priceCents);
}
