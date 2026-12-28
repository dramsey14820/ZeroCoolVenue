using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Auth;

public sealed class AuthService : IAuthService
{
    private const string InvalidCredentialsMessage = "Invalid email or password.";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ITenantContext _tenantContext;
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IVenueMembershipService? _venueMembershipService;
    private readonly IMfaService? _mfaService;

    public AuthService(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        ITenantContext tenantContext,
        IDbContextFactory<AppDbContext> dbContextFactory,
        TimeProvider timeProvider,
        IVenueMembershipService? venueMembershipService = null,
        IMfaService? mfaService = null)
    {
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(signInManager);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _userManager = userManager;
        _signInManager = signInManager;
        _tenantContext = tenantContext;
        _dbContextFactory = dbContextFactory;
        _timeProvider = timeProvider;
        _venueMembershipService = venueMembershipService;
        _mfaService = mfaService;
    }

    public async Task<AuthResult> RegisterCustomerAsync(
        RegisterCustomerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return new AuthResult(false, StatusCodes.Status404NotFound, "Active venue tenant was not resolved.", null);
        }

        if (string.IsNullOrWhiteSpace(request.FullName)
            || string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.Password))
        {
            return new AuthResult(false, StatusCodes.Status400BadRequest, "Full name, email, and password are required.", null);
        }

        var normalizedEmail = request.Email.Trim();
        var existingUser = await _userManager.FindByEmailAsync(normalizedEmail);
        if (existingUser is not null)
        {
            return new AuthResult(false, StatusCodes.Status409Conflict, "An account with this email already exists.", null);
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = normalizedEmail,
            Email = normalizedEmail,
            FullName = request.FullName.Trim(),
            TenantId = _tenantContext.TenantId.Value,
            IsActive = true,
            CreatedAtUtc = _timeProvider.GetUtcNow()
        };

        var createResult = await _userManager.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            var isDuplicate = createResult.Errors.Any(e =>
                string.Equals(e.Code, "DuplicateEmail", StringComparison.Ordinal)
                || string.Equals(e.Code, "DuplicateUserName", StringComparison.Ordinal));
            var statusCode = isDuplicate ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
            var message = string.Join("; ", createResult.Errors.Select(e => e.Description));
            return new AuthResult(false, statusCode, message, null);
        }

        var roleResult = await _userManager.AddToRoleAsync(user, AppRoles.VenueCustomer);
        if (!roleResult.Succeeded)
        {
            var message = string.Join("; ", roleResult.Errors.Select(e => e.Description));
            return new AuthResult(false, StatusCodes.Status500InternalServerError, message, null);
        }

        await _signInManager.SignInAsync(user, isPersistent: false);

        var response = new AuthUserResponse(
            user.Id,
            user.Email ?? normalizedEmail,
            user.FullName,
            user.TenantId,
            [AppRoles.VenueCustomer]);

        return new AuthResult(true, StatusCodes.Status201Created, null, response);
    }

    public async Task<AuthResult> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
        }

        var normalizedEmail = request.Email.Trim();
        var user = await _userManager.FindByEmailAsync(normalizedEmail);
        if (user is null || !user.IsActive)
        {
            return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
        }

        var passwordResult = await _signInManager.CheckPasswordSignInAsync(
            user,
            request.Password,
            lockoutOnFailure: true);

        if (!passwordResult.Succeeded)
        {
            return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
        }

        var roles = (await _userManager.GetRolesAsync(user)).ToArray();
        var isAdministrator = roles.Contains(AppRoles.Administrator, StringComparer.Ordinal);
        var isVendor = roles.Contains(AppRoles.Vendor, StringComparer.Ordinal);
        var isVenueStaffOrAdmin = roles.Contains(AppRoles.VenueAdmin, StringComparer.Ordinal);

        if (isAdministrator)
        {
            if (user.TenantId.HasValue)
            {
                return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
            }
        }
        else if (isVendor)
        {
            if (user.TenantId.HasValue)
            {
                return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
            }

            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

            if (_tenantContext.IsPlatformRoot)
            {
                var hasVendorAccount = await dbContext.VendorAccounts
                    .AsNoTracking()
                    .AnyAsync(a => a.UserId == user.Id, cancellationToken);

                if (!hasVendorAccount)
                {
                    return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
                }
            }
            else
            {
                if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
                {
                    return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
                }

                var hasVenueMembership = await dbContext.VenueVendors
                    .AsNoTracking()
                    .AnyAsync(
                        v => v.VendorAccount != null
                             && v.VendorAccount.UserId == user.Id
                             && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                        cancellationToken);

                if (!hasVenueMembership)
                {
                    return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
                }
            }
        }
        else if (isVenueStaffOrAdmin)
        {
            if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
            {
                return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
            }

            var hasMembership = _venueMembershipService is not null
                ? await _venueMembershipService.HasAccessAsync(
                    user.Id,
                    _tenantContext.TenantId.Value,
                    VenueMembershipRoles.ReadOnly,
                    cancellationToken)
                : user.TenantId.HasValue && user.TenantId.Value == _tenantContext.TenantId.Value;

            if (!hasMembership)
            {
                return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
            }
        }
        else if (!_tenantContext.IsResolved
            || !_tenantContext.TenantId.HasValue
            || !user.TenantId.HasValue
            || user.TenantId.Value != _tenantContext.TenantId.Value)
        {
            return new AuthResult(false, StatusCodes.Status401Unauthorized, InvalidCredentialsMessage, null);
        }

        if (user.MfaEnabled && _mfaService is not null && MfaService.GetEffectiveMethods(user).Count > 0)
        {
            var challengeResult = await _mfaService.BeginLoginChallengeAsync(
                user.Id,
                _tenantContext.TenantId,
                request.RememberMe,
                cancellationToken);

            if (!challengeResult.Succeeded || challengeResult.Value is null)
            {
                return new AuthResult(
                    false,
                    challengeResult.StatusCode,
                    challengeResult.ErrorMessage ?? "Could not start MFA verification.",
                    null);
            }

            var challenge = challengeResult.Value;
            return new AuthResult(
                Succeeded: true,
                StatusCode: StatusCodes.Status200OK,
                ErrorMessage: null,
                User: null,
                RequiresMfa: true,
                MfaChallengeToken: challenge.ChallengeToken,
                AvailableMfaMethods: challenge.AvailableMethods,
                DefaultMfaMethod: challenge.DefaultMethod,
                MfaMaskedEmail: challenge.MaskedEmail,
                MfaMaskedPhoneNumber: challenge.MaskedPhoneNumber);
        }

        await _signInManager.SignInAsync(user, request.RememberMe);

        var responseTenantId = isAdministrator || isVendor
            ? null
            : _tenantContext.TenantId ?? user.TenantId;

        var response = new AuthUserResponse(
            user.Id,
            user.Email ?? normalizedEmail,
            user.FullName,
            responseTenantId,
            roles);

        return new AuthResult(true, StatusCodes.Status200OK, null, response);
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _signInManager.SignOutAsync();
    }
}
