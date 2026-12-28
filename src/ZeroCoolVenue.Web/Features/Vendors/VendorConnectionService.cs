using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed partial class VendorConnectionService : IVendorConnectionService
{
    private const int MaxVenuesPerApplyBatch = 25;

    private static readonly HashSet<string> AllowedCategories = new(VendorCategories.All, StringComparer.Ordinal);

    private static readonly HashSet<string> AllowedStatuses = new(StringComparer.Ordinal)
    {
        VendorConnectionStatuses.Pending,
        VendorConnectionStatuses.Approved,
        VendorConnectionStatuses.Declined,
        VendorConnectionStatuses.Expired,
        VendorConnectionStatuses.Cancelled
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly INotificationService _notificationService;
    private readonly TenancyOptions _tenancyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VendorConnectionService> _logger;
    private readonly IVenueMembershipService? _venueMembershipService;

    public VendorConnectionService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        INotificationService notificationService,
        IOptions<TenancyOptions> tenancyOptions,
        TimeProvider timeProvider,
        ILogger<VendorConnectionService> logger,
        IVenueMembershipService? venueMembershipService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(tenancyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _notificationService = notificationService;
        _tenancyOptions = tenancyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
        _venueMembershipService = venueMembershipService;
    }

    public async Task<VendorResult<ApplyToVenuesResponse>> ApplyToVenuesAsync(
        ApplyToVenuesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<ApplyToVenuesResponse>(authError.Value.StatusCode, authError.Value.Message);
        }

        var distinctVenueIds = (request.VenueTenantIds ?? [])
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctVenueIds.Count == 0)
        {
            return VendorResult.Fail<ApplyToVenuesResponse>(
                StatusCodes.Status400BadRequest,
                "Select at least one venue to apply to.");
        }

        if (distinctVenueIds.Count > MaxVenuesPerApplyBatch)
        {
            return VendorResult.Fail<ApplyToVenuesResponse>(
                StatusCodes.Status400BadRequest,
                $"You can apply to at most {MaxVenuesPerApplyBatch} venues at a time.");
        }

        var messageError = ValidateOptionalText(request.Message, "Message", 1000);
        if (messageError is not null)
        {
            return VendorResult.Fail<ApplyToVenuesResponse>(StatusCodes.Status400BadRequest, messageError);
        }

        var expiryDays = Math.Clamp(request.ExpiryDays <= 0 ? 14 : request.ExpiryDays, 1, 60);
        var now = _timeProvider.GetUtcNow();
        var expiresAtUtc = now.AddDays(expiryDays);

        VendorAccount? account;
        List<Tenant> activeVenues;
        var pendingToCreate = new List<(VendorConnectionRequest Entity, Tenant Venue, string RawToken, string RelativeUrl, string? RecipientEmail)>();
        var skippedAlreadyConnected = new List<Guid>();
        var skippedPending = new List<Guid>();

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            account = await dbContext.VendorAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

            if (account is null)
            {
                return VendorResult.Fail<ApplyToVenuesResponse>(
                    StatusCodes.Status404NotFound,
                    "Vendor marketplace profile not found.");
            }

            var proposedCategory = ResolveCategory(request.ProposedCategory, account.PrimaryCategory);
            if (proposedCategory is null)
            {
                return VendorResult.Fail<ApplyToVenuesResponse>(
                    StatusCodes.Status400BadRequest,
                    $"Category must be one of: {string.Join(", ", VendorCategories.All)}.");
            }

            activeVenues = await dbContext.Tenants
                .AsNoTracking()
                .Include(t => t.Domains)
                .Where(t => distinctVenueIds.Contains(t.Id) && t.IsActive)
                .ToListAsync(cancellationToken);

            if (activeVenues.Count == 0)
            {
                return VendorResult.Fail<ApplyToVenuesResponse>(
                    StatusCodes.Status404NotFound,
                    "None of the selected active venues were found.");
            }

            var activeVenueIds = activeVenues.Select(t => t.Id).ToList();

            var existingLinks = await dbContext.VenueVendors
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(v => v.VendorAccountId == account.Id && activeVenueIds.Contains(v.TenantId))
                .ToListAsync(cancellationToken);

            var approvedVenueIds = existingLinks
                .Where(v => string.Equals(v.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal))
                .Select(v => v.TenantId)
                .ToHashSet();

            var existingRequests = await dbContext.VendorConnectionRequests
                .Where(r => r.VendorAccountId == account.Id
                            && activeVenueIds.Contains(r.TenantId)
                            && r.Status == VendorConnectionStatuses.Pending)
                .ToListAsync(cancellationToken);

            var activePendingVenueIds = new HashSet<Guid>();
            var expiredAny = false;
            foreach (var existing in existingRequests)
            {
                if (existing.ExpiresAtUtc <= now)
                {
                    existing.Status = VendorConnectionStatuses.Expired;
                    existing.UpdatedAtUtc = now;
                    expiredAny = true;
                }
                else if (string.Equals(existing.Direction, VendorConnectionDirections.VendorToVenue, StringComparison.Ordinal))
                {
                    activePendingVenueIds.Add(existing.TenantId);
                }
            }

            var memberships = await dbContext.UserVenueMemberships
                .AsNoTracking()
                .Include(m => m.User)
                .Where(m => activeVenueIds.Contains(m.TenantId) && m.IsActive)
                .ToListAsync(cancellationToken);

            var membershipsByTenant = memberships
                .GroupBy(m => m.TenantId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var normalizedMessage = NormalizeOptional(request.Message, 1000);

            foreach (var venue in activeVenues)
            {
                if (approvedVenueIds.Contains(venue.Id))
                {
                    skippedAlreadyConnected.Add(venue.Id);
                    continue;
                }

                if (activePendingVenueIds.Contains(venue.Id))
                {
                    skippedPending.Add(venue.Id);
                    continue;
                }

                var rawToken = GenerateSecureToken();
                var entity = new VendorConnectionRequest
                {
                    Id = Guid.NewGuid(),
                    TenantId = venue.Id,
                    VendorAccountId = account.Id,
                    Direction = VendorConnectionDirections.VendorToVenue,
                    Status = VendorConnectionStatuses.Pending,
                    ProposedCategory = proposedCategory,
                    Message = normalizedMessage,
                    TokenHash = HashToken(rawToken),
                    ExpiresAtUtc = expiresAtUtc,
                    CreatedByUserId = userId,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };

                dbContext.VendorConnectionRequests.Add(entity);

                var relativeUrl = $"/admin/vendors/connections/respond?token={Uri.EscapeDataString(rawToken)}";
                var recipientEmail = ResolveVenueOwnerEmail(venue, membershipsByTenant.GetValueOrDefault(venue.Id));
                pendingToCreate.Add((entity, venue, rawToken, relativeUrl, recipientEmail));
            }

            if (pendingToCreate.Count > 0 || expiredAny)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        if (pendingToCreate.Count == 0)
        {
            var reason = skippedAlreadyConnected.Count > 0 && skippedPending.Count == 0
                ? "Your business is already an approved vendor at the selected venue(s)."
                : skippedPending.Count > 0 && skippedAlreadyConnected.Count == 0
                    ? "You already have a pending application for the selected venue(s)."
                    : "All selected venues are already approved or have a pending application.";

            return VendorResult.Fail<ApplyToVenuesResponse>(StatusCodes.Status409Conflict, reason);
        }

        var createdDtos = new List<CreatedVendorConnectionDto>(pendingToCreate.Count);
        foreach (var item in pendingToCreate)
        {
            var dispatched = false;
            if (!string.IsNullOrWhiteSpace(item.RecipientEmail))
            {
                var absoluteUrl = BuildAbsoluteVenueUrl(item.Venue, item.RelativeUrl);
                dispatched = await TrySendEmailForTenantAsync(
                    item.Venue.Id,
                    item.RecipientEmail,
                    item.Venue.Name,
                    NotificationTemplates.VendorMarketplaceApplication,
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["VendorName"] = account.BusinessName,
                        ["Category"] = item.Entity.ProposedCategory,
                        ["Message"] = item.Entity.Message ?? string.Empty,
                        ["ActionUrl"] = absoluteUrl,
                        ["ExpiresAtUtc"] = item.Entity.ExpiresAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
                    },
                    cancellationToken);
            }

            LogConnectionRequestCreated(_logger, item.Entity.Id, item.Entity.Direction, item.Venue.Id, account.Id);

            createdDtos.Add(new CreatedVendorConnectionDto(
                Request: MapDto(item.Entity, item.Venue, account),
                NotificationDispatched: dispatched));
        }

        return VendorResult.Ok(
            new ApplyToVenuesResponse(
                Created: createdDtos,
                SkippedAlreadyConnectedVenueIds: skippedAlreadyConnected,
                SkippedPendingVenueIds: skippedPending),
            StatusCodes.Status201Created);
    }

    public async Task<VendorResult<CreatedVendorConnectionDto>> InviteMarketplaceVendorAsync(
        Guid vendorAccountId,
        InviteMarketplaceVendorRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var venueAuth = await ValidateVenueAdminCallerAsync(VenueMembershipRoles.Manager, cancellationToken);
        if (!venueAuth.Succeeded)
        {
            return VendorResult.Fail<CreatedVendorConnectionDto>(venueAuth.StatusCode, venueAuth.ErrorMessage!);
        }

        var messageError = ValidateOptionalText(request.Message, "Message", 1000);
        if (messageError is not null)
        {
            return VendorResult.Fail<CreatedVendorConnectionDto>(StatusCodes.Status400BadRequest, messageError);
        }

        var expiryDays = Math.Clamp(request.ExpiryDays <= 0 ? 14 : request.ExpiryDays, 1, 60);
        var now = _timeProvider.GetUtcNow();
        var expiresAtUtc = now.AddDays(expiryDays);

        Tenant? tenant;
        VendorAccount? account;
        VendorConnectionRequest entity;
        string rawToken;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await dbContext.Tenants
                .AsNoTracking()
                .Include(t => t.Domains)
                .FirstOrDefaultAsync(t => t.Id == venueAuth.TenantId && t.IsActive, cancellationToken);

            if (tenant is null)
            {
                return VendorResult.Fail<CreatedVendorConnectionDto>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            account = await dbContext.VendorAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == vendorAccountId && a.IsListedInMarketplace, cancellationToken);

            if (account is null)
            {
                return VendorResult.Fail<CreatedVendorConnectionDto>(
                    StatusCodes.Status404NotFound,
                    "Listed marketplace vendor was not found.");
            }

            var proposedCategory = ResolveCategory(request.ProposedCategory, account.PrimaryCategory);
            if (proposedCategory is null)
            {
                return VendorResult.Fail<CreatedVendorConnectionDto>(
                    StatusCodes.Status400BadRequest,
                    $"Category must be one of: {string.Join(", ", VendorCategories.All)}.");
            }

            var existingLink = await dbContext.VenueVendors
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    v => v.TenantId == tenant.Id && v.VendorAccountId == account.Id,
                    cancellationToken);

            if (existingLink is not null
                && string.Equals(existingLink.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal))
            {
                return VendorResult.Fail<CreatedVendorConnectionDto>(
                    StatusCodes.Status409Conflict,
                    "This vendor is already approved at your venue.");
            }

            var pendingInvites = await dbContext.VendorConnectionRequests
                .Where(r => r.TenantId == tenant.Id
                            && r.VendorAccountId == account.Id
                            && r.Direction == VendorConnectionDirections.VenueToVendor
                            && r.Status == VendorConnectionStatuses.Pending)
                .ToListAsync(cancellationToken);

            var hasActivePending = false;
            foreach (var old in pendingInvites)
            {
                if (old.ExpiresAtUtc <= now)
                {
                    old.Status = VendorConnectionStatuses.Expired;
                    old.UpdatedAtUtc = now;
                }
                else
                {
                    hasActivePending = true;
                }
            }

            if (hasActivePending)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return VendorResult.Fail<CreatedVendorConnectionDto>(
                    StatusCodes.Status409Conflict,
                    "An active invitation to this vendor is already pending.");
            }

            rawToken = GenerateSecureToken();
            entity = new VendorConnectionRequest
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                VendorAccountId = account.Id,
                Direction = VendorConnectionDirections.VenueToVendor,
                Status = VendorConnectionStatuses.Pending,
                ProposedCategory = proposedCategory,
                Message = NormalizeOptional(request.Message, 1000),
                TokenHash = HashToken(rawToken),
                ExpiresAtUtc = expiresAtUtc,
                CreatedByUserId = venueAuth.UserId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            dbContext.VendorConnectionRequests.Add(entity);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var relativeUrl = $"/vendor/connections/respond?token={Uri.EscapeDataString(rawToken)}";
        var absoluteUrl = BuildAbsolutePlatformUrl(relativeUrl);
        var dispatched = await TrySendEmailForTenantAsync(
            tenant.Id,
            account.Email,
            account.BusinessName,
            NotificationTemplates.VenueMarketplaceInvite,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["VendorName"] = account.BusinessName,
                ["Category"] = entity.ProposedCategory,
                ["Message"] = entity.Message ?? string.Empty,
                ["ActionUrl"] = absoluteUrl,
                ["ExpiresAtUtc"] = entity.ExpiresAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
            },
            cancellationToken);

        LogConnectionRequestCreated(_logger, entity.Id, entity.Direction, tenant.Id, account.Id);

        return VendorResult.Ok(
            new CreatedVendorConnectionDto(
                Request: MapDto(entity, tenant, account),
                NotificationDispatched: dispatched),
            StatusCodes.Status201Created);
    }

    public async Task<VendorResult<IReadOnlyList<VendorConnectionRequestDto>>> GetMyVendorConnectionsAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<IReadOnlyList<VendorConnectionRequestDto>>(authError.Value.StatusCode, authError.Value.Message);
        }

        if (!string.IsNullOrWhiteSpace(status) && !AllowedStatuses.Contains(status.Trim()))
        {
            return VendorResult.Fail<IReadOnlyList<VendorConnectionRequestDto>>(
                StatusCodes.Status400BadRequest,
                "Unsupported connection request status filter.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var account = await dbContext.VendorAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

        if (account is null)
        {
            return VendorResult.Fail<IReadOnlyList<VendorConnectionRequestDto>>(
                StatusCodes.Status404NotFound,
                "Vendor marketplace profile not found.");
        }

        var query = dbContext.VendorConnectionRequests
            .AsNoTracking()
            .Include(r => r.Tenant)
            .Include(r => r.VendorAccount)
            .Where(r => r.VendorAccountId == account.Id);

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim();
            query = query.Where(r => r.Status == normalizedStatus);
        }

        var now = _timeProvider.GetUtcNow();
        var items = await query.ToListAsync(cancellationToken);

        var mapped = items
            .OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => MapDto(r, r.Tenant, r.VendorAccount, now))
            .ToList();

        return VendorResult.Ok<IReadOnlyList<VendorConnectionRequestDto>>(mapped);
    }

    public async Task<VendorResult<IReadOnlyList<VendorConnectionRequestDto>>> GetVenueConnectionsAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var venueAuth = await ValidateVenueAdminCallerAsync(VenueMembershipRoles.ReadOnly, cancellationToken);
        if (!venueAuth.Succeeded)
        {
            return VendorResult.Fail<IReadOnlyList<VendorConnectionRequestDto>>(venueAuth.StatusCode, venueAuth.ErrorMessage!);
        }

        if (!string.IsNullOrWhiteSpace(status) && !AllowedStatuses.Contains(status.Trim()))
        {
            return VendorResult.Fail<IReadOnlyList<VendorConnectionRequestDto>>(
                StatusCodes.Status400BadRequest,
                "Unsupported connection request status filter.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = dbContext.VendorConnectionRequests
            .AsNoTracking()
            .Include(r => r.Tenant)
            .Include(r => r.VendorAccount)
            .Where(r => r.TenantId == venueAuth.TenantId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim();
            query = query.Where(r => r.Status == normalizedStatus);
        }

        var now = _timeProvider.GetUtcNow();
        var items = await query.ToListAsync(cancellationToken);

        var mapped = items
            .OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => MapDto(r, r.Tenant, r.VendorAccount, now))
            .ToList();

        return VendorResult.Ok<IReadOnlyList<VendorConnectionRequestDto>>(mapped);
    }

    public async Task<VendorResult<VendorConnectionTokenPreviewDto>> PreviewConnectionTokenAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return VendorResult.Fail<VendorConnectionTokenPreviewDto>(
                StatusCodes.Status400BadRequest,
                "A connection token is required.");
        }

        var tokenHash = HashToken(token.Trim());
        var now = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.VendorConnectionRequests
            .Include(r => r.Tenant)
            .Include(r => r.VendorAccount)
            .FirstOrDefaultAsync(r => r.TokenHash == tokenHash, cancellationToken);

        if (entity is null || entity.Tenant is null || entity.VendorAccount is null)
        {
            return VendorResult.Fail<VendorConnectionTokenPreviewDto>(
                StatusCodes.Status404NotFound,
                "Connection link was not found.");
        }

        if (!entity.Tenant.IsActive)
        {
            return VendorResult.Fail<VendorConnectionTokenPreviewDto>(
                StatusCodes.Status410Gone,
                "This venue is no longer active.");
        }

        if (string.Equals(entity.Status, VendorConnectionStatuses.Pending, StringComparison.Ordinal)
            && entity.ExpiresAtUtc <= now)
        {
            entity.Status = VendorConnectionStatuses.Expired;
            entity.UpdatedAtUtc = now;
            await dbContext.SaveChangesAsync(cancellationToken);

            return VendorResult.Fail<VendorConnectionTokenPreviewDto>(
                StatusCodes.Status410Gone,
                "This connection link has expired.");
        }

        if (string.Equals(entity.Status, VendorConnectionStatuses.Expired, StringComparison.Ordinal))
        {
            return VendorResult.Fail<VendorConnectionTokenPreviewDto>(
                StatusCodes.Status410Gone,
                "This connection link has expired.");
        }

        if (!string.Equals(entity.Status, VendorConnectionStatuses.Pending, StringComparison.Ordinal))
        {
            return VendorResult.Fail<VendorConnectionTokenPreviewDto>(
                StatusCodes.Status409Conflict,
                $"This connection request has already been {entity.Status.ToLowerInvariant()}.");
        }

        return VendorResult.Ok(new VendorConnectionTokenPreviewDto(
            ConnectionRequestId: entity.Id,
            Direction: entity.Direction,
            Status: entity.Status,
            TenantId: entity.TenantId,
            VenueName: entity.Tenant.Name,
            VenueSlug: entity.Tenant.Slug,
            VendorAccountId: entity.VendorAccountId,
            VendorBusinessName: entity.VendorAccount.BusinessName,
            VendorCategory: entity.ProposedCategory,
            VendorCity: entity.VendorAccount.ServiceAreaCity,
            VendorState: entity.VendorAccount.ServiceAreaState,
            VendorDescription: entity.VendorAccount.Description,
            Message: entity.Message,
            ExpiresAtUtc: entity.ExpiresAtUtc,
            CreatedAtUtc: entity.CreatedAtUtc));
    }

    public async Task<VendorResult<RespondToConnectionResponse>> RespondByTokenAsync(
        RespondToConnectionTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status400BadRequest,
                "A connection token is required.");
        }

        var noteError = ValidateOptionalText(request.Note, "Response note", 1000);
        if (noteError is not null)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(StatusCodes.Status400BadRequest, noteError);
        }

        var tokenHash = HashToken(request.Token.Trim());

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.VendorConnectionRequests
            .AsNoTracking()
            .Include(r => r.Tenant)
            .Include(r => r.VendorAccount)
            .FirstOrDefaultAsync(r => r.TokenHash == tokenHash, cancellationToken);

        if (entity is null || entity.Tenant is null || entity.VendorAccount is null)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status404NotFound,
                "Connection link was not found.");
        }

        // Defense-in-depth: if the caller is logged in, prevent an initiator role from redeeming the opposite side's token.
        if (_currentUserService.IsAuthenticated)
        {
            var isPlatformAdmin = _currentUserService.IsInRole(AppRoles.Administrator);
            var isVenueAdmin = _currentUserService.IsInRole(AppRoles.VenueAdmin);
            var isVendor = _currentUserService.IsInRole(AppRoles.Vendor);

            if (string.Equals(entity.Direction, VendorConnectionDirections.VendorToVenue, StringComparison.Ordinal)
                && isVendor && !isVenueAdmin && !isPlatformAdmin)
            {
                return VendorResult.Fail<RespondToConnectionResponse>(
                    StatusCodes.Status403Forbidden,
                    "Vendors cannot approve or decline their own venue applications.");
            }

            if (string.Equals(entity.Direction, VendorConnectionDirections.VenueToVendor, StringComparison.Ordinal)
                && isVenueAdmin && !isVendor && !isPlatformAdmin)
            {
                return VendorResult.Fail<RespondToConnectionResponse>(
                    StatusCodes.Status403Forbidden,
                    "Venue administrators cannot accept or decline their own vendor invitations.");
            }
        }

        return await FinalizeDecisionAsync(
            dbContext,
            entity,
            request.Approve,
            NormalizeOptional(request.Note, 1000),
            _currentUserService.UserId,
            cancellationToken);
    }

    public async Task<VendorResult<RespondToConnectionResponse>> RespondAsVenueAdminAsync(
        Guid connectionRequestId,
        RespondToConnectionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var venueAuth = await ValidateVenueAdminCallerAsync(VenueMembershipRoles.Manager, cancellationToken);
        if (!venueAuth.Succeeded)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(venueAuth.StatusCode, venueAuth.ErrorMessage!);
        }

        var noteError = ValidateOptionalText(request.Note, "Response note", 1000);
        if (noteError is not null)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(StatusCodes.Status400BadRequest, noteError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.VendorConnectionRequests
            .AsNoTracking()
            .Include(r => r.Tenant)
            .Include(r => r.VendorAccount)
            .FirstOrDefaultAsync(
                r => r.Id == connectionRequestId && r.TenantId == venueAuth.TenantId,
                cancellationToken);

        if (entity is null || entity.Tenant is null || entity.VendorAccount is null)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status404NotFound,
                "Connection request not found for this venue.");
        }

        if (!string.Equals(entity.Direction, VendorConnectionDirections.VendorToVenue, StringComparison.Ordinal))
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status403Forbidden,
                "Venue administrators can only approve or decline incoming vendor applications.");
        }

        return await FinalizeDecisionAsync(
            dbContext,
            entity,
            request.Approve,
            NormalizeOptional(request.Note, 1000),
            venueAuth.UserId,
            cancellationToken);
    }

    public async Task<VendorResult<RespondToConnectionResponse>> RespondAsVendorAsync(
        Guid connectionRequestId,
        RespondToConnectionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(authError.Value.StatusCode, authError.Value.Message);
        }

        var noteError = ValidateOptionalText(request.Note, "Response note", 1000);
        if (noteError is not null)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(StatusCodes.Status400BadRequest, noteError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var account = await dbContext.VendorAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

        if (account is null)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status404NotFound,
                "Vendor marketplace profile not found.");
        }

        var entity = await dbContext.VendorConnectionRequests
            .AsNoTracking()
            .Include(r => r.Tenant)
            .Include(r => r.VendorAccount)
            .FirstOrDefaultAsync(
                r => r.Id == connectionRequestId && r.VendorAccountId == account.Id,
                cancellationToken);

        if (entity is null || entity.Tenant is null || entity.VendorAccount is null)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status404NotFound,
                "Connection request not found for your vendor account.");
        }

        if (!string.Equals(entity.Direction, VendorConnectionDirections.VenueToVendor, StringComparison.Ordinal))
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status403Forbidden,
                "Vendors can only accept or decline incoming venue invitations.");
        }

        return await FinalizeDecisionAsync(
            dbContext,
            entity,
            request.Approve,
            NormalizeOptional(request.Note, 1000),
            userId,
            cancellationToken);
    }

    public async Task<VendorResult> CancelConnectionRequestAsync(
        Guid connectionRequestId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VendorResult.Fail(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        var userId = _currentUserService.UserId.Value;
        var now = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        if (_currentUserService.IsInRole(AppRoles.Vendor))
        {
            var account = await dbContext.VendorAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

            if (account is null)
            {
                return VendorResult.Fail(StatusCodes.Status404NotFound, "Vendor marketplace profile not found.");
            }

            var entity = await dbContext.VendorConnectionRequests
                .FirstOrDefaultAsync(
                    r => r.Id == connectionRequestId && r.VendorAccountId == account.Id,
                    cancellationToken);

            if (entity is null)
            {
                return VendorResult.Fail(StatusCodes.Status404NotFound, "Connection request not found.");
            }

            if (!string.Equals(entity.Direction, VendorConnectionDirections.VendorToVenue, StringComparison.Ordinal))
            {
                return VendorResult.Fail(
                    StatusCodes.Status403Forbidden,
                    "Vendors can only cancel their own outgoing applications.");
            }

            if (!string.Equals(entity.Status, VendorConnectionStatuses.Pending, StringComparison.Ordinal))
            {
                return VendorResult.Fail(
                    StatusCodes.Status409Conflict,
                    $"Only pending requests can be cancelled (current status: {entity.Status}).");
            }

            entity.Status = VendorConnectionStatuses.Cancelled;
            entity.UpdatedAtUtc = now;
            await dbContext.SaveChangesAsync(cancellationToken);
            return VendorResult.Ok();
        }

        var venueAuth = await ValidateVenueAdminCallerAsync(VenueMembershipRoles.Manager, cancellationToken);
        if (!venueAuth.Succeeded)
        {
            return VendorResult.Fail(venueAuth.StatusCode, venueAuth.ErrorMessage!);
        }

        var venueRequest = await dbContext.VendorConnectionRequests
            .FirstOrDefaultAsync(
                r => r.Id == connectionRequestId && r.TenantId == venueAuth.TenantId,
                cancellationToken);

        if (venueRequest is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Connection request not found.");
        }

        if (!string.Equals(venueRequest.Direction, VendorConnectionDirections.VenueToVendor, StringComparison.Ordinal))
        {
            return VendorResult.Fail(
                StatusCodes.Status403Forbidden,
                "Venue administrators can only cancel their own outgoing venue invitations.");
        }

        if (!string.Equals(venueRequest.Status, VendorConnectionStatuses.Pending, StringComparison.Ordinal))
        {
            return VendorResult.Fail(
                StatusCodes.Status409Conflict,
                $"Only pending invitations can be cancelled (current status: {venueRequest.Status}).");
        }

        venueRequest.Status = VendorConnectionStatuses.Cancelled;
        venueRequest.UpdatedAtUtc = now;
        await dbContext.SaveChangesAsync(cancellationToken);
        return VendorResult.Ok();
    }

    private async Task<VendorResult<RespondToConnectionResponse>> FinalizeDecisionAsync(
        AppDbContext dbContext,
        VendorConnectionRequest snapshot,
        bool approve,
        string? normalizedNote,
        Guid? actorUserId,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();

        if (snapshot.Tenant is not null && !snapshot.Tenant.IsActive)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status410Gone,
                "This venue is no longer active.");
        }

        if (string.Equals(snapshot.Status, VendorConnectionStatuses.Expired, StringComparison.Ordinal))
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status410Gone,
                "This connection request has expired.");
        }

        if (!string.Equals(snapshot.Status, VendorConnectionStatuses.Pending, StringComparison.Ordinal))
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status409Conflict,
                $"This connection request has already been {snapshot.Status.ToLowerInvariant()}.");
        }

        if (snapshot.ExpiresAtUtc <= now)
        {
            await dbContext.VendorConnectionRequests
                .Where(r => r.Id == snapshot.Id && r.Status == VendorConnectionStatuses.Pending)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(r => r.Status, VendorConnectionStatuses.Expired)
                        .SetProperty(r => r.UpdatedAtUtc, now),
                    cancellationToken);

            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status410Gone,
                "This connection request has expired.");
        }

        var targetStatus = approve ? VendorConnectionStatuses.Approved : VendorConnectionStatuses.Declined;

        // Atomic single-use transition guarded by Status == Pending to prevent replay races.
        var rowsAffected = await dbContext.VendorConnectionRequests
            .Where(r => r.Id == snapshot.Id && r.Status == VendorConnectionStatuses.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(r => r.Status, targetStatus)
                    .SetProperty(r => r.ResponseNote, normalizedNote)
                    .SetProperty(r => r.RespondedAtUtc, now)
                    .SetProperty(r => r.RespondedByUserId, actorUserId)
                    .SetProperty(r => r.UpdatedAtUtc, now),
                cancellationToken);

        if (rowsAffected == 0)
        {
            return VendorResult.Fail<RespondToConnectionResponse>(
                StatusCodes.Status409Conflict,
                "This connection request has already been processed.");
        }

        Guid? venueVendorId = null;
        string? approvalStatus = null;

        if (approve)
        {
            var existingLink = await dbContext.VenueVendors
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    v => v.TenantId == snapshot.TenantId && v.VendorAccountId == snapshot.VendorAccountId,
                    cancellationToken);

            if (existingLink is not null)
            {
                existingLink.PrimaryCategory = snapshot.ProposedCategory;
                existingLink.ApprovalStatus = VenueVendorApprovalStatuses.Approved;
                existingLink.IsVisibleOnStorefront = true;
                existingLink.ManagedByVenue = false;
                existingLink.ApprovedAtUtc = now;
                existingLink.ApprovedByUserId = actorUserId;
                existingLink.SuspendedOrRemovedAtUtc = null;
                existingLink.UpdatedAtUtc = now;
                venueVendorId = existingLink.Id;
            }
            else
            {
                var createdLink = new VenueVendor
                {
                    Id = Guid.NewGuid(),
                    TenantId = snapshot.TenantId,
                    VendorAccountId = snapshot.VendorAccountId,
                    PrimaryCategory = snapshot.ProposedCategory,
                    ApprovalStatus = VenueVendorApprovalStatuses.Approved,
                    PhotoUrlsJson = "[]",
                    ManagedByVenue = false,
                    IsVisibleOnStorefront = true,
                    ApprovedAtUtc = now,
                    ApprovedByUserId = actorUserId,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };

                dbContext.VenueVendors.Add(createdLink);
                venueVendorId = createdLink.Id;
            }

            approvalStatus = VenueVendorApprovalStatuses.Approved;
            await dbContext.SaveChangesAsync(cancellationToken);

            // Supersede any other pending connection requests for the same (TenantId, VendorAccountId) pair.
            await dbContext.VendorConnectionRequests
                .Where(r => r.TenantId == snapshot.TenantId
                            && r.VendorAccountId == snapshot.VendorAccountId
                            && r.Id != snapshot.Id
                            && r.Status == VendorConnectionStatuses.Pending)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(r => r.Status, VendorConnectionStatuses.Cancelled)
                        .SetProperty(r => r.UpdatedAtUtc, now),
                    cancellationToken);
        }

        // Notify the initiator about the decision (best-effort).
        await TryNotifyInitiatorOfDecisionAsync(
            dbContext,
            snapshot,
            targetStatus,
            normalizedNote,
            cancellationToken);

        LogConnectionRequestDecided(_logger, snapshot.Id, targetStatus, snapshot.TenantId, snapshot.VendorAccountId);

        snapshot.Status = targetStatus;
        snapshot.ResponseNote = normalizedNote;
        snapshot.RespondedAtUtc = now;
        snapshot.RespondedByUserId = actorUserId;
        snapshot.UpdatedAtUtc = now;

        return VendorResult.Ok(new RespondToConnectionResponse(
            Request: MapDto(snapshot, snapshot.Tenant, snapshot.VendorAccount),
            VenueVendorId: venueVendorId,
            VenueVendorApprovalStatus: approvalStatus));
    }

    private async Task TryNotifyInitiatorOfDecisionAsync(
        AppDbContext dbContext,
        VendorConnectionRequest request,
        string decision,
        string? note,
        CancellationToken cancellationToken)
    {
        if (request.Tenant is null || request.VendorAccount is null)
        {
            return;
        }

        string? recipientEmail;
        string recipientName;

        if (string.Equals(request.Direction, VendorConnectionDirections.VendorToVenue, StringComparison.Ordinal))
        {
            recipientEmail = request.VendorAccount.Email;
            recipientName = request.VendorAccount.BusinessName;
        }
        else
        {
            var memberships = await dbContext.UserVenueMemberships
                .AsNoTracking()
                .Include(m => m.User)
                .Where(m => m.TenantId == request.TenantId && m.IsActive)
                .ToListAsync(cancellationToken);

            recipientEmail = ResolveVenueOwnerEmail(request.Tenant, memberships);
            recipientName = request.Tenant.Name;
        }

        if (string.IsNullOrWhiteSpace(recipientEmail))
        {
            return;
        }

        await TrySendEmailForTenantAsync(
            request.TenantId,
            recipientEmail,
            recipientName,
            NotificationTemplates.VendorConnectionDecision,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["VendorName"] = request.VendorAccount.BusinessName,
                ["Decision"] = decision,
                ["ResponseNote"] = note ?? string.Empty
            },
            cancellationToken);
    }

    private async Task<bool> TrySendEmailForTenantAsync(
        Guid tenantId,
        string toEmail,
        string toName,
        string templateType,
        IReadOnlyDictionary<string, string> tokens,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _notificationService.SendTemplatedEmailForTenantAsync(
                tenantId,
                new SendTemplatedEmailRequest(
                    ToEmail: toEmail,
                    TemplateType: templateType,
                    Tokens: tokens,
                    ToName: toName),
                cancellationToken);

            return result.Succeeded && string.Equals(result.Value?.Status, "Sent", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogConnectionNotificationFailed(_logger, templateType, tenantId, ex);
            return false;
        }
    }

    private (int StatusCode, string Message)? ValidateVendorCaller(out Guid userId)
    {
        userId = Guid.Empty;
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return (StatusCodes.Status401Unauthorized, "Vendor authentication is required.");
        }

        if (!_currentUserService.IsInRole(AppRoles.Vendor))
        {
            return (StatusCodes.Status403Forbidden, "Only vendor accounts can access this resource.");
        }

        userId = _currentUserService.UserId.Value;
        return null;
    }

    private async Task<(bool Succeeded, int StatusCode, string? ErrorMessage, Guid TenantId, Guid UserId)> ValidateVenueAdminCallerAsync(
        string minimumRole,
        CancellationToken cancellationToken)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return (false, StatusCodes.Status401Unauthorized, "Venue administrator authentication is required.", Guid.Empty, Guid.Empty);
        }

        var isPlatformAdmin = _currentUserService.IsInRole(AppRoles.Administrator);
        var isVenueAdmin = _currentUserService.IsInRole(AppRoles.VenueAdmin);
        if (!isPlatformAdmin && !isVenueAdmin)
        {
            return (false, StatusCodes.Status403Forbidden, "Venue administrator permissions are required.", Guid.Empty, Guid.Empty);
        }

        if (!_tenantContext.TenantId.HasValue)
        {
            return (false, StatusCodes.Status404NotFound, "Active venue tenant was not found.", Guid.Empty, Guid.Empty);
        }

        var tenantId = _tenantContext.TenantId.Value;
        var userId = _currentUserService.UserId.Value;

        if (!isPlatformAdmin && _venueMembershipService is not null)
        {
            var hasAccess = await _venueMembershipService.HasAccessAsync(userId, tenantId, minimumRole, cancellationToken);
            if (!hasAccess)
            {
                return (false, StatusCodes.Status403Forbidden, "You do not have administrative access to this venue.", Guid.Empty, Guid.Empty);
            }
        }

        return (true, StatusCodes.Status200OK, null, tenantId, userId);
    }

    private static string? ResolveVenueOwnerEmail(Tenant venue, List<UserVenueMembership>? memberships)
    {
        if (memberships is not null && memberships.Count > 0)
        {
            var primaryOwnerEmail = memberships
                .Where(m => m.IsActive && m.IsPrimaryOwner && !string.IsNullOrWhiteSpace(m.User?.Email))
                .Select(m => m.User!.Email)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(primaryOwnerEmail))
            {
                return primaryOwnerEmail.Trim();
            }

            var ownerOrManagerEmail = memberships
                .Where(m => m.IsActive
                            && (string.Equals(m.Role, VenueMembershipRoles.Owner, StringComparison.Ordinal)
                                || string.Equals(m.Role, VenueMembershipRoles.Manager, StringComparison.Ordinal))
                            && !string.IsNullOrWhiteSpace(m.User?.Email))
                .Select(m => m.User!.Email)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(ownerOrManagerEmail))
            {
                return ownerOrManagerEmail.Trim();
            }
        }

        return string.IsNullOrWhiteSpace(venue.ContactEmail) ? null : venue.ContactEmail.Trim();
    }

    private static string BuildAbsoluteVenueUrl(Tenant tenant, string relativeUrl)
    {
        var primaryDomain = tenant.Domains
            .OrderByDescending(d => d.IsPrimary)
            .ThenByDescending(d => d.SslVerified)
            .Select(d => d.HostName)
            .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));

        return string.IsNullOrWhiteSpace(primaryDomain)
            ? relativeUrl
            : $"https://{primaryDomain.Trim()}{relativeUrl}";
    }

    private string BuildAbsolutePlatformUrl(string relativeUrl)
    {
        var platformHost = _tenancyOptions.PlatformHosts
            .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h))
            ?? _tenancyOptions.PlatformBaseDomain;

        return string.IsNullOrWhiteSpace(platformHost)
            ? relativeUrl
            : $"https://{platformHost.Trim()}{relativeUrl}";
    }

    private static string? ResolveCategory(string? requestedCategory, string? accountPrimaryCategory)
    {
        var candidate = !string.IsNullOrWhiteSpace(requestedCategory)
            ? requestedCategory.Trim()
            : !string.IsNullOrWhiteSpace(accountPrimaryCategory)
                ? accountPrimaryCategory.Trim()
                : VendorCategories.Other;

        return AllowedCategories.Contains(candidate) ? candidate : null;
    }

    private static string? ValidateOptionalText(string? value, string fieldName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().Length > maxLength
            ? $"{fieldName} must be {maxLength} characters or fewer."
            : null;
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

    private static string GenerateSecureToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    private static string HashToken(string rawToken)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexStringLower(hash);
    }

    private static VendorConnectionRequestDto MapDto(
        VendorConnectionRequest entity,
        Tenant? tenant,
        VendorAccount? account,
        DateTimeOffset? nowForExpiryCheck = null)
    {
        var effectiveStatus = entity.Status;
        if (nowForExpiryCheck.HasValue
            && string.Equals(effectiveStatus, VendorConnectionStatuses.Pending, StringComparison.Ordinal)
            && entity.ExpiresAtUtc <= nowForExpiryCheck.Value)
        {
            effectiveStatus = VendorConnectionStatuses.Expired;
        }

        return new VendorConnectionRequestDto(
            Id: entity.Id,
            TenantId: entity.TenantId,
            VenueName: tenant?.Name ?? string.Empty,
            VenueSlug: tenant?.Slug ?? string.Empty,
            VendorAccountId: entity.VendorAccountId,
            VendorBusinessName: account?.BusinessName ?? string.Empty,
            VendorContactName: account?.ContactName ?? string.Empty,
            VendorEmail: account?.Email ?? string.Empty,
            Direction: entity.Direction,
            Status: effectiveStatus,
            ProposedCategory: entity.ProposedCategory,
            Message: entity.Message,
            ResponseNote: entity.ResponseNote,
            ExpiresAtUtc: entity.ExpiresAtUtc,
            RespondedAtUtc: entity.RespondedAtUtc,
            CreatedAtUtc: entity.CreatedAtUtc);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created vendor connection request {RequestId} ({Direction}) between tenant {TenantId} and vendor account {VendorAccountId}.")]
    private static partial void LogConnectionRequestCreated(ILogger logger, Guid requestId, string direction, Guid tenantId, Guid vendorAccountId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Vendor connection request {RequestId} marked {Status} for tenant {TenantId} and vendor account {VendorAccountId}.")]
    private static partial void LogConnectionRequestDecided(ILogger logger, Guid requestId, string status, Guid tenantId, Guid vendorAccountId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to dispatch vendor connection email '{TemplateType}' for tenant {TenantId}.")]
    private static partial void LogConnectionNotificationFailed(ILogger logger, string templateType, Guid tenantId, Exception ex);
}
