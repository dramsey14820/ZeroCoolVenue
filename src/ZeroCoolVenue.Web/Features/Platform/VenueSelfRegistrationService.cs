using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Platform;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Platform;

public sealed partial class VenueSelfRegistrationService : IVenueSelfRegistrationService
{
    private const int DefaultMaxAdminSeats = 5;

    private static readonly HashSet<string> ReservedSlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        "www",
        "api",
        "app",
        "admin",
        "superadmin",
        "mail",
        "smtp",
        "imap",
        "pop",
        "ftp",
        "cdn",
        "static",
        "assets",
        "uploads",
        "auth",
        "login",
        "logout",
        "register",
        "register-venue",
        "register-vendor",
        "signup",
        "vendor",
        "vendors",
        "marketplace",
        "portal",
        "account",
        "billing",
        "payments",
        "support",
        "help",
        "status",
        "docs",
        "blog",
        "dev",
        "staging",
        "test",
        "demo",
        "root",
        "platform",
        "zerocool",
        "zerocoolvenue",
        "localhost",
        "ns1",
        "ns2"
    };

    private readonly AppDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly ISaasBillingService _saasBillingService;
    private readonly ITenantResolver _tenantResolver;
    private readonly TenancyOptions _tenancyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VenueSelfRegistrationService> _logger;

    public VenueSelfRegistrationService(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        ISaasBillingService saasBillingService,
        ITenantResolver tenantResolver,
        IOptions<TenancyOptions> tenancyOptions,
        TimeProvider timeProvider,
        ILogger<VenueSelfRegistrationService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(roleManager);
        ArgumentNullException.ThrowIfNull(saasBillingService);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(tenancyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContext = dbContext;
        _userManager = userManager;
        _roleManager = roleManager;
        _saasBillingService = saasBillingService;
        _tenantResolver = tenantResolver;
        _tenancyOptions = tenancyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{1,61}[a-z0-9])$", RegexOptions.CultureInvariant)]
    private static partial Regex DnsLabelSlugRegex();

    public async Task<VenueSelfRegistrationResult<SlugAvailabilityResponse>> CheckSlugAvailabilityAsync(
        string? slug,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeSlug(slug);
        var baseDomain = ResolveBaseDomain();
        var subdomainHost = string.IsNullOrEmpty(normalized) ? baseDomain : $"{normalized}.{baseDomain}";

        var formatError = ValidateSlugFormat(normalized);
        if (formatError is not null)
        {
            return VenueSelfRegistrationResult.Ok(new SlugAvailabilityResponse(
                NormalizedSlug: normalized,
                SubdomainHost: subdomainHost,
                IsAvailable: false,
                Reason: formatError));
        }

        if (ReservedSlugs.Contains(normalized))
        {
            return VenueSelfRegistrationResult.Ok(new SlugAvailabilityResponse(
                NormalizedSlug: normalized,
                SubdomainHost: subdomainHost,
                IsAvailable: false,
                Reason: "This subdomain slug is reserved. Please choose another."));
        }

        var slugTaken = await _dbContext.Tenants
            .AsNoTracking()
            .AnyAsync(t => t.Slug == normalized, cancellationToken);

        if (slugTaken)
        {
            return VenueSelfRegistrationResult.Ok(new SlugAvailabilityResponse(
                NormalizedSlug: normalized,
                SubdomainHost: subdomainHost,
                IsAvailable: false,
                Reason: $"'{normalized}' is already taken."));
        }

        var hostTaken = await _dbContext.TenantDomains
            .AsNoTracking()
            .AnyAsync(d => d.HostName == subdomainHost, cancellationToken);

        if (hostTaken)
        {
            return VenueSelfRegistrationResult.Ok(new SlugAvailabilityResponse(
                NormalizedSlug: normalized,
                SubdomainHost: subdomainHost,
                IsAvailable: false,
                Reason: $"'{subdomainHost}' is already assigned to another venue."));
        }

        return VenueSelfRegistrationResult.Ok(new SlugAvailabilityResponse(
            NormalizedSlug: normalized,
            SubdomainHost: subdomainHost,
            IsAvailable: true,
            Reason: null));
    }

    public async Task<VenueSelfRegistrationResult<VenueSelfRegistrationResponse>> RegisterVenueAsync(
        RegisterVenueRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.AcceptedTerms)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "You must accept the ZeroCoolVenue platform terms to register a venue.");
        }

        var venueName = request.VenueName?.Trim() ?? string.Empty;
        if (venueName.Length < 2 || venueName.Length > 200)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "Venue name must be between 2 and 200 characters.");
        }

        var slug = NormalizeSlug(request.Slug);
        var slugError = ValidateSlugFormat(slug);
        if (slugError is not null)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                slugError);
        }

        if (ReservedSlugs.Contains(slug))
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "This subdomain slug is reserved. Please choose another.");
        }

        var ownerFullName = request.OwnerFullName?.Trim() ?? string.Empty;
        if (ownerFullName.Length < 2 || ownerFullName.Length > 150)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "Owner full name must be between 2 and 150 characters.");
        }

        var ownerEmail = request.OwnerEmail?.Trim() ?? string.Empty;
        if (!IsValidEmail(ownerEmail))
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "A valid owner email address is required.");
        }

        var password = request.Password ?? string.Empty;
        if (string.IsNullOrWhiteSpace(password))
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "Password is required.");
        }

        var timeZoneId = string.IsNullOrWhiteSpace(request.TimeZoneId)
            ? "America/Chicago"
            : request.TimeZoneId.Trim();

        if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _))
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "Please select a valid IANA timezone.");
        }

        var contactEmail = string.IsNullOrWhiteSpace(request.ContactEmail)
            ? ownerEmail
            : request.ContactEmail.Trim();

        if (!IsValidEmail(contactEmail))
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "Venue contact email must be a valid email address.");
        }

        if (!string.IsNullOrWhiteSpace(request.ContactPhone) && request.ContactPhone.Trim().Length > 40)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "Contact phone must be 40 characters or fewer.");
        }

        if (!string.IsNullOrWhiteSpace(request.AddressLine) && request.AddressLine.Trim().Length > 250)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "Street address must be 250 characters or fewer.");
        }

        if (!string.IsNullOrWhiteSpace(request.CityStateZip) && request.CityStateZip.Trim().Length > 150)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status400BadRequest,
                "City, state, and ZIP must be 150 characters or fewer.");
        }

        var contactPhone = NormalizeOptional(request.ContactPhone, 40) ?? string.Empty;
        var addressLine = NormalizeOptional(request.AddressLine, 250) ?? string.Empty;
        var cityStateZip = NormalizeOptional(request.CityStateZip, 150) ?? string.Empty;

        var probeUser = new ApplicationUser
        {
            UserName = ownerEmail,
            Email = ownerEmail,
            FullName = ownerFullName
        };

        foreach (var validator in _userManager.PasswordValidators)
        {
            var passwordValidation = await validator.ValidateAsync(_userManager, probeUser, password);
            if (!passwordValidation.Succeeded)
            {
                var errors = string.Join("; ", passwordValidation.Errors.Select(e => e.Description));
                return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                    StatusCodes.Status400BadRequest,
                    errors);
            }
        }

        var baseDomain = ResolveBaseDomain();
        var subdomainHost = $"{slug}.{baseDomain}";

        var slugExists = await _dbContext.Tenants
            .AsNoTracking()
            .AnyAsync(t => t.Slug == slug, cancellationToken);
        if (slugExists)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status409Conflict,
                $"Subdomain slug '{slug}' is already in use.");
        }

        var hostExists = await _dbContext.TenantDomains
            .AsNoTracking()
            .AnyAsync(d => d.HostName == subdomainHost, cancellationToken);
        if (hostExists)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status409Conflict,
                $"Subdomain '{subdomainHost}' is already assigned to another venue.");
        }

        var existingUser = await _userManager.FindByEmailAsync(ownerEmail);
        if (existingUser is not null)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status409Conflict,
                "An account with this email already exists.");
        }

        await IdentitySeeder.SeedRolesAsync(_roleManager, cancellationToken);

        var nowUtc = _timeProvider.GetUtcNow();
        var tenantId = Guid.NewGuid();
        var ownerUserId = Guid.NewGuid();

        var defaultTheme = new TenantThemeConfig(
            Tagline: $"Welcome to {venueName}",
            PrimaryColor: "#093d2f",
            SecondaryColor: "#faf7f2",
            AccentColor: "#a98754",
            TextColor: "#141414",
            HeadingFont: "'Cormorant Garamond', Georgia, serif",
            BodyFont: "'Inter', 'Segoe UI', sans-serif");

        var defaultBookingRules = new TenantBookingRules(
            AllowedDaysOfWeek: [1, 2, 3, 4, 5, 6],
            StartHourLocal: 11,
            EndHourLocal: 19,
            SlotDurationMinutes: 60,
            MinLeadHours: 48);

        var defaultPaymentRules = new TenantPaymentRules(
            DepositAmountCents: 50000,
            DepositNonRefundable: true,
            BalanceDueDaysBeforeEvent: 30);

        var tenant = new Tenant
        {
            Id = tenantId,
            Name = venueName,
            Slug = slug,
            IsActive = true,
            IsSitePublished = false,
            SiteDraftJson = null,
            SiteDraftUpdatedAtUtc = nowUtc,
            SitePublishedAtUtc = null,
            MaxAdminSeats = DefaultMaxAdminSeats,
            TimeZoneId = timeZoneId,
            ContactPhone = contactPhone,
            ContactEmail = contactEmail,
            AddressLine = addressLine,
            CityStateZip = cityStateZip,
            ThemeJson = JsonSerializer.Serialize(defaultTheme),
            BookingRulesJson = JsonSerializer.Serialize(defaultBookingRules),
            PaymentRulesJson = JsonSerializer.Serialize(defaultPaymentRules),
            ProviderConfigJson = "{}",
            HomePageConfigJson = "{}",
            SiteNavigationJson = "{}",
            LocalizationConfigJson = "{}",
            VendorPolicyJson = "{}",
            CreatedAtUtc = nowUtc,
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    HostName = subdomainHost,
                    IsPrimary = true,
                    SslVerified = true,
                    VerificationToken = RandomNumberGenerator.GetHexString(32, lowercase: true),
                    VerificationStatus = DomainVerificationStatuses.Verified,
                    VerifiedAtUtc = nowUtc
                }
            ]
        };

        var ownerUser = new ApplicationUser
        {
            Id = ownerUserId,
            UserName = ownerEmail,
            Email = ownerEmail,
            FullName = ownerFullName,
            TenantId = tenantId,
            IsActive = true,
            CreatedAtUtc = nowUtc
        };

        var isRelational = _dbContext.Database.IsRelational();
        await using var transaction = isRelational
            ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        _dbContext.Tenants.Add(tenant);
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status409Conflict,
                $"Subdomain slug '{slug}' is already in use. Please choose another.");
        }

        var createUserResult = await _userManager.CreateAsync(ownerUser, password);
        if (!createUserResult.Succeeded)
        {
            await RollbackProvisioningAsync(transaction, tenant, ownerUser: null, cancellationToken);
            var isDuplicate = createUserResult.Errors.Any(e =>
                string.Equals(e.Code, "DuplicateEmail", StringComparison.Ordinal)
                || string.Equals(e.Code, "DuplicateUserName", StringComparison.Ordinal));
            var statusCode = isDuplicate ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
            var message = string.Join("; ", createUserResult.Errors.Select(e => e.Description));
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(statusCode, message);
        }

        var roleResult = await _userManager.AddToRoleAsync(ownerUser, AppRoles.VenueAdmin);
        if (!roleResult.Succeeded)
        {
            await RollbackProvisioningAsync(transaction, tenant, ownerUser, cancellationToken);
            var message = string.Join("; ", roleResult.Errors.Select(e => e.Description));
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status500InternalServerError,
                message);
        }

        _dbContext.UserVenueMemberships.Add(new UserVenueMembership
        {
            Id = Guid.NewGuid(),
            UserId = ownerUser.Id,
            TenantId = tenantId,
            Role = VenueMembershipRoles.Owner,
            IsPrimaryOwner = true,
            IsActive = true,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        });

        _dbContext.VenueSetupProgress.Add(new VenueSetupProgress
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            State = SetupProgressStates.NotStarted,
            ProgressPercent = 0,
            HasActiveDoneForYou = false,
            StartedAtUtc = nowUtc,
            LastActivityAtUtc = nowUtc,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        var startSubResult = await _saasBillingService.StartVenueSubscriptionAsync(
            tenantId,
            ownerUser.Id,
            planCode: null,
            cancellationToken);

        if (!startSubResult.Succeeded || startSubResult.Value is null)
        {
            return VenueSelfRegistrationResult.Fail<VenueSelfRegistrationResponse>(
                StatusCodes.Status500InternalServerError,
                startSubResult.ErrorMessage ?? "Venue created, but initial subscription could not be provisioned.");
        }

        var trialSubResult = await _saasBillingService.UpdateSubscriptionStatusAsync(
            tenantId,
            new UpdateVenueSubscriptionStatusRequest(VenueSubscriptionStatuses.Trialing, startSubResult.Value.PlanCode),
            cancellationToken);

        var subscription = trialSubResult.Succeeded && trialSubResult.Value is not null
            ? trialSubResult.Value
            : startSubResult.Value;

        _tenantResolver.EvictHost(subdomainHost);
        _tenantResolver.EvictSlug(slug);

        LogVenueSelfRegistered(_logger, tenantId, slug, subdomainHost, ownerUser.Id);

        var response = new VenueSelfRegistrationResponse(
            TenantId: tenantId,
            VenueName: venueName,
            Slug: slug,
            SubdomainHost: subdomainHost,
            AdminUrl: $"https://{subdomainHost}/admin/setup",
            OwnerUserId: ownerUser.Id,
            OwnerEmail: ownerEmail,
            IsSitePublished: false,
            Subscription: subscription);

        return VenueSelfRegistrationResult.Ok(response, StatusCodes.Status201Created);
    }

    private async Task RollbackProvisioningAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction,
        Tenant tenant,
        ApplicationUser? ownerUser,
        CancellationToken cancellationToken)
    {
        if (transaction is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return;
        }

        if (ownerUser is not null)
        {
            await _userManager.DeleteAsync(ownerUser);
        }

        _dbContext.Tenants.Remove(tenant);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private string ResolveBaseDomain() =>
        string.IsNullOrWhiteSpace(_tenancyOptions.PlatformBaseDomain)
            ? "zerocoolvenue.com"
            : _tenancyOptions.PlatformBaseDomain.Trim().ToLowerInvariant();

    private static string NormalizeSlug(string? rawSlug) =>
        (rawSlug ?? string.Empty).Trim().ToLowerInvariant();

    private static string? ValidateSlugFormat(string slug)
    {
        if (slug.Length is < 3 or > 63)
        {
            return "Subdomain slug must be between 3 and 63 characters.";
        }

        if (slug.Contains("--", StringComparison.Ordinal) || !DnsLabelSlugRegex().IsMatch(slug))
        {
            return "Subdomain slug must use lowercase letters, numbers, and single hyphens (no leading or trailing hyphens).";
        }

        return null;
    }

    private static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var trimmed = email.Trim();
        if (trimmed.Length > 254 || trimmed.Contains('\r', StringComparison.Ordinal) || trimmed.Contains('\n', StringComparison.Ordinal))
        {
            return false;
        }

        return MailAddress.TryCreate(trimmed, out var parsed)
            && string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        if (ex.InnerException is PostgresException pgEx
            && string.Equals(pgEx.SqlState, PostgresErrorCodes.UniqueViolation, StringComparison.Ordinal))
        {
            return true;
        }

        return ex.InnerException is not null
            && string.Equals(ex.InnerException.GetType().Name, "SqliteException", StringComparison.Ordinal)
            && ex.InnerException.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Self-registered new venue tenant {TenantId} ({Slug} -> {SubdomainHost}) for owner {OwnerUserId}")]
    private static partial void LogVenueSelfRegistered(
        ILogger logger,
        Guid tenantId,
        string slug,
        string subdomainHost,
        Guid ownerUserId);
}
