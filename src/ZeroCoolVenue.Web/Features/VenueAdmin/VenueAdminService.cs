using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.VenueAdmin;

public sealed partial class VenueAdminService : IVenueAdminService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantResolver _tenantResolver;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _timeProvider;

    public VenueAdminService(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        ITenantContext tenantContext,
        ITenantResolver tenantResolver,
        ICurrentUserService currentUserService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(roleManager);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _userManager = userManager;
        _roleManager = roleManager;
        _tenantContext = tenantContext;
        _tenantResolver = tenantResolver;
        _currentUserService = currentUserService;
        _timeProvider = timeProvider;
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();

    [GeneratedRegex("^[A-Za-z0-9 ,'\"\\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex FontFamilyRegex();

    public async Task<VenueAdminResult<VenueSettingsResponse>> GetSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueAdminResult.Fail<VenueSettingsResponse>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return VenueAdminResult.Fail<VenueSettingsResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        return VenueAdminResult.Ok(MapToSettingsResponse(tenant));
    }

    public async Task<VenueAdminResult<VenueSettingsResponse>> UpdateSettingsAsync(
        UpdateVenueSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueAdminResult.Fail<VenueSettingsResponse>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        var validationError = ValidateSettingsRequest(request);
        if (validationError is not null)
        {
            return VenueAdminResult.Fail<VenueSettingsResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        var tenantId = _tenantContext.TenantId.Value;
        var tenant = await _dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return VenueAdminResult.Fail<VenueSettingsResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        TenantThemeConfig? existingTheme = null;
        if (!string.IsNullOrWhiteSpace(tenant.ThemeJson) && tenant.ThemeJson.Trim() != "{}")
        {
            try
            {
                existingTheme = JsonSerializer.Deserialize<TenantThemeConfig>(tenant.ThemeJson, JsonOptions);
            }
            catch (JsonException)
            {
                existingTheme = null;
            }
        }

        var themeConfig = existingTheme is not null
            ? existingTheme with
            {
                Tagline = request.Branding.Tagline.Trim(),
                PrimaryColor = request.Branding.PrimaryColor.Trim(),
                SecondaryColor = request.Branding.SecondaryColor.Trim(),
                AccentColor = request.Branding.AccentColor.Trim(),
                TextColor = request.Branding.TextColor.Trim(),
                HeadingFont = request.Branding.HeadingFont.Trim(),
                BodyFont = request.Branding.BodyFont.Trim(),
                LogoUrl = NormalizeOptionalUrl(request.Branding.LogoUrl),
                FaviconUrl = NormalizeOptionalUrl(request.Branding.FaviconUrl)
            }
            : new TenantThemeConfig(
                Tagline: request.Branding.Tagline.Trim(),
                PrimaryColor: request.Branding.PrimaryColor.Trim(),
                SecondaryColor: request.Branding.SecondaryColor.Trim(),
                AccentColor: request.Branding.AccentColor.Trim(),
                TextColor: request.Branding.TextColor.Trim(),
                HeadingFont: request.Branding.HeadingFont.Trim(),
                BodyFont: request.Branding.BodyFont.Trim(),
                LogoUrl: NormalizeOptionalUrl(request.Branding.LogoUrl),
                FaviconUrl: NormalizeOptionalUrl(request.Branding.FaviconUrl));

        var bookingRules = new TenantBookingRules(
            AllowedDaysOfWeek: request.BookingRules.AllowedDaysOfWeek.Distinct().Order().ToList(),
            StartHourLocal: request.BookingRules.StartHourLocal,
            EndHourLocal: request.BookingRules.EndHourLocal,
            SlotDurationMinutes: request.BookingRules.SlotDurationMinutes,
            MinLeadHours: request.BookingRules.MinLeadHours);

        var paymentRules = new TenantPaymentRules(
            DepositAmountCents: request.PaymentRules.DepositAmountCents,
            DepositNonRefundable: request.PaymentRules.DepositNonRefundable,
            BalanceDueDaysBeforeEvent: request.PaymentRules.BalanceDueDaysBeforeEvent);

        tenant.Name = request.Name.Trim();
        tenant.TimeZoneId = request.TimeZoneId.Trim();
        tenant.ContactPhone = request.ContactPhone?.Trim() ?? string.Empty;
        tenant.ContactEmail = request.ContactEmail?.Trim() ?? string.Empty;
        tenant.AddressLine = request.AddressLine?.Trim() ?? string.Empty;
        tenant.CityStateZip = request.CityStateZip?.Trim() ?? string.Empty;
        tenant.ThemeJson = JsonSerializer.Serialize(themeConfig);
        tenant.BookingRulesJson = JsonSerializer.Serialize(bookingRules);
        tenant.PaymentRulesJson = JsonSerializer.Serialize(paymentRules);

        await _dbContext.SaveChangesAsync(cancellationToken);

        foreach (var domain in tenant.Domains)
        {
            _tenantResolver.EvictHost(domain.HostName);
        }

        _tenantResolver.EvictSlug(tenant.Slug);

        return VenueAdminResult.Ok(MapToSettingsResponse(tenant));
    }

    public async Task<VenueAdminResult<VenueTeamResponse>> GetTeamAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueAdminResult.Fail<VenueTeamResponse>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return VenueAdminResult.Fail<VenueTeamResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var venueAdminRoleId = await GetVenueAdminRoleIdAsync(cancellationToken);
        var members = new List<VenueTeamMemberResponse>();

        if (venueAdminRoleId.HasValue)
        {
            members = await (
                from user in _dbContext.Users.AsNoTracking()
                join userRole in _dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
                where userRole.RoleId == venueAdminRoleId.Value && user.TenantId == tenantId
                orderby user.FullName, user.Email
                select new VenueTeamMemberResponse(
                    user.Id,
                    user.FullName,
                    user.Email ?? string.Empty,
                    user.IsActive,
                    user.CreatedAtUtc)).ToListAsync(cancellationToken);
        }

        var usedSeats = members.Count(m => m.IsActive);

        return VenueAdminResult.Ok(new VenueTeamResponse(
            TenantId: tenant.Id,
            MaxAdminSeats: tenant.MaxAdminSeats,
            UsedAdminSeats: usedSeats,
            Members: members));
    }

    public async Task<VenueAdminResult<VenueTeamMemberResponse>> AddTeamMemberAsync(
        AddVenueAdminRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        var fullName = request.FullName?.Trim() ?? string.Empty;
        var email = request.Email?.Trim() ?? string.Empty;
        var password = request.Password ?? string.Empty;

        if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 150)
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status400BadRequest, "Full name is required and must be 150 characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@', StringComparison.Ordinal))
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status400BadRequest, "A valid email address is required.");
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status400BadRequest, "Password is required.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var usedSeats = await CountActiveVenueAdminsAsync(tenantId, cancellationToken);
        if (usedSeats >= tenant.MaxAdminSeats)
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(
                StatusCodes.Status409Conflict,
                $"Admin seat quota ({usedSeats}/{tenant.MaxAdminSeats}) has been reached.");
        }

        var existingUser = await _userManager.FindByEmailAsync(email);
        if (existingUser is not null)
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(
                StatusCodes.Status409Conflict,
                $"Email '{email}' is already registered.");
        }

        await IdentitySeeder.SeedRolesAsync(_roleManager, cancellationToken);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FullName = fullName,
            TenantId = tenantId,
            IsActive = true,
            CreatedAtUtc = _timeProvider.GetUtcNow()
        };

        var createResult = await _userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
        {
            var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status400BadRequest, errors);
        }

        var roleResult = await _userManager.AddToRoleAsync(user, AppRoles.VenueAdmin);
        if (!roleResult.Succeeded)
        {
            await _userManager.DeleteAsync(user);
            var errors = string.Join("; ", roleResult.Errors.Select(e => e.Description));
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status400BadRequest, errors);
        }

        return VenueAdminResult.Ok(
            new VenueTeamMemberResponse(user.Id, user.FullName, user.Email ?? string.Empty, user.IsActive, user.CreatedAtUtc),
            StatusCodes.Status201Created);
    }

    public async Task<VenueAdminResult<VenueTeamMemberResponse>> SetTeamMemberStatusAsync(
        Guid userId,
        SetVenueAdminStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var user = await _userManager.Users
            .FirstOrDefaultAsync(u => u.Id == userId && u.TenantId == tenantId, cancellationToken);

        if (user is null || !await _userManager.IsInRoleAsync(user, AppRoles.VenueAdmin))
        {
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status404NotFound, "VenueAdmin team member not found.");
        }

        if (!request.IsActive)
        {
            if (_currentUserService.UserId.HasValue && _currentUserService.UserId.Value == user.Id)
            {
                return VenueAdminResult.Fail<VenueTeamMemberResponse>(
                    StatusCodes.Status400BadRequest,
                    "You cannot deactivate your own VenueAdmin account.");
            }

            if (user.IsActive)
            {
                var activeCount = await CountActiveVenueAdminsAsync(tenantId, cancellationToken);
                if (activeCount <= 1)
                {
                    return VenueAdminResult.Fail<VenueTeamMemberResponse>(
                        StatusCodes.Status400BadRequest,
                        "Cannot deactivate the last active VenueAdmin for this venue.");
                }
            }
        }
        else if (!user.IsActive)
        {
            var activeCount = await CountActiveVenueAdminsAsync(tenantId, cancellationToken);
            if (activeCount >= tenant.MaxAdminSeats)
            {
                return VenueAdminResult.Fail<VenueTeamMemberResponse>(
                    StatusCodes.Status409Conflict,
                    $"Admin seat quota ({activeCount}/{tenant.MaxAdminSeats}) has been reached.");
            }
        }

        user.IsActive = request.IsActive;
        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            var errors = string.Join("; ", updateResult.Errors.Select(e => e.Description));
            return VenueAdminResult.Fail<VenueTeamMemberResponse>(StatusCodes.Status400BadRequest, errors);
        }

        return VenueAdminResult.Ok(new VenueTeamMemberResponse(
            user.Id,
            user.FullName,
            user.Email ?? string.Empty,
            user.IsActive,
            user.CreatedAtUtc));
    }

    private Task<Guid?> GetVenueAdminRoleIdAsync(CancellationToken cancellationToken) =>
        _dbContext.Roles
            .AsNoTracking()
            .Where(r => r.Name == AppRoles.VenueAdmin)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<int> CountActiveVenueAdminsAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var roleId = await GetVenueAdminRoleIdAsync(cancellationToken);
        if (!roleId.HasValue)
        {
            return 0;
        }

        return await (
            from user in _dbContext.Users.AsNoTracking()
            join userRole in _dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
            where userRole.RoleId == roleId.Value
                && user.TenantId == tenantId
                && user.IsActive
            select user.Id).CountAsync(cancellationToken);
    }

    private static VenueSettingsResponse MapToSettingsResponse(Tenant tenant)
    {
        var theme = JsonSerializer.Deserialize<TenantThemeConfig>(tenant.ThemeJson, JsonOptions)
            ?? new TenantThemeConfig(
                Tagline: string.Empty,
                PrimaryColor: "#1B365D",
                SecondaryColor: "#F8F5F0",
                AccentColor: "#C5A059",
                TextColor: "#222222",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif");

        var booking = JsonSerializer.Deserialize<TenantBookingRules>(tenant.BookingRulesJson, JsonOptions)
            ?? new TenantBookingRules([1, 2, 3, 4, 5, 6], 11, 19, 60, 48);

        var payment = JsonSerializer.Deserialize<TenantPaymentRules>(tenant.PaymentRulesJson, JsonOptions)
            ?? new TenantPaymentRules(50000, true, 30);

        return new VenueSettingsResponse(
            TenantId: tenant.Id,
            Name: tenant.Name,
            Slug: tenant.Slug,
            TimeZoneId: tenant.TimeZoneId,
            MaxAdminSeats: tenant.MaxAdminSeats,
            ContactPhone: tenant.ContactPhone,
            ContactEmail: tenant.ContactEmail,
            AddressLine: tenant.AddressLine,
            CityStateZip: tenant.CityStateZip,
            Branding: new VenueBrandingDto(
                theme.Tagline,
                theme.PrimaryColor,
                theme.SecondaryColor,
                theme.AccentColor,
                theme.TextColor,
                theme.HeadingFont,
                theme.BodyFont,
                theme.LogoUrl,
                theme.FaviconUrl),
            BookingRules: new VenueBookingRulesDto(
                booking.AllowedDaysOfWeek,
                booking.StartHourLocal,
                booking.EndHourLocal,
                booking.SlotDurationMinutes,
                booking.MinLeadHours),
            PaymentRules: new VenuePaymentRulesDto(
                payment.DepositAmountCents,
                payment.DepositNonRefundable,
                payment.BalanceDueDaysBeforeEvent));
    }

    private static string? ValidateSettingsRequest(UpdateVenueSettingsRequest request)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            return "Venue name is required and must be 200 characters or fewer.";
        }

        var timeZoneId = request.TimeZoneId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(timeZoneId) || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _))
        {
            return "TimeZoneId is invalid.";
        }

        if (request.ContactPhone is not null && request.ContactPhone.Trim().Length > 40)
        {
            return "ContactPhone must be 40 characters or fewer.";
        }

        if (request.ContactEmail is not null && request.ContactEmail.Trim().Length > 200)
        {
            return "ContactEmail must be 200 characters or fewer.";
        }

        if (request.AddressLine is not null && request.AddressLine.Trim().Length > 250)
        {
            return "AddressLine must be 250 characters or fewer.";
        }

        if (request.CityStateZip is not null && request.CityStateZip.Trim().Length > 150)
        {
            return "CityStateZip must be 150 characters or fewer.";
        }

        if (request.Branding is null)
        {
            return "Branding settings are required.";
        }

        if (request.Branding.Tagline is null || request.Branding.Tagline.Trim().Length > 200)
        {
            return "Tagline must be 200 characters or fewer.";
        }

        if (!IsValidHexColor(request.Branding.PrimaryColor)
            || !IsValidHexColor(request.Branding.SecondaryColor)
            || !IsValidHexColor(request.Branding.AccentColor)
            || !IsValidHexColor(request.Branding.TextColor))
        {
            return "Brand colors must be valid 6-digit hex values (e.g., #1B365D).";
        }

        if (string.IsNullOrWhiteSpace(request.Branding.HeadingFont)
            || request.Branding.HeadingFont.Trim().Length > 120
            || !FontFamilyRegex().IsMatch(request.Branding.HeadingFont.Trim()))
        {
            return "HeadingFont is required, must be 120 characters or fewer, and contain only valid font-family characters.";
        }

        if (string.IsNullOrWhiteSpace(request.Branding.BodyFont)
            || request.Branding.BodyFont.Trim().Length > 120
            || !FontFamilyRegex().IsMatch(request.Branding.BodyFont.Trim()))
        {
            return "BodyFont is required, must be 120 characters or fewer, and contain only valid font-family characters.";
        }

        if (!IsSafeAssetUrl(request.Branding.LogoUrl) || !IsSafeAssetUrl(request.Branding.FaviconUrl))
        {
            return "LogoUrl and FaviconUrl must be relative paths starting with '/' or HTTPS URLs.";
        }

        if (request.BookingRules is null)
        {
            return "Booking rules are required.";
        }

        if (request.BookingRules.AllowedDaysOfWeek is null
            || request.BookingRules.AllowedDaysOfWeek.Count == 0
            || request.BookingRules.AllowedDaysOfWeek.Any(d => d < 0 || d > 6))
        {
            return "AllowedDaysOfWeek must include at least one day between 0 (Sunday) and 6 (Saturday).";
        }

        if (request.BookingRules.StartHourLocal < 0 || request.BookingRules.StartHourLocal > 23
            || request.BookingRules.EndHourLocal < 1 || request.BookingRules.EndHourLocal > 24
            || request.BookingRules.StartHourLocal >= request.BookingRules.EndHourLocal)
        {
            return "StartHourLocal must be earlier than EndHourLocal within 0..24.";
        }

        if (request.BookingRules.SlotDurationMinutes < 15 || request.BookingRules.SlotDurationMinutes > 240)
        {
            return "SlotDurationMinutes must be between 15 and 240.";
        }

        if (request.BookingRules.MinLeadHours < 0 || request.BookingRules.MinLeadHours > 720)
        {
            return "MinLeadHours must be between 0 and 720.";
        }

        if (request.PaymentRules is null)
        {
            return "Payment rules are required.";
        }

        if (request.PaymentRules.DepositAmountCents < 0)
        {
            return "DepositAmountCents cannot be negative.";
        }

        if (request.PaymentRules.BalanceDueDaysBeforeEvent < 0 || request.PaymentRules.BalanceDueDaysBeforeEvent > 365)
        {
            return "BalanceDueDaysBeforeEvent must be between 0 and 365.";
        }

        return null;
    }

    private static bool IsValidHexColor(string? value) =>
        !string.IsNullOrWhiteSpace(value) && HexColorRegex().IsMatch(value.Trim());

    private static string? NormalizeOptionalUrl(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsSafeAssetUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        if (trimmed.StartsWith('/')
            && !trimmed.StartsWith("//", StringComparison.Ordinal)
            && !trimmed.StartsWith("/\\", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}
