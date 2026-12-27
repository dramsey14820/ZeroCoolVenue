using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed partial class VendorManagementService : IVendorManagementService
{
    private const int MaxPhotoCount = 10;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> AllowedCategories = new(VendorCategories.All, StringComparer.Ordinal);

    private static readonly HashSet<string> AllowedAdminTargetStatuses = new(StringComparer.Ordinal)
    {
        VenueVendorApprovalStatuses.Approved,
        VenueVendorApprovalStatuses.Suspended,
        VenueVendorApprovalStatuses.Removed,
        VenueVendorApprovalStatuses.PendingSetup
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly INotificationService _notificationService;
    private readonly ILocalizationService _localizationService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VendorManagementService> _logger;

    public VendorManagementService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        SignInManager<ApplicationUser> signInManager,
        INotificationService notificationService,
        ILocalizationService localizationService,
        TimeProvider timeProvider,
        ILogger<VendorManagementService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(roleManager);
        ArgumentNullException.ThrowIfNull(signInManager);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _userManager = userManager;
        _roleManager = roleManager;
        _signInManager = signInManager;
        _notificationService = notificationService;
        _localizationService = localizationService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<VendorResult<IReadOnlyList<VenueVendorSummaryDto>>> GetVenueVendorsAsync(
        string? approvalStatus = null,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<IReadOnlyList<VenueVendorSummaryDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        IQueryable<VenueVendor> query = dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount);

        if (!string.IsNullOrWhiteSpace(approvalStatus))
        {
            var status = approvalStatus.Trim();
            query = query.Where(v => v.ApprovalStatus == status);
        }

        var vendors = await query.ToListAsync(cancellationToken);
        var invites = await dbContext.VendorInvites
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var latestByVendor = invites
            .GroupBy(i => i.VenueVendorId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(i => i.CreatedAtUtc).First());

        var ordered = vendors
            .OrderBy(v => v.ApprovalStatus == VenueVendorApprovalStatuses.Removed ? 1 : 0)
            .ThenByDescending(v => v.CreatedAtUtc)
            .Select(v => MapSummary(v, latestByVendor.GetValueOrDefault(v.Id)))
            .ToList();

        return VendorResult.Ok<IReadOnlyList<VenueVendorSummaryDto>>(ordered);
    }

    public async Task<VendorResult<VenueVendorSummaryDto>> GetVenueVendorByIdAsync(
        Guid venueVendorId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var vendor = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(v => v.Id == venueVendorId, cancellationToken);

        if (vendor is null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status404NotFound,
                "Vendor not found for this venue.");
        }

        var invites = await dbContext.VendorInvites
            .AsNoTracking()
            .Where(i => i.VenueVendorId == venueVendorId)
            .ToListAsync(cancellationToken);
        var latestInvite = invites.OrderByDescending(i => i.CreatedAtUtc).FirstOrDefault();

        return VendorResult.Ok(MapSummary(vendor, latestInvite));
    }

    public async Task<VendorResult<InviteVendorResponse>> InviteVendorAsync(
        InviteVendorRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var nameError = ValidateRequiredText(request.InviteeName, "Invitee name", 2, 200);
        if (nameError is not null)
        {
            return VendorResult.Fail<InviteVendorResponse>(StatusCodes.Status400BadRequest, nameError);
        }

        var category = request.Category?.Trim() ?? string.Empty;
        if (!AllowedCategories.Contains(category))
        {
            return VendorResult.Fail<InviteVendorResponse>(
                StatusCodes.Status400BadRequest,
                $"Category must be one of: {string.Join(", ", VendorCategories.All)}.");
        }

        var emailError = ValidateEmail(request.Email);
        if (emailError is not null)
        {
            return VendorResult.Fail<InviteVendorResponse>(StatusCodes.Status400BadRequest, emailError);
        }

        var expiryDays = Math.Clamp(request.ExpiryDays <= 0 ? 7 : request.ExpiryDays, 1, 30);
        var inviteeName = request.InviteeName.Trim();
        var inviteeEmail = request.Email.Trim();
        var now = _timeProvider.GetUtcNow();
        var expiresAtUtc = now.AddDays(expiryDays);

        Tenant? tenant;
        VenueVendor venueVendor;
        VendorInvite invite;
        string rawToken;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<InviteVendorResponse>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var existingVendors = await dbContext.VenueVendors
                .Include(v => v.VendorAccount)
                .ToListAsync(cancellationToken);

            var existingMatch = existingVendors.FirstOrDefault(v =>
                v.VendorAccount is not null
                && string.Equals(v.VendorAccount.Email, inviteeEmail, StringComparison.OrdinalIgnoreCase));

            if (existingMatch is not null)
            {
                if (string.Equals(existingMatch.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal)
                    && existingMatch.VendorAccount?.UserId.HasValue == true)
                {
                    return VendorResult.Fail<InviteVendorResponse>(
                        StatusCodes.Status409Conflict,
                        "This vendor already has an approved account at your venue.");
                }

                var pendingInvites = await dbContext.VendorInvites
                    .Where(i => i.VenueVendorId == existingMatch.Id && i.Status == VendorInviteStatuses.Pending)
                    .ToListAsync(cancellationToken);
                foreach (var oldInvite in pendingInvites)
                {
                    oldInvite.Status = VendorInviteStatuses.Revoked;
                }

                if (string.Equals(existingMatch.ApprovalStatus, VenueVendorApprovalStatuses.Removed, StringComparison.Ordinal))
                {
                    existingMatch.ApprovalStatus = VenueVendorApprovalStatuses.Invited;
                    existingMatch.IsVisibleOnStorefront = false;
                    existingMatch.SuspendedOrRemovedAtUtc = null;
                }

                existingMatch.PrimaryCategory = category;
                existingMatch.UpdatedAtUtc = now;
                venueVendor = existingMatch;
            }
            else
            {
                // Always create an unlinked placeholder VendorAccount until the vendor authenticates and accepts.
                // This prevents Venue B from seeing any unaccepted vendor details from Venue A.
                var account = new VendorAccount
                {
                    Id = Guid.NewGuid(),
                    UserId = null,
                    BusinessName = inviteeName,
                    ContactName = inviteeName,
                    Email = inviteeEmail,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };

                venueVendor = new VenueVendor
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    VendorAccountId = account.Id,
                    VendorAccount = account,
                    PrimaryCategory = category,
                    ApprovalStatus = VenueVendorApprovalStatuses.Invited,
                    PhotoUrlsJson = "[]",
                    ManagedByVenue = false,
                    IsVisibleOnStorefront = false,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };

                dbContext.VendorAccounts.Add(account);
                dbContext.VenueVendors.Add(venueVendor);
            }

            rawToken = GenerateSecureToken();
            invite = new VendorInvite
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                VenueVendorId = venueVendor.Id,
                InviteeName = inviteeName,
                Category = category,
                InviteeEmail = inviteeEmail,
                TokenHash = HashToken(rawToken),
                Status = VendorInviteStatuses.Pending,
                ExpiresAtUtc = expiresAtUtc,
                CreatedByUserId = _currentUserService.UserId,
                CreatedAtUtc = now
            };

            dbContext.VendorInvites.Add(invite);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var relativeInviteUrl = $"/vendor/invite?token={Uri.EscapeDataString(rawToken)}";
        var emailInviteUrl = BuildAbsoluteInviteUrl(tenant, relativeInviteUrl);
        var notificationDispatched = await TrySendVendorInviteNotificationAsync(
            tenant.Id,
            inviteeEmail,
            inviteeName,
            category,
            emailInviteUrl,
            expiresAtUtc,
            cancellationToken);

        return VendorResult.Ok(
            new InviteVendorResponse(
                VenueVendorId: venueVendor.Id,
                InviteId: invite.Id,
                InviteeEmail: inviteeEmail,
                InviteUrl: relativeInviteUrl,
                ExpiresAtUtc: expiresAtUtc,
                NotificationDispatched: notificationDispatched),
            StatusCodes.Status201Created);
    }

    public async Task<VendorResult> RevokeInviteAsync(
        Guid inviteId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Active venue tenant was not found.");
        }

        var invite = await dbContext.VendorInvites
            .FirstOrDefaultAsync(i => i.Id == inviteId, cancellationToken);

        if (invite is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Vendor invitation not found.");
        }

        if (!string.Equals(invite.Status, VendorInviteStatuses.Pending, StringComparison.Ordinal))
        {
            return VendorResult.Fail(
                StatusCodes.Status409Conflict,
                $"Only pending invitations can be revoked (current status: {invite.Status}).");
        }

        invite.Status = VendorInviteStatuses.Revoked;
        await dbContext.SaveChangesAsync(cancellationToken);
        return VendorResult.Ok();
    }

    public async Task<VendorResult<VenueVendorSummaryDto>> CreateVenueManagedVendorAsync(
        CreateVenueManagedVendorRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var bizError = ValidateRequiredText(request.BusinessName, "Business name", 2, 200);
        if (bizError is not null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, bizError);
        }

        var contactError = ValidateRequiredText(request.ContactName, "Contact name", 2, 150);
        if (contactError is not null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, contactError);
        }

        var emailError = ValidateEmail(request.Email);
        if (emailError is not null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, emailError);
        }

        var category = request.PrimaryCategory?.Trim() ?? string.Empty;
        if (!AllowedCategories.Contains(category))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status400BadRequest,
                $"Category must be one of: {string.Join(", ", VendorCategories.All)}.");
        }

        if (!TryValidateOptionalUrl(request.WebsiteUrl, out var websiteUrl, out var urlError))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, urlError!);
        }

        if (!TryValidatePhotoUrls(request.PhotoUrls, out var photoUrls, out var photoError))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, photoError!);
        }

        var now = _timeProvider.GetUtcNow();
        var trimmedEmail = request.Email.Trim();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var existingVendors = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .ToListAsync(cancellationToken);

        if (existingVendors.Any(v =>
                v.VendorAccount is not null
                && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed
                && string.Equals(v.VendorAccount.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase)))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status409Conflict,
                "A vendor with this email already exists for your venue.");
        }

        var account = new VendorAccount
        {
            Id = Guid.NewGuid(),
            UserId = null,
            BusinessName = request.BusinessName.Trim(),
            ContactName = request.ContactName.Trim(),
            Email = trimmedEmail,
            Phone = NormalizeOptional(request.Phone, 40),
            WebsiteUrl = websiteUrl,
            Description = NormalizeOptional(request.Description, 2000),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var venueVendor = new VenueVendor
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            VendorAccountId = account.Id,
            VendorAccount = account,
            PrimaryCategory = category,
            ApprovalStatus = request.ApproveImmediately
                ? VenueVendorApprovalStatuses.Approved
                : VenueVendorApprovalStatuses.PendingSetup,
            PhotoUrlsJson = JsonSerializer.Serialize(photoUrls),
            LoadInNotes = NormalizeOptional(request.LoadInNotes, 1000),
            ManagedByVenue = true,
            IsVisibleOnStorefront = request.ApproveImmediately,
            ApprovedAtUtc = request.ApproveImmediately ? now : null,
            ApprovedByUserId = request.ApproveImmediately ? _currentUserService.UserId : null,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        dbContext.VendorAccounts.Add(account);
        dbContext.VenueVendors.Add(venueVendor);
        await dbContext.SaveChangesAsync(cancellationToken);

        return VendorResult.Ok(MapSummary(venueVendor, null), StatusCodes.Status201Created);
    }

    public async Task<VendorResult<VenueVendorSummaryDto>> UpdateVenueVendorAsAdminAsync(
        Guid venueVendorId,
        UpdateVenueVendorAdminRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var bizError = ValidateRequiredText(request.BusinessName, "Business name", 2, 200);
        if (bizError is not null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, bizError);
        }

        var contactError = ValidateRequiredText(request.ContactName, "Contact name", 2, 150);
        if (contactError is not null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, contactError);
        }

        var category = request.PrimaryCategory?.Trim() ?? string.Empty;
        if (!AllowedCategories.Contains(category))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status400BadRequest,
                $"Category must be one of: {string.Join(", ", VendorCategories.All)}.");
        }

        if (!TryValidateOptionalUrl(request.WebsiteUrl, out var websiteUrl, out var urlError))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, urlError!);
        }

        if (!TryValidatePhotoUrls(request.PhotoUrls, out var photoUrls, out var photoError))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, photoError!);
        }

        var now = _timeProvider.GetUtcNow();
        VenueVendorSummaryDto summary;
        bool sourceTextChanged;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<VenueVendorSummaryDto>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var vendor = await dbContext.VenueVendors
                .Include(v => v.VendorAccount)
                .FirstOrDefaultAsync(v => v.Id == venueVendorId, cancellationToken);

            if (vendor is null || vendor.VendorAccount is null)
            {
                return VendorResult.Fail<VenueVendorSummaryDto>(
                    StatusCodes.Status404NotFound,
                    "Vendor not found for this venue.");
            }

            var oldDisplayName = vendor.DisplayNameOverride ?? vendor.VendorAccount.BusinessName;
            var oldDescription = vendor.DescriptionOverride ?? vendor.VendorAccount.Description;

            // Only update shared VendorAccount fields if unlinked (managed by venue) or exclusively attached to this venue.
            var linkedVenuesCount = await dbContext.VenueVendors
                .IgnoreQueryFilters()
                .CountAsync(v => v.VendorAccountId == vendor.VendorAccountId, cancellationToken);

            if (!vendor.VendorAccount.UserId.HasValue || linkedVenuesCount <= 1)
            {
                vendor.VendorAccount.BusinessName = request.BusinessName.Trim();
                vendor.VendorAccount.ContactName = request.ContactName.Trim();
                vendor.VendorAccount.Phone = NormalizeOptional(request.Phone, 40);
                vendor.VendorAccount.WebsiteUrl = websiteUrl;
                vendor.VendorAccount.Description = NormalizeOptional(request.Description, 2000);
                vendor.VendorAccount.UpdatedAtUtc = now;
            }

            vendor.PrimaryCategory = category;
            vendor.DisplayNameOverride = NormalizeOptional(request.DisplayNameOverride, 200);
            vendor.DescriptionOverride = NormalizeOptional(request.DescriptionOverride, 2000);
            vendor.LoadInNotes = NormalizeOptional(request.LoadInNotes, 1000);
            vendor.PhotoUrlsJson = JsonSerializer.Serialize(photoUrls);
            vendor.IsVisibleOnStorefront =
                string.Equals(vendor.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal)
                && request.IsVisibleOnStorefront;
            vendor.UpdatedAtUtc = now;

            await dbContext.SaveChangesAsync(cancellationToken);

            var newDisplayName = vendor.DisplayNameOverride ?? vendor.VendorAccount.BusinessName;
            var newDescription = vendor.DescriptionOverride ?? vendor.VendorAccount.Description;
            sourceTextChanged = !string.Equals(oldDisplayName, newDisplayName, StringComparison.Ordinal)
                || !string.Equals(oldDescription, newDescription, StringComparison.Ordinal);

            var latestInvite = (await dbContext.VendorInvites
                .AsNoTracking()
                .Where(i => i.VenueVendorId == venueVendorId)
                .ToListAsync(cancellationToken))
                .OrderByDescending(i => i.CreatedAtUtc)
                .FirstOrDefault();

            summary = MapSummary(vendor, latestInvite);
        }

        if (sourceTextChanged)
        {
            await _localizationService.MarkSourceUpdatedAsync(
                LocalizableEntityTypes.VenueVendor,
                venueVendorId,
                cancellationToken);
        }

        return VendorResult.Ok(summary);
    }

    public async Task<VendorResult<VenueVendorSummaryDto>> SetVendorApprovalStatusAsync(
        Guid venueVendorId,
        SetVendorApprovalStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var targetStatus = request.ApprovalStatus?.Trim() ?? string.Empty;
        if (!AllowedAdminTargetStatuses.Contains(targetStatus))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status400BadRequest,
                "ApprovalStatus must be Approved, Suspended, Removed, or PendingSetup.");
        }

        var now = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var vendor = await dbContext.VenueVendors
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(v => v.Id == venueVendorId, cancellationToken);

        if (vendor is null || vendor.VendorAccount is null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status404NotFound,
                "Vendor not found for this venue.");
        }

        vendor.ApprovalStatus = targetStatus;
        vendor.UpdatedAtUtc = now;

        if (string.Equals(targetStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal))
        {
            vendor.ApprovedAtUtc = now;
            vendor.ApprovedByUserId = _currentUserService.UserId;
            vendor.SuspendedOrRemovedAtUtc = null;
            vendor.IsVisibleOnStorefront = request.IsVisibleOnStorefront ?? true;
        }
        else if (string.Equals(targetStatus, VenueVendorApprovalStatuses.Suspended, StringComparison.Ordinal))
        {
            vendor.IsVisibleOnStorefront = false;
            vendor.SuspendedOrRemovedAtUtc = now;
        }
        else if (string.Equals(targetStatus, VenueVendorApprovalStatuses.Removed, StringComparison.Ordinal))
        {
            vendor.IsVisibleOnStorefront = false;
            vendor.SuspendedOrRemovedAtUtc = now;

            var pendingInvites = await dbContext.VendorInvites
                .Where(i => i.VenueVendorId == venueVendorId && i.Status == VendorInviteStatuses.Pending)
                .ToListAsync(cancellationToken);
            foreach (var invite in pendingInvites)
            {
                invite.Status = VendorInviteStatuses.Revoked;
            }
        }
        else
        {
            vendor.IsVisibleOnStorefront = false;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var latestInvite = (await dbContext.VendorInvites
            .AsNoTracking()
            .Where(i => i.VenueVendorId == venueVendorId)
            .ToListAsync(cancellationToken))
            .OrderByDescending(i => i.CreatedAtUtc)
            .FirstOrDefault();

        return VendorResult.Ok(MapSummary(vendor, latestInvite));
    }

    public async Task<VendorResult<InvitePreviewResponse>> PreviewInviteAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return VendorResult.Fail<InvitePreviewResponse>(
                StatusCodes.Status400BadRequest,
                "Invitation token is required.");
        }

        var tokenHash = HashToken(token.Trim());
        var now = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<InvitePreviewResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var invite = await dbContext.VendorInvites
            .FirstOrDefaultAsync(i => i.TokenHash == tokenHash, cancellationToken);

        if (invite is null)
        {
            return VendorResult.Fail<InvitePreviewResponse>(
                StatusCodes.Status404NotFound,
                "Invitation link is invalid or does not belong to this venue.");
        }

        var statusError = await ValidateInviteUsableAsync(dbContext, invite, now, cancellationToken);
        if (statusError is not null)
        {
            return VendorResult.Fail<InvitePreviewResponse>(statusError.Value.StatusCode, statusError.Value.Message);
        }

        var existingUser = await _userManager.FindByEmailAsync(invite.InviteeEmail);
        var accountAlreadyExists = existingUser is not null
            && !existingUser.TenantId.HasValue
            && await _userManager.IsInRoleAsync(existingUser, AppRoles.Vendor);

        return VendorResult.Ok(new InvitePreviewResponse(
            InviteId: invite.Id,
            VenueName: tenant.Name,
            InviteeName: invite.InviteeName,
            Category: invite.Category,
            InviteeEmail: invite.InviteeEmail,
            ExpiresAtUtc: invite.ExpiresAtUtc,
            AccountAlreadyExists: accountAlreadyExists));
    }

    public async Task<VendorResult<AcceptVendorInviteResponse>> AcceptInviteAsync(
        AcceptVendorInviteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return VendorResult.Fail<AcceptVendorInviteResponse>(
                StatusCodes.Status400BadRequest,
                "Invitation token is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            return VendorResult.Fail<AcceptVendorInviteResponse>(
                StatusCodes.Status400BadRequest,
                "Password is required.");
        }

        if (!TryValidateOptionalUrl(request.WebsiteUrl, out var websiteUrl, out var urlError))
        {
            return VendorResult.Fail<AcceptVendorInviteResponse>(StatusCodes.Status400BadRequest, urlError!);
        }

        var tokenHash = HashToken(request.Token.Trim());
        var now = _timeProvider.GetUtcNow();

        Tenant? tenant;
        ApplicationUser userToSignIn;
        Guid finalVenueVendorId;
        Guid finalVendorAccountId;
        string finalBusinessName;
        string finalCategory;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<AcceptVendorInviteResponse>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var invite = await dbContext.VendorInvites
                .Include(i => i.VenueVendor)
                .ThenInclude(v => v!.VendorAccount)
                .FirstOrDefaultAsync(i => i.TokenHash == tokenHash, cancellationToken);

            if (invite is null || invite.VenueVendor is null || invite.VenueVendor.VendorAccount is null)
            {
                return VendorResult.Fail<AcceptVendorInviteResponse>(
                    StatusCodes.Status404NotFound,
                    "Invitation link is invalid or does not belong to this venue.");
            }

            var statusError = await ValidateInviteUsableAsync(dbContext, invite, now, cancellationToken);
            if (statusError is not null)
            {
                return VendorResult.Fail<AcceptVendorInviteResponse>(statusError.Value.StatusCode, statusError.Value.Message);
            }

            var venueVendor = invite.VenueVendor;
            var placeholderAccount = venueVendor.VendorAccount;
            var existingUser = await _userManager.FindByEmailAsync(invite.InviteeEmail);

            if (existingUser is not null)
            {
                var isVendorAccount = existingUser.IsActive
                    && !existingUser.TenantId.HasValue
                    && await _userManager.IsInRoleAsync(existingUser, AppRoles.Vendor);

                if (!isVendorAccount)
                {
                    return VendorResult.Fail<AcceptVendorInviteResponse>(
                        StatusCodes.Status409Conflict,
                        "This email is already registered with a non-vendor account. Please ask the venue to invite a dedicated vendor email.");
                }

                var signInCheck = await _signInManager.CheckPasswordSignInAsync(
                    existingUser,
                    request.Password,
                    lockoutOnFailure: true);

                if (!signInCheck.Succeeded)
                {
                    return VendorResult.Fail<AcceptVendorInviteResponse>(
                        StatusCodes.Status401Unauthorized,
                        "Invalid password for your existing vendor account.");
                }

                var canonicalAccount = await dbContext.VendorAccounts
                    .FirstOrDefaultAsync(a => a.UserId == existingUser.Id, cancellationToken);

                if (canonicalAccount is null)
                {
                    placeholderAccount.UserId = existingUser.Id;
                    canonicalAccount = placeholderAccount;
                }
                else if (canonicalAccount.Id != placeholderAccount.Id)
                {
                    var duplicateVenueVendor = await dbContext.VenueVendors
                        .FirstOrDefaultAsync(
                            v => v.VendorAccountId == canonicalAccount.Id && v.Id != venueVendor.Id,
                            cancellationToken);

                    if (duplicateVenueVendor is not null)
                    {
                        invite.VenueVendorId = duplicateVenueVendor.Id;
                        dbContext.VenueVendors.Remove(venueVendor);
                        venueVendor = duplicateVenueVendor;
                    }
                    else
                    {
                        venueVendor.VendorAccountId = canonicalAccount.Id;
                        venueVendor.VendorAccount = canonicalAccount;
                    }

                    if (!placeholderAccount.UserId.HasValue)
                    {
                        var otherRefs = await dbContext.VenueVendors
                            .IgnoreQueryFilters()
                            .AnyAsync(v => v.VendorAccountId == placeholderAccount.Id && v.Id != venueVendor.Id, cancellationToken);
                        if (!otherRefs)
                        {
                            dbContext.VendorAccounts.Remove(placeholderAccount);
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(request.Phone))
                {
                    canonicalAccount.Phone = NormalizeOptional(request.Phone, 40);
                }

                if (websiteUrl is not null)
                {
                    canonicalAccount.WebsiteUrl = websiteUrl;
                }

                if (!string.IsNullOrWhiteSpace(request.Description))
                {
                    canonicalAccount.Description = NormalizeOptional(request.Description, 2000);
                }

                canonicalAccount.UpdatedAtUtc = now;
                venueVendor.ApprovalStatus = VenueVendorApprovalStatuses.PendingSetup;
                venueVendor.IsVisibleOnStorefront = false;
                venueVendor.ManagedByVenue = false;
                venueVendor.SuspendedOrRemovedAtUtc = null;
                venueVendor.UpdatedAtUtc = now;

                var claimedRows = await dbContext.VendorInvites
                    .Where(i => i.Id == invite.Id && i.Status == VendorInviteStatuses.Pending)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(i => i.Status, VendorInviteStatuses.Accepted)
                            .SetProperty(i => i.AcceptedAtUtc, now),
                        cancellationToken);

                if (claimedRows == 0)
                {
                    return VendorResult.Fail<AcceptVendorInviteResponse>(
                        StatusCodes.Status409Conflict,
                        "This invitation link has already been used.");
                }

                invite.Status = VendorInviteStatuses.Accepted;
                invite.AcceptedAtUtc = now;

                await dbContext.SaveChangesAsync(cancellationToken);

                userToSignIn = existingUser;
                finalVenueVendorId = venueVendor.Id;
                finalVendorAccountId = canonicalAccount.Id;
                finalBusinessName = canonicalAccount.BusinessName;
                finalCategory = venueVendor.PrimaryCategory;
            }
            else
            {
                var bizError = ValidateRequiredText(request.BusinessName, "Business name", 2, 200);
                if (bizError is not null)
                {
                    return VendorResult.Fail<AcceptVendorInviteResponse>(StatusCodes.Status400BadRequest, bizError);
                }

                var contactError = ValidateRequiredText(request.ContactName, "Contact name", 2, 150);
                if (contactError is not null)
                {
                    return VendorResult.Fail<AcceptVendorInviteResponse>(StatusCodes.Status400BadRequest, contactError);
                }

                await IdentitySeeder.SeedRolesAsync(_roleManager, cancellationToken);

                var newUser = new ApplicationUser
                {
                    Id = Guid.NewGuid(),
                    UserName = invite.InviteeEmail,
                    Email = invite.InviteeEmail,
                    FullName = request.ContactName.Trim(),
                    TenantId = null,
                    IsActive = true,
                    CreatedAtUtc = now
                };

                var createResult = await _userManager.CreateAsync(newUser, request.Password);
                if (!createResult.Succeeded)
                {
                    var isDuplicate = createResult.Errors.Any(e =>
                        string.Equals(e.Code, "DuplicateEmail", StringComparison.Ordinal)
                        || string.Equals(e.Code, "DuplicateUserName", StringComparison.Ordinal));
                    var statusCode = isDuplicate ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
                    var message = string.Join("; ", createResult.Errors.Select(e => e.Description));
                    return VendorResult.Fail<AcceptVendorInviteResponse>(statusCode, message);
                }

                var roleResult = await _userManager.AddToRoleAsync(newUser, AppRoles.Vendor);
                if (!roleResult.Succeeded)
                {
                    await _userManager.DeleteAsync(newUser);
                    var message = string.Join("; ", roleResult.Errors.Select(e => e.Description));
                    return VendorResult.Fail<AcceptVendorInviteResponse>(StatusCodes.Status500InternalServerError, message);
                }

                var claimedRows = await dbContext.VendorInvites
                    .Where(i => i.Id == invite.Id && i.Status == VendorInviteStatuses.Pending)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(i => i.Status, VendorInviteStatuses.Accepted)
                            .SetProperty(i => i.AcceptedAtUtc, now),
                        cancellationToken);

                if (claimedRows == 0)
                {
                    await _userManager.DeleteAsync(newUser);
                    return VendorResult.Fail<AcceptVendorInviteResponse>(
                        StatusCodes.Status409Conflict,
                        "This invitation link has already been used.");
                }

                placeholderAccount.UserId = newUser.Id;
                placeholderAccount.BusinessName = request.BusinessName.Trim();
                placeholderAccount.ContactName = request.ContactName.Trim();
                placeholderAccount.Phone = NormalizeOptional(request.Phone, 40);
                placeholderAccount.WebsiteUrl = websiteUrl;
                placeholderAccount.Description = NormalizeOptional(request.Description, 2000);
                placeholderAccount.UpdatedAtUtc = now;

                venueVendor.ApprovalStatus = VenueVendorApprovalStatuses.PendingSetup;
                venueVendor.IsVisibleOnStorefront = false;
                venueVendor.ManagedByVenue = false;
                venueVendor.SuspendedOrRemovedAtUtc = null;
                venueVendor.UpdatedAtUtc = now;

                invite.Status = VendorInviteStatuses.Accepted;
                invite.AcceptedAtUtc = now;

                await dbContext.SaveChangesAsync(cancellationToken);

                userToSignIn = newUser;
                finalVenueVendorId = venueVendor.Id;
                finalVendorAccountId = placeholderAccount.Id;
                finalBusinessName = placeholderAccount.BusinessName;
                finalCategory = venueVendor.PrimaryCategory;
            }
        }

        await _signInManager.SignInAsync(userToSignIn, isPersistent: false);

        if (!string.IsNullOrWhiteSpace(tenant.ContactEmail))
        {
            await TrySendAwaitingApprovalNotificationAsync(
                tenant.Id,
                tenant.ContactEmail,
                finalBusinessName,
                finalCategory,
                cancellationToken);
        }

        return VendorResult.Ok(new AcceptVendorInviteResponse(
            VenueVendorId: finalVenueVendorId,
            VendorAccountId: finalVendorAccountId,
            ApprovalStatus: VenueVendorApprovalStatuses.PendingSetup,
            RedirectPath: "/vendor"));
    }

    public async Task<VendorResult<VenueVendorSummaryDto>> GetMyVendorProfileAsync(
        CancellationToken cancellationToken = default)
    {
        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var vendor = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(
                v => v.VendorAccount != null
                     && v.VendorAccount.UserId == vendorUserId.Value
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        if (vendor is null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status404NotFound,
                "Vendor profile not found for this venue.");
        }

        return VendorResult.Ok(MapSummary(vendor, null));
    }

    public async Task<VendorResult<VenueVendorSummaryDto>> UpdateMyVendorProfileAsync(
        UpdateVendorSelfProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        var bizError = ValidateRequiredText(request.BusinessName, "Business name", 2, 200);
        if (bizError is not null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, bizError);
        }

        var contactError = ValidateRequiredText(request.ContactName, "Contact name", 2, 150);
        if (contactError is not null)
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, contactError);
        }

        if (!TryValidateOptionalUrl(request.WebsiteUrl, out var websiteUrl, out var urlError))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, urlError!);
        }

        if (!TryValidateOptionalUrl(request.LogoUrl, out var logoUrl, out var logoError))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, logoError!);
        }

        if (!TryValidatePhotoUrls(request.PhotoUrls, out var photoUrls, out var photoError))
        {
            return VendorResult.Fail<VenueVendorSummaryDto>(StatusCodes.Status400BadRequest, photoError!);
        }

        var now = _timeProvider.GetUtcNow();
        Tenant? tenant;
        VenueVendorSummaryDto summary;
        Guid updatedVenueVendorId;
        bool shouldNotifyAwaitingApproval;
        bool sourceTextChanged;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<VenueVendorSummaryDto>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var vendor = await dbContext.VenueVendors
                .Include(v => v.VendorAccount)
                .FirstOrDefaultAsync(
                    v => v.VendorAccount != null
                         && v.VendorAccount.UserId == vendorUserId.Value
                         && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                    cancellationToken);

            if (vendor is null || vendor.VendorAccount is null)
            {
                return VendorResult.Fail<VenueVendorSummaryDto>(
                    StatusCodes.Status404NotFound,
                    "Vendor profile not found for this venue.");
            }

            var oldDisplayName = vendor.DisplayNameOverride ?? vendor.VendorAccount.BusinessName;
            var oldDescription = vendor.DescriptionOverride ?? vendor.VendorAccount.Description;

            vendor.VendorAccount.BusinessName = request.BusinessName.Trim();
            vendor.VendorAccount.ContactName = request.ContactName.Trim();
            vendor.VendorAccount.Phone = NormalizeOptional(request.Phone, 40);
            vendor.VendorAccount.WebsiteUrl = websiteUrl;
            vendor.VendorAccount.Description = NormalizeOptional(request.Description, 2000);
            vendor.VendorAccount.LogoUrl = logoUrl;
            vendor.VendorAccount.UpdatedAtUtc = now;

            vendor.DisplayNameOverride = NormalizeOptional(request.DisplayNameOverride, 200);
            vendor.DescriptionOverride = NormalizeOptional(request.DescriptionOverride, 2000);
            vendor.LoadInNotes = NormalizeOptional(request.LoadInNotes, 1000);
            vendor.PhotoUrlsJson = JsonSerializer.Serialize(photoUrls);
            vendor.UpdatedAtUtc = now;

            shouldNotifyAwaitingApproval = string.Equals(
                vendor.ApprovalStatus,
                VenueVendorApprovalStatuses.Invited,
                StringComparison.Ordinal);
            if (shouldNotifyAwaitingApproval)
            {
                vendor.ApprovalStatus = VenueVendorApprovalStatuses.PendingSetup;
                vendor.IsVisibleOnStorefront = false;
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            var newDisplayName = vendor.DisplayNameOverride ?? vendor.VendorAccount.BusinessName;
            var newDescription = vendor.DescriptionOverride ?? vendor.VendorAccount.Description;
            sourceTextChanged = !string.Equals(oldDisplayName, newDisplayName, StringComparison.Ordinal)
                || !string.Equals(oldDescription, newDescription, StringComparison.Ordinal);

            updatedVenueVendorId = vendor.Id;
            summary = MapSummary(vendor, null);
        }

        if (sourceTextChanged)
        {
            await _localizationService.MarkSourceUpdatedAsync(
                LocalizableEntityTypes.VenueVendor,
                updatedVenueVendorId,
                cancellationToken);
        }

        if (shouldNotifyAwaitingApproval && !string.IsNullOrWhiteSpace(tenant.ContactEmail))
        {
            await TrySendAwaitingApprovalNotificationAsync(
                tenant.Id,
                tenant.ContactEmail,
                summary.BusinessName,
                summary.PrimaryCategory,
                cancellationToken);
        }

        return VendorResult.Ok(summary);
    }

    private async Task<Tenant?> GetActiveTenantAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        var tenantId = _tenantContext.TenantId.Value;
        return await dbContext.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
    }

    private Guid? ResolveAuthenticatedVendorUserId()
    {
        if (!_currentUserService.IsAuthenticated
            || !_currentUserService.UserId.HasValue
            || _currentUserService.TenantId.HasValue
            || !_currentUserService.IsInRole(AppRoles.Vendor))
        {
            return null;
        }

        return _currentUserService.UserId.Value;
    }

    private static async Task<(int StatusCode, string Message)?> ValidateInviteUsableAsync(
        AppDbContext dbContext,
        VendorInvite invite,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (string.Equals(invite.Status, VendorInviteStatuses.Accepted, StringComparison.Ordinal))
        {
            return (StatusCodes.Status409Conflict, "This invitation link has already been used.");
        }

        if (string.Equals(invite.Status, VendorInviteStatuses.Revoked, StringComparison.Ordinal))
        {
            return (StatusCodes.Status409Conflict, "This invitation link has been revoked by the venue.");
        }

        if (string.Equals(invite.Status, VendorInviteStatuses.Expired, StringComparison.Ordinal)
            || invite.ExpiresAtUtc <= nowUtc)
        {
            if (string.Equals(invite.Status, VendorInviteStatuses.Pending, StringComparison.Ordinal))
            {
                invite.Status = VendorInviteStatuses.Expired;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            return (StatusCodes.Status410Gone, "This invitation link has expired. Please request a new invitation from the venue.");
        }

        return null;
    }

    private async Task<bool> TrySendVendorInviteNotificationAsync(
        Guid tenantId,
        string toEmail,
        string inviteeName,
        string category,
        string inviteUrl,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _notificationService.SendTemplatedEmailAsync(
                new SendTemplatedEmailRequest(
                    ToEmail: toEmail,
                    TemplateType: NotificationTemplates.VendorInvite,
                    Tokens: new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["InviteeName"] = inviteeName,
                        ["Category"] = category,
                        ["InviteUrl"] = inviteUrl,
                        ["ExpiresAtUtc"] = expiresAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture)
                    },
                    ToName: inviteeName),
                cancellationToken);

            return result.Succeeded;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogVendorNotificationFailed(_logger, NotificationTemplates.VendorInvite, tenantId, ex);
            return false;
        }
    }

    private async Task TrySendAwaitingApprovalNotificationAsync(
        Guid tenantId,
        string venueContactEmail,
        string businessName,
        string category,
        CancellationToken cancellationToken)
    {
        try
        {
            await _notificationService.SendTemplatedEmailAsync(
                new SendTemplatedEmailRequest(
                    ToEmail: venueContactEmail,
                    TemplateType: NotificationTemplates.VendorProfileAwaitingApproval,
                    Tokens: new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["BusinessName"] = businessName,
                        ["Category"] = category
                    }),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogVendorNotificationFailed(_logger, NotificationTemplates.VendorProfileAwaitingApproval, tenantId, ex);
        }
    }

    private static string BuildAbsoluteInviteUrl(Tenant tenant, string relativeInviteUrl)
    {
        var primaryDomain = tenant.Domains
            .OrderByDescending(d => d.IsPrimary)
            .ThenByDescending(d => d.SslVerified)
            .Select(d => d.HostName)
            .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));

        return string.IsNullOrWhiteSpace(primaryDomain)
            ? relativeInviteUrl
            : $"https://{primaryDomain}{relativeInviteUrl}";
    }

    private static VenueVendorSummaryDto MapSummary(VenueVendor vendor, VendorInvite? latestInvite)
    {
        var account = vendor.VendorAccount;
        var businessName = account?.BusinessName ?? string.Empty;
        var displayName = !string.IsNullOrWhiteSpace(vendor.DisplayNameOverride)
            ? vendor.DisplayNameOverride
            : businessName;
        var description = account?.Description;
        var effectiveDescription = !string.IsNullOrWhiteSpace(vendor.DescriptionOverride)
            ? vendor.DescriptionOverride
            : description;

        return new VenueVendorSummaryDto(
            Id: vendor.Id,
            VendorAccountId: vendor.VendorAccountId,
            HasLoginAccount: account?.UserId.HasValue == true,
            BusinessName: businessName,
            DisplayName: displayName,
            ContactName: account?.ContactName ?? string.Empty,
            Email: account?.Email ?? string.Empty,
            Phone: account?.Phone,
            WebsiteUrl: account?.WebsiteUrl,
            Description: description,
            EffectiveDescription: effectiveDescription,
            LogoUrl: account?.LogoUrl,
            PrimaryCategory: vendor.PrimaryCategory,
            ApprovalStatus: vendor.ApprovalStatus,
            DisplayNameOverride: vendor.DisplayNameOverride,
            DescriptionOverride: vendor.DescriptionOverride,
            PhotoUrls: DeserializePhotoUrls(vendor.PhotoUrlsJson),
            LoadInNotes: vendor.LoadInNotes,
            ManagedByVenue: vendor.ManagedByVenue,
            IsVisibleOnStorefront: vendor.IsVisibleOnStorefront,
            ApprovedAtUtc: vendor.ApprovedAtUtc,
            SuspendedOrRemovedAtUtc: vendor.SuspendedOrRemovedAtUtc,
            CreatedAtUtc: vendor.CreatedAtUtc,
            UpdatedAtUtc: vendor.UpdatedAtUtc,
            LatestInvite: latestInvite is null
                ? null
                : new VendorInviteSummaryDto(
                    Id: latestInvite.Id,
                    VenueVendorId: latestInvite.VenueVendorId,
                    InviteeName: latestInvite.InviteeName,
                    Category: latestInvite.Category,
                    InviteeEmail: latestInvite.InviteeEmail,
                    Status: latestInvite.Status,
                    ExpiresAtUtc: latestInvite.ExpiresAtUtc,
                    AcceptedAtUtc: latestInvite.AcceptedAtUtc,
                    CreatedAtUtc: latestInvite.CreatedAtUtc));
    }

    private static List<string> DeserializePhotoUrls(string? json)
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

    private static string? ValidateRequiredText(string? value, string fieldName, int minLength, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return $"{fieldName} is required.";
        }

        var trimmed = value.Trim();
        if (trimmed.Length < minLength || trimmed.Length > maxLength)
        {
            return $"{fieldName} must be between {minLength} and {maxLength} characters.";
        }

        return null;
    }

    private static string? ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "A valid email address is required.";
        }

        var trimmed = email.Trim();
        if (trimmed.Length > 254 || trimmed.IndexOfAny(['\r', '\n']) >= 0)
        {
            return "A valid email address is required.";
        }

        if (!MailAddress.TryCreate(trimmed, out var parsed)
            || !string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return "A valid email address is required.";
        }

        return null;
    }

    private static bool TryValidateOptionalUrl(string? candidate, out string? normalized, out string? error)
    {
        normalized = null;
        error = null;

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return true;
        }

        var trimmed = candidate.Trim();
        if (trimmed.Length > 1000)
        {
            error = "URL must be 1000 characters or fewer.";
            return false;
        }

        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            normalized = trimmed;
            return true;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
        {
            normalized = trimmed;
            return true;
        }

        error = "URL must be an absolute http(s) URL or a relative path starting with '/'.";
        return false;
    }

    private static bool TryValidatePhotoUrls(
        IReadOnlyList<string>? candidates,
        out List<string> normalized,
        out string? error)
    {
        normalized = [];
        error = null;

        if (candidates is null || candidates.Count == 0)
        {
            return true;
        }

        foreach (var candidate in candidates.Where(c => !string.IsNullOrWhiteSpace(c)).Take(MaxPhotoCount))
        {
            if (!TryValidateOptionalUrl(candidate, out var clean, out error))
            {
                return false;
            }

            if (clean is not null)
            {
                normalized.Add(clean);
            }
        }

        return true;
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to send vendor notification '{TemplateType}' for tenant {TenantId}.")]
    private static partial void LogVendorNotificationFailed(ILogger logger, string templateType, Guid tenantId, Exception ex);
}
