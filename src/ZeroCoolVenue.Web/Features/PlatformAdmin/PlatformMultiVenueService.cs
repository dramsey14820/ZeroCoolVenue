using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.PlatformAdmin;

public sealed partial class PlatformMultiVenueService : IPlatformMultiVenueService
{
    private const int MinAdminSeats = 1;
    private const int MaxAllowedAdminSeats = 50;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IVenueMembershipService _membershipService;
    private readonly ISaasBillingService _saasBillingService;
    private readonly ITenantResolver _tenantResolver;
    private readonly TenancyOptions _tenancyOptions;
    private readonly TimeProvider _timeProvider;

    public PlatformMultiVenueService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        UserManager<ApplicationUser> userManager,
        IVenueMembershipService membershipService,
        ISaasBillingService saasBillingService,
        ITenantResolver tenantResolver,
        IOptions<TenancyOptions> tenancyOptions,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(saasBillingService);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(tenancyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _userManager = userManager;
        _membershipService = membershipService;
        _saasBillingService = saasBillingService;
        _tenantResolver = tenantResolver;
        _tenancyOptions = tenancyOptions.Value;
        _timeProvider = timeProvider;
    }

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();

    public async Task<PlatformResult<IReadOnlyList<PlatformOwnerSummaryDto>>> GetOwnerAccountsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var venueAdminRoleId = await dbContext.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueAdmin)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (!venueAdminRoleId.HasValue)
        {
            return PlatformResult.Ok<IReadOnlyList<PlatformOwnerSummaryDto>>([]);
        }

        var admins = await (
            from user in dbContext.Users.AsNoTracking()
            join userRole in dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
            where userRole.RoleId == venueAdminRoleId.Value && user.IsActive
            select new { user.Id, user.FullName, user.Email, user.TenantId }).ToListAsync(cancellationToken);

        var membershipCounts = await dbContext.UserVenueMemberships
            .AsNoTracking()
            .Where(m => m.IsActive)
            .GroupBy(m => m.UserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, cancellationToken);

        var usersWithAnyMembership = (await dbContext.UserVenueMemberships
            .AsNoTracking()
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken)).ToHashSet();

        var owners = admins
            .Select(a =>
            {
                var count = usersWithAnyMembership.Contains(a.Id)
                    ? membershipCounts.GetValueOrDefault(a.Id)
                    : (a.TenantId.HasValue ? 1 : 0);
                return new PlatformOwnerSummaryDto(a.Id, a.FullName, a.Email ?? string.Empty, count);
            })
            .OrderBy(o => o.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.Email, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return PlatformResult.Ok<IReadOnlyList<PlatformOwnerSummaryDto>>(owners);
    }

    public async Task<PlatformResult<TenantDetailResponse>> AddVenueForExistingOwnerAsync(
        AddVenueForOwnerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var ownerEmail = request.OwnerEmail?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(ownerEmail) || !ownerEmail.Contains('@', StringComparison.Ordinal))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "A valid existing owner email is required.");
        }

        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Venue name is required and must be 200 characters or fewer.");
        }

        var slug = (request.Slug ?? string.Empty).Trim().ToLowerInvariant();
        if (slug.Length < 2 || slug.Length > 100 || !SlugRegex().IsMatch(slug))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Slug must be 2–100 lowercase alphanumeric characters or hyphens.");
        }

        var baseDomain = string.IsNullOrWhiteSpace(_tenancyOptions.PlatformBaseDomain)
            ? "zerocoolvenue.com"
            : _tenancyOptions.PlatformBaseDomain.Trim().ToLowerInvariant();

        var primaryHost = string.IsNullOrWhiteSpace(request.PrimaryHostName)
            ? $"{slug}.{baseDomain}"
            : request.PrimaryHostName.Trim().ToLowerInvariant();

        if (!IsValidHostName(primaryHost))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Primary hostname must be a valid DNS hostname.");
        }

        var timeZoneId = string.IsNullOrWhiteSpace(request.TimeZoneId) ? "America/Chicago" : request.TimeZoneId.Trim();
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "TimeZoneId is invalid.");
        }

        if (request.MaxAdminSeats < MinAdminSeats || request.MaxAdminSeats > MaxAllowedAdminSeats)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, $"MaxAdminSeats must be between {MinAdminSeats} and {MaxAllowedAdminSeats}.");
        }

        var ownerUser = await _userManager.FindByEmailAsync(ownerEmail);
        if (ownerUser is null || !ownerUser.IsActive)
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status404NotFound, $"Active owner account '{ownerEmail}' was not found.");
        }

        var ownerRoles = await _userManager.GetRolesAsync(ownerUser);
        if (ownerRoles.Contains(AppRoles.Administrator, StringComparer.Ordinal))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status400BadRequest, "Platform Administrator accounts cannot be assigned as venue owners.");
        }

        if (ownerRoles.Contains(AppRoles.Vendor, StringComparer.Ordinal))
        {
            return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status409Conflict, "Vendor accounts cannot be linked as venue owners.");
        }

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

        Tenant tenant;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            if (await dbContext.Tenants.AsNoTracking().AnyAsync(t => t.Slug == slug, cancellationToken))
            {
                return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status409Conflict, $"Tenant slug '{slug}' is already in use.");
            }

            if (await dbContext.TenantDomains.AsNoTracking().AnyAsync(d => d.HostName == primaryHost, cancellationToken))
            {
                return PlatformResult.Fail<TenantDetailResponse>(StatusCodes.Status409Conflict, $"Hostname '{primaryHost}' is already assigned to another tenant.");
            }

            // Fresh venue defaults: empty content, English-only localization, empty provider/Stripe config.
            tenant = new Tenant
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
                HomePageConfigJson = "{}",
                SiteNavigationJson = "{}",
                LocalizationConfigJson = "{}",
                VendorPolicyJson = "{}",
                CreatedAtUtc = nowUtc,
                Domains =
                [
                    new TenantDomain
                    {
                        Id = domainId,
                        TenantId = tenantId,
                        HostName = primaryHost,
                        IsPrimary = true,
                        SslVerified = primaryHost.EndsWith($".{baseDomain}", StringComparison.OrdinalIgnoreCase),
                        VerificationToken = RandomNumberGenerator.GetHexString(32, lowercase: true),
                        VerificationStatus = primaryHost.EndsWith($".{baseDomain}", StringComparison.OrdinalIgnoreCase)
                            ? DomainVerificationStatuses.Verified
                            : DomainVerificationStatuses.Pending
                    }
                ]
            };

            dbContext.Tenants.Add(tenant);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        // Link existing owner as primary Owner of the new location (auto-backfills their first venue if un-backfilled)
        var linkResult = await _membershipService.UpsertMembershipAsync(
            new UpsertVenueMembershipRequest(
                UserId: ownerUser.Id,
                TenantId: tenantId,
                Role: VenueMembershipRoles.Owner,
                IsPrimaryOwner: true,
                IsActive: true),
            cancellationToken);

        if (!linkResult.Succeeded)
        {
            return PlatformResult.Fail<TenantDetailResponse>(
                linkResult.StatusCode,
                linkResult.ErrorMessage ?? "Failed to link owner to new venue.");
        }

        // Start independent per-venue SaaS subscription via pricing configuration seam
        await _saasBillingService.StartVenueSubscriptionAsync(
            tenantId,
            ownerUser.Id,
            request.PlanCode,
            cancellationToken);

        _tenantResolver.EvictHost(primaryHost);
        _tenantResolver.EvictSlug(slug);

        var detail = new TenantDetailResponse(
            Id: tenant.Id,
            Name: tenant.Name,
            Slug: tenant.Slug,
            IsActive: tenant.IsActive,
            TimeZoneId: tenant.TimeZoneId,
            MaxAdminSeats: tenant.MaxAdminSeats,
            UsedAdminSeats: 1,
            ContactPhone: tenant.ContactPhone,
            ContactEmail: tenant.ContactEmail,
            AddressLine: tenant.AddressLine,
            CityStateZip: tenant.CityStateZip,
            CreatedAtUtc: tenant.CreatedAtUtc,
            Domains: tenant.Domains
                .Select(d => new TenantDomainResponse(d.Id, d.HostName, d.IsPrimary, d.SslVerified))
                .ToList());

        return PlatformResult.Ok(detail, StatusCodes.Status201Created);
    }

    public async Task<PlatformResult<IReadOnlyList<VenueMembershipDto>>> GetTenantMembershipsAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return PlatformResult.Fail<IReadOnlyList<VenueMembershipDto>>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var rows = await dbContext.UserVenueMemberships
            .AsNoTracking()
            .Include(m => m.User)
            .Where(m => m.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        var dtos = rows
            .OrderByDescending(m => m.IsPrimaryOwner)
            .ThenByDescending(m => m.IsActive)
            .ThenBy(m => m.User?.FullName, StringComparer.OrdinalIgnoreCase)
            .Select(m => new VenueMembershipDto(
                m.Id,
                m.UserId,
                m.User?.FullName ?? string.Empty,
                m.User?.Email ?? string.Empty,
                tenant.Id,
                tenant.Name,
                tenant.Slug,
                m.Role,
                m.IsPrimaryOwner,
                m.IsActive,
                m.CreatedAtUtc,
                m.UpdatedAtUtc))
            .ToList();

        return PlatformResult.Ok<IReadOnlyList<VenueMembershipDto>>(dtos);
    }

    public async Task<PlatformResult<VenueMembershipDto>> LinkExistingVenueToUserAsync(
        Guid tenantId,
        LinkVenueOwnerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var email = request.UserEmail?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@', StringComparison.Ordinal))
        {
            return PlatformResult.Fail<VenueMembershipDto>(StatusCodes.Status400BadRequest, "A valid user email is required.");
        }

        var user = await _userManager.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
        {
            return PlatformResult.Fail<VenueMembershipDto>(StatusCodes.Status404NotFound, $"Active user '{email}' was not found.");
        }

        var result = await _membershipService.UpsertMembershipAsync(
            new UpsertVenueMembershipRequest(
                UserId: user.Id,
                TenantId: tenantId,
                Role: request.Role,
                IsPrimaryOwner: request.IsPrimaryOwner,
                IsActive: true),
            cancellationToken);

        return result.Succeeded && result.Value is not null
            ? PlatformResult.Ok(result.Value, result.StatusCode)
            : PlatformResult.Fail<VenueMembershipDto>(result.StatusCode, result.ErrorMessage ?? "Failed to link user to venue.");
    }

    public async Task<PlatformResult> UnlinkVenueMemberAsync(
        Guid tenantId,
        Guid userId,
        bool allowRemoveLastVenue = false,
        CancellationToken cancellationToken = default)
    {
        var result = await _membershipService.DeactivateMembershipAsync(
            userId,
            tenantId,
            allowRemoveLastVenue,
            cancellationToken);

        return result.Succeeded
            ? PlatformResult.Ok(StatusCodes.Status204NoContent)
            : PlatformResult.Fail(result.StatusCode, result.ErrorMessage ?? "Failed to unlink member from venue.");
    }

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
