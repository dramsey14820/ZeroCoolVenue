using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.PlatformAdmin;

public sealed partial class PlatformAdminService : IPlatformAdminService
{
    private const int MinAdminSeats = 1;
    private const int MaxAllowedAdminSeats = 50;

    private readonly AppDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly ITenantResolver _tenantResolver;
    private readonly TimeProvider _timeProvider;
    private readonly ISaasBillingService? _saasBillingService;

    public PlatformAdminService(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        ITenantResolver tenantResolver,
        TimeProvider timeProvider,
        ISaasBillingService? saasBillingService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(roleManager);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _userManager = userManager;
        _roleManager = roleManager;
        _tenantResolver = tenantResolver;
        _timeProvider = timeProvider;
        _saasBillingService = saasBillingService;
    }

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();

    public async Task<PlatformOverviewResponse> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        var tenants = await _dbContext.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .OrderBy(t => t.Name)
            .ToListAsync(cancellationToken);

        var venueAdminRoleId = await _dbContext.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueAdmin)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var venueCustomerRoleId = await _dbContext.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueCustomer)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var activeAdminsByTenant = new Dictionary<Guid, HashSet<Guid>>();
        var allAdminUserIds = new HashSet<Guid>();

        var membershipRows = await _dbContext.UserVenueMemberships
            .AsNoTracking()
            .Where(m => m.User != null)
            .Select(m => new
            {
                m.UserId,
                m.TenantId,
                MembershipActive = m.IsActive,
                UserActive = m.User!.IsActive
            })
            .ToListAsync(cancellationToken);

        var usersWithMemberships = membershipRows.Select(m => m.UserId).ToHashSet();
        foreach (var row in membershipRows)
        {
            allAdminUserIds.Add(row.UserId);
            if (row.MembershipActive && row.UserActive)
            {
                if (!activeAdminsByTenant.TryGetValue(row.TenantId, out var set))
                {
                    set = [];
                    activeAdminsByTenant[row.TenantId] = set;
                }

                set.Add(row.UserId);
            }
        }

        if (venueAdminRoleId.HasValue)
        {
            var legacyAdmins = await (
                from user in _dbContext.Users.AsNoTracking()
                join userRole in _dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
                where userRole.RoleId == venueAdminRoleId.Value && user.TenantId.HasValue
                select new
                {
                    user.Id,
                    TenantId = user.TenantId!.Value,
                    user.IsActive
                }).ToListAsync(cancellationToken);

            foreach (var item in legacyAdmins)
            {
                if (usersWithMemberships.Contains(item.Id))
                {
                    continue;
                }

                allAdminUserIds.Add(item.Id);
                if (item.IsActive)
                {
                    if (!activeAdminsByTenant.TryGetValue(item.TenantId, out var set))
                    {
                        set = [];
                        activeAdminsByTenant[item.TenantId] = set;
                    }

                    set.Add(item.Id);
                }
            }
        }

        var totalVenueAdmins = allAdminUserIds.Count;

        var totalVenueCustomers = 0;
        if (venueCustomerRoleId.HasValue)
        {
            totalVenueCustomers = await (
                from user in _dbContext.Users.AsNoTracking()
                join userRole in _dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
                where userRole.RoleId == venueCustomerRoleId.Value && user.TenantId.HasValue
                select user.Id).CountAsync(cancellationToken);
        }

        var summaries = tenants.Select(t =>
        {
            var primaryDomain = t.Domains
                .OrderByDescending(d => d.IsPrimary)
                .ThenBy(d => d.HostName, StringComparer.Ordinal)
                .FirstOrDefault()?.HostName;

            var usedSeats = activeAdminsByTenant.TryGetValue(t.Id, out var seatSet) ? seatSet.Count : 0;

            return new TenantSummaryResponse(
                Id: t.Id,
                Name: t.Name,
                Slug: t.Slug,
                IsActive: t.IsActive,
                TimeZoneId: t.TimeZoneId,
                MaxAdminSeats: t.MaxAdminSeats,
                UsedAdminSeats: usedSeats,
                PrimaryHostName: primaryDomain,
                CreatedAtUtc: t.CreatedAtUtc);
        }).ToList();

        var activeCount = tenants.Count(t => t.IsActive);

        return new PlatformOverviewResponse(
            TotalTenants: tenants.Count,
            ActiveTenants: activeCount,
            SuspendedTenants: tenants.Count - activeCount,
            TotalVenueAdmins: totalVenueAdmins,
            TotalVenueCustomers: totalVenueCustomers,
            Tenants: summaries);
    }

    public async Task<PlatformResult<TenantDetailResponse>> GetTenantByIdAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var usedSeats = await CountActiveVenueAdminsAsync(tenant.Id, cancellationToken);
        return PlatformResult.Ok(MapToDetail(tenant, usedSeats));
    }

    public async Task<PlatformResult<TenantDetailResponse>> ProvisionTenantAsync(
        ProvisionTenantRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Tenant name is required and must be 200 characters or fewer.");
        }

        var slug = NormalizeSlug(request.Slug);
        if (slug.Length < 2 || slug.Length > 100 || !SlugRegex().IsMatch(slug))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Slug must be 2–100 lowercase alphanumeric characters or hyphens.");
        }

        var primaryHost = NormalizeHost(request.PrimaryHostName);
        if (!IsValidHostName(primaryHost))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Primary hostname must be a valid DNS hostname.");
        }

        var timeZoneId = request.TimeZoneId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(timeZoneId) || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "TimeZoneId is invalid.");
        }

        if (request.MaxAdminSeats < MinAdminSeats || request.MaxAdminSeats > MaxAllowedAdminSeats)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, $"MaxAdminSeats must be between {MinAdminSeats} and {MaxAllowedAdminSeats}.");
        }

        var contactError = ValidateOptionalContactFields(
            request.ContactPhone,
            request.ContactEmail,
            request.AddressLine,
            request.CityStateZip);
        if (contactError is not null)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, contactError);
        }

        var adminFullName = request.InitialAdminFullName?.Trim() ?? string.Empty;
        var adminEmail = request.InitialAdminEmail?.Trim() ?? string.Empty;
        var adminPassword = request.InitialAdminPassword ?? string.Empty;

        if (string.IsNullOrWhiteSpace(adminFullName) || adminFullName.Length > 150)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Initial admin full name is required and must be 150 characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(adminEmail) || !adminEmail.Contains('@', StringComparison.Ordinal))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "A valid initial admin email is required.");
        }

        if (string.IsNullOrWhiteSpace(adminPassword))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Initial admin password is required.");
        }

        var slugExists = await _dbContext.Tenants
            .AsNoTracking()
            .AnyAsync(t => t.Slug == slug, cancellationToken);
        if (slugExists)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status409Conflict, $"Tenant slug '{slug}' is already in use.");
        }

        var hostExists = await _dbContext.TenantDomains
            .AsNoTracking()
            .AnyAsync(d => d.HostName == primaryHost, cancellationToken);
        if (hostExists)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status409Conflict, $"Hostname '{primaryHost}' is already assigned to another tenant.");
        }

        var existingUser = await _userManager.FindByEmailAsync(adminEmail);
        if (existingUser is not null)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status409Conflict, $"Email '{adminEmail}' is already registered.");
        }

        var probeUser = new ApplicationUser
        {
            UserName = adminEmail,
            Email = adminEmail,
            FullName = adminFullName
        };

        foreach (var validator in _userManager.PasswordValidators)
        {
            var passwordValidation = await validator.ValidateAsync(_userManager, probeUser, adminPassword);
            if (!passwordValidation.Succeeded)
            {
                var errors = string.Join("; ", passwordValidation.Errors.Select(e => e.Description));
                return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, errors);
            }
        }

        await IdentitySeeder.SeedRolesAsync(_roleManager, cancellationToken);

        var nowUtc = _timeProvider.GetUtcNow();
        var tenantId = Guid.NewGuid();
        var domainId = Guid.NewGuid();

        var defaultTheme = new TenantThemeConfig(
            Tagline: $"Welcome to {name}",
            PrimaryColor: "#1B365D",
            SecondaryColor: "#F8F5F0",
            AccentColor: "#C5A059",
            TextColor: "#222222",
            HeadingFont: "'Cormorant Garamond', serif",
            BodyFont: "'Plus Jakarta Sans', sans-serif");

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
            Name = name,
            Slug = slug,
            IsActive = true,
            MaxAdminSeats = request.MaxAdminSeats,
            TimeZoneId = timeZoneId,
            ContactPhone = request.ContactPhone?.Trim() ?? string.Empty,
            ContactEmail = request.ContactEmail?.Trim() ?? string.Empty,
            AddressLine = request.AddressLine?.Trim() ?? string.Empty,
            CityStateZip = request.CityStateZip?.Trim() ?? string.Empty,
            ThemeJson = JsonSerializer.Serialize(defaultTheme),
            BookingRulesJson = JsonSerializer.Serialize(defaultBookingRules),
            PaymentRulesJson = JsonSerializer.Serialize(defaultPaymentRules),
            ProviderConfigJson = "{}",
            CreatedAtUtc = nowUtc,
            Domains =
            [
                new TenantDomain
                {
                    Id = domainId,
                    TenantId = tenantId,
                    HostName = primaryHost,
                    IsPrimary = true,
                    SslVerified = false,
                    VerificationToken = RandomNumberGenerator.GetHexString(32, lowercase: true),
                    VerificationStatus = DomainVerificationStatuses.Pending
                }
            ]
        };

        var adminUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = adminEmail,
            Email = adminEmail,
            FullName = adminFullName,
            TenantId = tenantId,
            IsActive = true,
            CreatedAtUtc = nowUtc
        };

        var isRelational = _dbContext.Database.IsRelational();
        await using var transaction = isRelational
            ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        _dbContext.Tenants.Add(tenant);
        await _dbContext.SaveChangesAsync(cancellationToken);

        var createUserResult = await _userManager.CreateAsync(adminUser, adminPassword);
        if (!createUserResult.Succeeded)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            else
            {
                _dbContext.Tenants.Remove(tenant);
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            var errors = string.Join("; ", createUserResult.Errors.Select(e => e.Description));
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, errors);
        }

        var roleResult = await _userManager.AddToRoleAsync(adminUser, AppRoles.VenueAdmin);
        if (!roleResult.Succeeded)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            else
            {
                await _userManager.DeleteAsync(adminUser);
                _dbContext.Tenants.Remove(tenant);
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            var errors = string.Join("; ", roleResult.Errors.Select(e => e.Description));
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, errors);
        }

        _dbContext.UserVenueMemberships.Add(new UserVenueMembership
        {
            Id = Guid.NewGuid(),
            UserId = adminUser.Id,
            TenantId = tenantId,
            Role = VenueMembershipRoles.Owner,
            IsPrimaryOwner = true,
            IsActive = true,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        });
        await _dbContext.SaveChangesAsync(cancellationToken);

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        if (_saasBillingService is not null)
        {
            await _saasBillingService.StartVenueSubscriptionAsync(tenantId, adminUser.Id, cancellationToken: cancellationToken);
        }

        _tenantResolver.EvictHost(primaryHost);
        _tenantResolver.EvictSlug(slug);

        return PlatformResult.Ok(MapToDetail(tenant, usedAdminSeats: 1), StatusCodes.Status201Created);
    }

    public async Task<PlatformResult<TenantDetailResponse>> UpdateTenantAsync(
        Guid tenantId,
        UpdateTenantRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Tenant name is required and must be 200 characters or fewer.");
        }

        var timeZoneId = request.TimeZoneId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(timeZoneId) || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "TimeZoneId is invalid.");
        }

        if (request.MaxAdminSeats < MinAdminSeats || request.MaxAdminSeats > MaxAllowedAdminSeats)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, $"MaxAdminSeats must be between {MinAdminSeats} and {MaxAllowedAdminSeats}.");
        }

        var contactError = ValidateOptionalContactFields(
            request.ContactPhone,
            request.ContactEmail,
            request.AddressLine,
            request.CityStateZip);
        if (contactError is not null)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, contactError);
        }

        var tenant = await _dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var usedSeats = await CountActiveVenueAdminsAsync(tenant.Id, cancellationToken);
        if (request.MaxAdminSeats < usedSeats)
        {
            return PlatformResult.Fail<TenantDetailResponse>(
                StatusCodes.Status400BadRequest,
                $"MaxAdminSeats ({request.MaxAdminSeats}) cannot be less than active VenueAdmin seats ({usedSeats}).");
        }

        tenant.Name = name;
        tenant.TimeZoneId = timeZoneId;
        tenant.MaxAdminSeats = request.MaxAdminSeats;
        tenant.ContactPhone = request.ContactPhone?.Trim() ?? string.Empty;
        tenant.ContactEmail = request.ContactEmail?.Trim() ?? string.Empty;
        tenant.AddressLine = request.AddressLine?.Trim() ?? string.Empty;
        tenant.CityStateZip = request.CityStateZip?.Trim() ?? string.Empty;

        await _dbContext.SaveChangesAsync(cancellationToken);

        EvictTenantCache(tenant);

        return PlatformResult.Ok(MapToDetail(tenant, usedSeats));
    }

    public async Task<PlatformResult<TenantDetailResponse>> SetTenantStatusAsync(
        Guid tenantId,
        SetTenantStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tenant = await _dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        tenant.IsActive = request.IsActive;
        await _dbContext.SaveChangesAsync(cancellationToken);

        EvictTenantCache(tenant);

        var usedSeats = await CountActiveVenueAdminsAsync(tenant.Id, cancellationToken);
        return PlatformResult.Ok(MapToDetail(tenant, usedSeats));
    }

    public async Task<PlatformResult<TenantDomainResponse>> AddTenantDomainAsync(
        Guid tenantId,
        AddTenantDomainRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hostName = NormalizeHost(request.HostName);
        if (!IsValidHostName(hostName))
        {
            return PlatformResult.Fail<TenantDomainResponse>(StatusCodes.Status400BadRequest, "Hostname must be a valid DNS hostname.");
        }

        var tenant = await _dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<TenantDomainResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var hostExists = await _dbContext.TenantDomains
            .AsNoTracking()
            .AnyAsync(d => d.HostName == hostName, cancellationToken);
        if (hostExists)
        {
            return PlatformResult.Fail<TenantDomainResponse>(StatusCodes.Status409Conflict, $"Hostname '{hostName}' is already assigned.");
        }

        var makePrimary = request.IsPrimary || tenant.Domains.Count == 0;
        if (makePrimary)
        {
            foreach (var existingDomain in tenant.Domains)
            {
                existingDomain.IsPrimary = false;
            }
        }

        var domain = new TenantDomain
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            HostName = hostName,
            IsPrimary = makePrimary,
            SslVerified = request.SslVerified,
            VerificationToken = RandomNumberGenerator.GetHexString(32, lowercase: true),
            VerificationStatus = request.SslVerified
                ? DomainVerificationStatuses.Verified
                : DomainVerificationStatuses.Pending
        };

        _dbContext.TenantDomains.Add(domain);
        await _dbContext.SaveChangesAsync(cancellationToken);

        _tenantResolver.EvictHost(hostName);
        _tenantResolver.EvictSlug(tenant.Slug);

        return PlatformResult.Ok(
            new TenantDomainResponse(domain.Id, domain.HostName, domain.IsPrimary, domain.SslVerified),
            StatusCodes.Status201Created);
    }

    public async Task<PlatformResult> RemoveTenantDomainAsync(
        Guid tenantId,
        Guid domainId,
        CancellationToken cancellationToken = default)
    {
        var tenant = await _dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var domain = tenant.Domains.FirstOrDefault(d => d.Id == domainId);
        if (domain is null)
        {
            return PlatformResult.Fail(StatusCodes.Status404NotFound, "Tenant domain not found.");
        }

        if (tenant.Domains.Count <= 1)
        {
            return PlatformResult.Fail(StatusCodes.Status400BadRequest, "Cannot remove the last remaining domain for a tenant.");
        }

        var removedHost = domain.HostName;
        var wasPrimary = domain.IsPrimary;

        _dbContext.TenantDomains.Remove(domain);

        if (wasPrimary)
        {
            var nextPrimary = tenant.Domains
                .Where(d => d.Id != domainId)
                .OrderBy(d => d.HostName, StringComparer.Ordinal)
                .First();
            nextPrimary.IsPrimary = true;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        _tenantResolver.EvictHost(removedHost);
        _tenantResolver.EvictSlug(tenant.Slug);

        return PlatformResult.Ok(StatusCodes.Status204NoContent);
    }

    private async Task<int> CountActiveVenueAdminsAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var activeMemberIds = (await _dbContext.UserVenueMemberships
            .AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.IsActive && m.User != null && m.User.IsActive)
            .Select(m => m.UserId)
            .ToListAsync(cancellationToken)).ToHashSet();

        var venueAdminRoleId = await _dbContext.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueAdmin)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (!venueAdminRoleId.HasValue)
        {
            return activeMemberIds.Count;
        }

        var usersWithAnyMembership = (await _dbContext.UserVenueMemberships
            .AsNoTracking()
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken)).ToHashSet();

        var legacyIds = await (
            from user in _dbContext.Users.AsNoTracking()
            join userRole in _dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
            where userRole.RoleId == venueAdminRoleId.Value
                && user.TenantId == tenantId
                && user.IsActive
            select user.Id).ToListAsync(cancellationToken);

        foreach (var id in legacyIds)
        {
            if (!usersWithAnyMembership.Contains(id))
            {
                activeMemberIds.Add(id);
            }
        }

        return activeMemberIds.Count;
    }

    private void EvictTenantCache(Tenant tenant)
    {
        foreach (var domain in tenant.Domains)
        {
            _tenantResolver.EvictHost(domain.HostName);
        }

        _tenantResolver.EvictSlug(tenant.Slug);
    }

    private static TenantDetailResponse MapToDetail(Tenant tenant, int usedAdminSeats) =>
        new(
            Id: tenant.Id,
            Name: tenant.Name,
            Slug: tenant.Slug,
            IsActive: tenant.IsActive,
            TimeZoneId: tenant.TimeZoneId,
            MaxAdminSeats: tenant.MaxAdminSeats,
            UsedAdminSeats: usedAdminSeats,
            ContactPhone: tenant.ContactPhone,
            ContactEmail: tenant.ContactEmail,
            AddressLine: tenant.AddressLine,
            CityStateZip: tenant.CityStateZip,
            CreatedAtUtc: tenant.CreatedAtUtc,
            Domains: tenant.Domains
                .OrderByDescending(d => d.IsPrimary)
                .ThenBy(d => d.HostName, StringComparer.Ordinal)
                .Select(d => new TenantDomainResponse(d.Id, d.HostName, d.IsPrimary, d.SslVerified))
                .ToList());

    private static string? ValidateOptionalContactFields(
        string? contactPhone,
        string? contactEmail,
        string? addressLine,
        string? cityStateZip)
    {
        if (contactPhone is not null && contactPhone.Trim().Length > 40)
        {
            return "ContactPhone must be 40 characters or fewer.";
        }

        if (contactEmail is not null && contactEmail.Trim().Length > 200)
        {
            return "ContactEmail must be 200 characters or fewer.";
        }

        if (addressLine is not null && addressLine.Trim().Length > 250)
        {
            return "AddressLine must be 250 characters or fewer.";
        }

        if (cityStateZip is not null && cityStateZip.Trim().Length > 150)
        {
            return "CityStateZip must be 150 characters or fewer.";
        }

        return null;
    }

    private static string NormalizeSlug(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().ToLowerInvariant();

    private static string NormalizeHost(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().ToLowerInvariant();

    private static bool IsValidHostName(string hostName)
    {
        if (hostName.Length < 3 || hostName.Length > 255)
        {
            return false;
        }

        if (hostName.Contains("://", StringComparison.Ordinal)
            || hostName.Contains('/', StringComparison.Ordinal)
            || hostName.Contains(':', StringComparison.Ordinal)
            || hostName.Any(char.IsWhiteSpace))
        {
            return false;
        }

        return Uri.CheckHostName(hostName) == UriHostNameType.Dns && hostName.Contains('.', StringComparison.Ordinal);
    }
}
