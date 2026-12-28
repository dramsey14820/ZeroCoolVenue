using System.Net.Mail;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed partial class VendorMarketplaceService : IVendorMarketplaceService
{
    private const int MaxPortfolioMediaPerVendor = 20;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".avif"
    };

    private static readonly HashSet<string> AllowedVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".webm"
    };

    private static readonly HashSet<string> AllowedPriceTiers = new(StringComparer.Ordinal)
    {
        "$", "$$", "$$$", "$$$$"
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly ICurrentUserService _currentUserService;
    private readonly ITenantContext _tenantContext;
    private readonly IMediaStorageProviderFactory _storageProviderFactory;
    private readonly MediaStorageOptions _mediaStorageOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VendorMarketplaceService> _logger;
    private readonly IVenueMembershipService? _venueMembershipService;

    public VendorMarketplaceService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        ICurrentUserService currentUserService,
        ITenantContext tenantContext,
        IMediaStorageProviderFactory storageProviderFactory,
        IOptions<MediaStorageOptions> mediaStorageOptions,
        TimeProvider timeProvider,
        ILogger<VendorMarketplaceService> logger,
        IVenueMembershipService? venueMembershipService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(signInManager);
        ArgumentNullException.ThrowIfNull(roleManager);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(storageProviderFactory);
        ArgumentNullException.ThrowIfNull(mediaStorageOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _userManager = userManager;
        _signInManager = signInManager;
        _roleManager = roleManager;
        _currentUserService = currentUserService;
        _tenantContext = tenantContext;
        _storageProviderFactory = storageProviderFactory;
        _mediaStorageOptions = mediaStorageOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
        _venueMembershipService = venueMembershipService;
    }

    public async Task<VendorResult<VendorMarketplaceProfileDto>> RegisterVendorAsync(
        VendorSelfRegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validationError = ValidateProfileFields(
            request.BusinessName,
            request.ContactName,
            request.PrimaryCategory,
            request.Phone,
            request.WebsiteUrl,
            request.Description,
            request.Bio,
            request.ServiceAreaCity,
            request.ServiceAreaState,
            request.ServiceAreaZip,
            request.ServiceRadiusMiles,
            request.YearsInBusiness,
            request.PriceTier);

        if (validationError is not null)
        {
            return VendorResult.Fail<VendorMarketplaceProfileDto>(StatusCodes.Status400BadRequest, validationError);
        }

        var email = request.Email?.Trim() ?? string.Empty;
        if (!IsValidEmail(email))
        {
            return VendorResult.Fail<VendorMarketplaceProfileDto>(
                StatusCodes.Status400BadRequest,
                "A valid email address is required.");
        }

        var password = request.Password ?? string.Empty;
        if (string.IsNullOrWhiteSpace(password))
        {
            return VendorResult.Fail<VendorMarketplaceProfileDto>(
                StatusCodes.Status400BadRequest,
                "Password is required.");
        }

        var existingUser = await _userManager.FindByEmailAsync(email);
        if (existingUser is not null)
        {
            return VendorResult.Fail<VendorMarketplaceProfileDto>(
                StatusCodes.Status409Conflict,
                "An account with this email already exists.");
        }

        var probeUser = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = request.ContactName.Trim()
        };

        foreach (var validator in _userManager.PasswordValidators)
        {
            var passwordResult = await validator.ValidateAsync(_userManager, probeUser, password);
            if (!passwordResult.Succeeded)
            {
                var errors = string.Join("; ", passwordResult.Errors.Select(e => e.Description));
                return VendorResult.Fail<VendorMarketplaceProfileDto>(StatusCodes.Status400BadRequest, errors);
            }
        }

        await IdentitySeeder.SeedRolesAsync(_roleManager, cancellationToken);

        var nowUtc = _timeProvider.GetUtcNow();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FullName = request.ContactName.Trim(),
            TenantId = null,
            IsActive = true,
            CreatedAtUtc = nowUtc
        };

        var createResult = await _userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
        {
            var isDuplicate = createResult.Errors.Any(e =>
                string.Equals(e.Code, "DuplicateEmail", StringComparison.Ordinal)
                || string.Equals(e.Code, "DuplicateUserName", StringComparison.Ordinal));
            var statusCode = isDuplicate ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
            return VendorResult.Fail<VendorMarketplaceProfileDto>(
                statusCode,
                string.Join("; ", createResult.Errors.Select(e => e.Description)));
        }

        var roleResult = await _userManager.AddToRoleAsync(user, AppRoles.Vendor);
        if (!roleResult.Succeeded)
        {
            await _userManager.DeleteAsync(user);
            return VendorResult.Fail<VendorMarketplaceProfileDto>(
                StatusCodes.Status500InternalServerError,
                string.Join("; ", roleResult.Errors.Select(e => e.Description)));
        }

        var account = new VendorAccount
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            BusinessName = request.BusinessName.Trim(),
            ContactName = request.ContactName.Trim(),
            Email = email,
            Phone = NormalizeOptional(request.Phone, 40),
            WebsiteUrl = NormalizeOptional(request.WebsiteUrl, 500),
            Description = NormalizeOptional(request.Description, 2000),
            Bio = NormalizeOptional(request.Bio, 4000),
            PrimaryCategory = NormalizeCategory(request.PrimaryCategory),
            ServiceAreaCity = NormalizeOptional(request.ServiceAreaCity, 120),
            ServiceAreaState = NormalizeOptional(request.ServiceAreaState, 60),
            ServiceAreaZip = NormalizeOptional(request.ServiceAreaZip, 20),
            ServiceRadiusMiles = request.ServiceRadiusMiles,
            YearsInBusiness = request.YearsInBusiness,
            PriceTier = NormalizeOptional(request.PriceTier, 32),
            IsListedInMarketplace = true,
            IsSelfRegistered = true,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        try
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            dbContext.VendorAccounts.Add(account);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await _userManager.DeleteAsync(user);
            throw;
        }

        await _signInManager.SignInAsync(user, isPersistent: false);

        LogVendorSelfRegistered(_logger, account.Id, user.Id, account.PrimaryCategory);

        return VendorResult.Ok(MapProfile(account, [], []), StatusCodes.Status201Created);
    }

    public async Task<VendorResult<VendorMarketplaceProfileDto>> GetMyProfileAsync(
        CancellationToken cancellationToken = default)
    {
        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<VendorMarketplaceProfileDto>(authError.Value.StatusCode, authError.Value.Message);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var account = await dbContext.VendorAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

        if (account is null)
        {
            return VendorResult.Fail<VendorMarketplaceProfileDto>(
                StatusCodes.Status404NotFound,
                "Vendor marketplace profile not found.");
        }

        var media = await LoadPortfolioMediaAsync(dbContext, account.Id, cancellationToken);
        var relationships = await LoadVendorRelationshipsAsync(dbContext, account.Id, cancellationToken);

        return VendorResult.Ok(MapProfile(account, media, relationships));
    }

    public async Task<VendorResult<VendorMarketplaceProfileDto>> UpdateMyProfileAsync(
        UpdateVendorMarketplaceProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<VendorMarketplaceProfileDto>(authError.Value.StatusCode, authError.Value.Message);
        }

        var validationError = ValidateProfileFields(
            request.BusinessName,
            request.ContactName,
            request.PrimaryCategory,
            request.Phone,
            request.WebsiteUrl,
            request.Description,
            request.Bio,
            request.ServiceAreaCity,
            request.ServiceAreaState,
            request.ServiceAreaZip,
            request.ServiceRadiusMiles,
            request.YearsInBusiness,
            request.PriceTier);

        if (validationError is not null)
        {
            return VendorResult.Fail<VendorMarketplaceProfileDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var account = await dbContext.VendorAccounts
            .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

        if (account is null)
        {
            return VendorResult.Fail<VendorMarketplaceProfileDto>(
                StatusCodes.Status404NotFound,
                "Vendor marketplace profile not found.");
        }

        account.BusinessName = request.BusinessName.Trim();
        account.ContactName = request.ContactName.Trim();
        account.PrimaryCategory = NormalizeCategory(request.PrimaryCategory);
        account.Phone = NormalizeOptional(request.Phone, 40);
        account.WebsiteUrl = NormalizeOptional(request.WebsiteUrl, 500);
        account.Description = NormalizeOptional(request.Description, 2000);
        account.Bio = NormalizeOptional(request.Bio, 4000);
        account.ServiceAreaCity = NormalizeOptional(request.ServiceAreaCity, 120);
        account.ServiceAreaState = NormalizeOptional(request.ServiceAreaState, 60);
        account.ServiceAreaZip = NormalizeOptional(request.ServiceAreaZip, 20);
        account.ServiceRadiusMiles = request.ServiceRadiusMiles;
        account.YearsInBusiness = request.YearsInBusiness;
        account.PriceTier = NormalizeOptional(request.PriceTier, 32);
        account.IsListedInMarketplace = request.IsListedInMarketplace;
        account.UpdatedAtUtc = _timeProvider.GetUtcNow();

        await dbContext.SaveChangesAsync(cancellationToken);

        var media = await LoadPortfolioMediaAsync(dbContext, account.Id, cancellationToken);
        var relationships = await LoadVendorRelationshipsAsync(dbContext, account.Id, cancellationToken);

        return VendorResult.Ok(MapProfile(account, media, relationships));
    }

    public async Task<VendorResult<VendorPortfolioMediaDto>> UploadPortfolioMediaAsync(
        UploadVendorPortfolioMediaInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<VendorPortfolioMediaDto>(authError.Value.StatusCode, authError.Value.Message);
        }

        if (string.IsNullOrWhiteSpace(input.FileName) || input.Content is null || input.Length <= 0)
        {
            return VendorResult.Fail<VendorPortfolioMediaDto>(
                StatusCodes.Status400BadRequest,
                "A non-empty media file is required.");
        }

        var ext = Path.GetExtension(input.FileName).ToLowerInvariant();
        var isImage = AllowedImageExtensions.Contains(ext);
        var isVideo = AllowedVideoExtensions.Contains(ext);

        if (!isImage && !isVideo)
        {
            return VendorResult.Fail<VendorPortfolioMediaDto>(
                StatusCodes.Status400BadRequest,
                "Unsupported file type. Allowed formats: JPG, PNG, WebP, AVIF, MP4, and WebM.");
        }

        var maxBytes = isVideo ? _mediaStorageOptions.MaxVideoBytes : _mediaStorageOptions.MaxImageBytes;
        if (input.Length > maxBytes)
        {
            return VendorResult.Fail<VendorPortfolioMediaDto>(
                StatusCodes.Status400BadRequest,
                $"File exceeds the maximum allowed size of {maxBytes / (1024 * 1024)} MB.");
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long totalRead = 0;
        while (true)
        {
            var read = await input.Content.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                return VendorResult.Fail<VendorPortfolioMediaDto>(
                    StatusCodes.Status400BadRequest,
                    $"File exceeds the maximum allowed size of {maxBytes / (1024 * 1024)} MB.");
            }

            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
        {
            return VendorResult.Fail<VendorPortfolioMediaDto>(
                StatusCodes.Status400BadRequest,
                "Invalid file size.");
        }

        var rawBytes = buffer.ToArray();
        if (!MatchesExpectedMagicBytes(ext, rawBytes))
        {
            return VendorResult.Fail<VendorPortfolioMediaDto>(
                StatusCodes.Status400BadRequest,
                "Uploaded file contents do not match the declared media format.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var account = await dbContext.VendorAccounts
            .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

        if (account is null)
        {
            return VendorResult.Fail<VendorPortfolioMediaDto>(
                StatusCodes.Status404NotFound,
                "Vendor marketplace profile not found.");
        }

        var existingMedia = await dbContext.VendorPortfolioMedia
            .Where(m => m.VendorAccountId == account.Id)
            .ToListAsync(cancellationToken);

        if (existingMedia.Count >= MaxPortfolioMediaPerVendor)
        {
            return VendorResult.Fail<VendorPortfolioMediaDto>(
                StatusCodes.Status400BadRequest,
                $"Portfolio limit reached ({MaxPortfolioMediaPerVendor} items). Please remove an item before uploading another.");
        }

        var storageKey = MediaStorageKeyBuilder.BuildVendorKey(account.Id, "portfolio", input.FileName);
        var safeContentType = ResolveCanonicalContentType(ext);
        var provider = _storageProviderFactory.CreateProvider(tenantConfig: null);

        buffer.Position = 0;
        var uploadResult = await provider.UploadAsync(
            new MediaStorageUploadRequest(
                TenantSlug: "platform",
                Folder: "portfolio",
                FileName: input.FileName,
                ContentType: safeContentType,
                Content: buffer,
                ExplicitStorageKey: storageKey),
            cancellationToken);

        var makeCover = input.IsCover || (isImage && existingMedia.All(m => !m.IsCover));
        if (makeCover)
        {
            foreach (var item in existingMedia.Where(m => m.IsCover))
            {
                item.IsCover = false;
            }
        }

        var title = string.IsNullOrWhiteSpace(input.Title)
            ? Path.GetFileNameWithoutExtension(input.FileName)
            : input.Title.Trim();
        if (title.Length > 150)
        {
            title = title[..150];
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var nextSortOrder = existingMedia.Count == 0 ? 1 : existingMedia.Max(m => m.SortOrder) + 1;
        var mediaEntity = new VendorPortfolioMedia
        {
            Id = Guid.NewGuid(),
            VendorAccountId = account.Id,
            Title = title,
            Caption = NormalizeOptional(input.Caption, 500),
            MediaKind = isVideo ? "Video" : "Image",
            StorageProvider = uploadResult.ProviderName,
            StorageKey = uploadResult.StorageKey,
            PublicUrl = uploadResult.PublicUrl,
            ContentType = safeContentType,
            FileSizeBytes = rawBytes.Length,
            SortOrder = nextSortOrder,
            IsCover = makeCover,
            CreatedAtUtc = nowUtc
        };

        dbContext.VendorPortfolioMedia.Add(mediaEntity);
        account.UpdatedAtUtc = nowUtc;
        await dbContext.SaveChangesAsync(cancellationToken);

        return VendorResult.Ok(MapMedia(mediaEntity), StatusCodes.Status201Created);
    }

    public async Task<VendorResult> DeletePortfolioMediaAsync(
        Guid mediaId,
        CancellationToken cancellationToken = default)
    {
        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail(authError.Value.StatusCode, authError.Value.Message);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var account = await dbContext.VendorAccounts
            .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

        if (account is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Vendor marketplace profile not found.");
        }

        var media = await dbContext.VendorPortfolioMedia
            .FirstOrDefaultAsync(m => m.Id == mediaId && m.VendorAccountId == account.Id, cancellationToken);

        if (media is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Portfolio media item not found.");
        }

        var storageKey = media.StorageKey;
        dbContext.VendorPortfolioMedia.Remove(media);
        account.UpdatedAtUtc = _timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            var provider = _storageProviderFactory.CreateProvider(tenantConfig: null);
            await provider.DeleteAsync(storageKey, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPortfolioBlobDeleteFailed(_logger, account.Id, storageKey, ex);
        }

        return VendorResult.Ok(StatusCodes.Status204NoContent);
    }

    public async Task<VendorResult<IReadOnlyList<MarketplaceVendorDirectoryItemDto>>> BrowseMarketplaceVendorsAsync(
        string? category = null,
        string? search = null,
        string? city = null,
        string? state = null,
        CancellationToken cancellationToken = default)
    {
        var authError = await ValidateDirectoryBrowserCallerAsync(cancellationToken);
        if (authError is not null)
        {
            return VendorResult.Fail<IReadOnlyList<MarketplaceVendorDirectoryItemDto>>(
                authError.Value.StatusCode,
                authError.Value.Message);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var listedAccounts = await dbContext.VendorAccounts
            .AsNoTracking()
            .Where(a => a.IsListedInMarketplace)
            .ToListAsync(cancellationToken);

        var filtered = listedAccounts.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(category))
        {
            var trimmedCategory = category.Trim();
            filtered = filtered.Where(a =>
                string.Equals(a.PrimaryCategory, trimmedCategory, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(city))
        {
            var trimmedCity = city.Trim();
            filtered = filtered.Where(a =>
                !string.IsNullOrWhiteSpace(a.ServiceAreaCity)
                && a.ServiceAreaCity.Contains(trimmedCity, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(state))
        {
            var trimmedState = state.Trim();
            filtered = filtered.Where(a =>
                !string.IsNullOrWhiteSpace(a.ServiceAreaState)
                && a.ServiceAreaState.Contains(trimmedState, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            filtered = filtered.Where(a =>
                a.BusinessName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.ContactName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(a.Description) && a.Description.Contains(term, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(a.Bio) && a.Bio.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        var matchedAccounts = filtered
            .OrderBy(a => a.BusinessName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var accountIds = matchedAccounts.Select(a => a.Id).ToList();
        var mediaByAccount = accountIds.Count == 0
            ? new Dictionary<Guid, List<VendorPortfolioMediaDto>>()
            : (await dbContext.VendorPortfolioMedia
                .AsNoTracking()
                .Where(m => accountIds.Contains(m.VendorAccountId))
                .ToListAsync(cancellationToken))
                .GroupBy(m => m.VendorAccountId)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(m => m.SortOrder).ThenBy(m => m.CreatedAtUtc).Select(MapMedia).ToList());

        var relationshipByAccount = new Dictionary<Guid, string>();
        if (_tenantContext.IsResolved && _tenantContext.TenantId.HasValue && accountIds.Count > 0)
        {
            var venueLinks = await dbContext.VenueVendors
                .AsNoTracking()
                .Where(v => accountIds.Contains(v.VendorAccountId))
                .Select(v => new { v.VendorAccountId, v.ApprovalStatus })
                .ToListAsync(cancellationToken);

            foreach (var link in venueLinks)
            {
                relationshipByAccount[link.VendorAccountId] = link.ApprovalStatus;
            }
        }

        var result = matchedAccounts.Select(a =>
        {
            var items = mediaByAccount.GetValueOrDefault(a.Id) ?? [];
            var cover = items.FirstOrDefault(m => m.IsCover && m.MediaKind == "Image")?.PublicUrl
                ?? items.FirstOrDefault(m => m.MediaKind == "Image")?.PublicUrl
                ?? a.LogoUrl;

            return new MarketplaceVendorDirectoryItemDto(
                VendorAccountId: a.Id,
                BusinessName: a.BusinessName,
                ContactName: a.ContactName,
                PrimaryCategory: a.PrimaryCategory,
                Description: a.Description,
                ServiceAreaCity: a.ServiceAreaCity,
                ServiceAreaState: a.ServiceAreaState,
                ServiceRadiusMiles: a.ServiceRadiusMiles,
                YearsInBusiness: a.YearsInBusiness,
                PriceTier: a.PriceTier,
                CoverImageUrl: cover,
                PortfolioCount: items.Count,
                CurrentVenueRelationshipStatus: relationshipByAccount.GetValueOrDefault(a.Id),
                PortfolioMedia: items);
        }).ToList();

        return VendorResult.Ok<IReadOnlyList<MarketplaceVendorDirectoryItemDto>>(result);
    }

    public async Task<VendorResult<MarketplaceVendorDirectoryItemDto>> GetMarketplaceVendorByIdAsync(
        Guid vendorAccountId,
        CancellationToken cancellationToken = default)
    {
        var authError = await ValidateDirectoryBrowserCallerAsync(cancellationToken);
        if (authError is not null)
        {
            return VendorResult.Fail<MarketplaceVendorDirectoryItemDto>(
                authError.Value.StatusCode,
                authError.Value.Message);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var account = await dbContext.VendorAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == vendorAccountId && a.IsListedInMarketplace, cancellationToken);

        if (account is null)
        {
            return VendorResult.Fail<MarketplaceVendorDirectoryItemDto>(
                StatusCodes.Status404NotFound,
                "Marketplace vendor not found.");
        }

        var items = await LoadPortfolioMediaAsync(dbContext, account.Id, cancellationToken);
        string? relationshipStatus = null;
        if (_tenantContext.IsResolved && _tenantContext.TenantId.HasValue)
        {
            relationshipStatus = await dbContext.VenueVendors
                .AsNoTracking()
                .Where(v => v.VendorAccountId == account.Id)
                .Select(v => v.ApprovalStatus)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var cover = items.FirstOrDefault(m => m.IsCover && m.MediaKind == "Image")?.PublicUrl
            ?? items.FirstOrDefault(m => m.MediaKind == "Image")?.PublicUrl
            ?? account.LogoUrl;

        return VendorResult.Ok(new MarketplaceVendorDirectoryItemDto(
            VendorAccountId: account.Id,
            BusinessName: account.BusinessName,
            ContactName: account.ContactName,
            PrimaryCategory: account.PrimaryCategory,
            Description: account.Description,
            ServiceAreaCity: account.ServiceAreaCity,
            ServiceAreaState: account.ServiceAreaState,
            ServiceRadiusMiles: account.ServiceRadiusMiles,
            YearsInBusiness: account.YearsInBusiness,
            PriceTier: account.PriceTier,
            CoverImageUrl: cover,
            PortfolioCount: items.Count,
            CurrentVenueRelationshipStatus: relationshipStatus,
            PortfolioMedia: items));
    }

    public async Task<VendorResult<IReadOnlyList<MarketplaceVenueOptionDto>>> BrowseActiveVenuesAsync(
        string? search = null,
        string? city = null,
        string? state = null,
        CancellationToken cancellationToken = default)
    {
        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<IReadOnlyList<MarketplaceVenueOptionDto>>(
                authError.Value.StatusCode,
                authError.Value.Message);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var account = await dbContext.VendorAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.UserId == userId, cancellationToken);

        if (account is null)
        {
            return VendorResult.Fail<IReadOnlyList<MarketplaceVenueOptionDto>>(
                StatusCodes.Status404NotFound,
                "Vendor account not found.");
        }

        var activeTenants = await dbContext.Tenants
            .AsNoTracking()
            .Where(t => t.IsActive)
            .OrderBy(t => t.Name)
            .Select(t => new
            {
                t.Id,
                t.Name,
                t.Slug,
                t.CityStateZip,
                t.TimeZoneId,
                t.ThemeJson
            })
            .ToListAsync(cancellationToken);

        var existingLinks = await dbContext.VenueVendors
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(v => v.VendorAccountId == account.Id)
            .Select(v => new { v.TenantId, v.ApprovalStatus })
            .ToListAsync(cancellationToken);

        var statusByTenant = existingLinks.ToDictionary(x => x.TenantId, x => x.ApprovalStatus);

        var filtered = activeTenants.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            filtered = filtered.Where(t =>
                t.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Slug.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.CityStateZip.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(city))
        {
            var trimmedCity = city.Trim();
            filtered = filtered.Where(t => t.CityStateZip.Contains(trimmedCity, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(state))
        {
            var trimmedState = state.Trim();
            filtered = filtered.Where(t => t.CityStateZip.Contains(trimmedState, StringComparison.OrdinalIgnoreCase));
        }

        var venues = filtered.Select(t => new MarketplaceVenueOptionDto(
            TenantId: t.Id,
            VenueName: t.Name,
            Slug: t.Slug,
            CityStateZip: t.CityStateZip,
            TimeZoneId: t.TimeZoneId,
            Tagline: ExtractTagline(t.ThemeJson),
            CurrentVendorRelationshipStatus: statusByTenant.GetValueOrDefault(t.Id)))
            .ToList();

        return VendorResult.Ok<IReadOnlyList<MarketplaceVenueOptionDto>>(venues);
    }

    private (int StatusCode, string Message)? ValidateVendorCaller(out Guid userId)
    {
        userId = Guid.Empty;

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return (StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (!_currentUserService.IsInRole(AppRoles.Vendor) || _currentUserService.TenantId.HasValue)
        {
            return (StatusCodes.Status403Forbidden, "A platform vendor account is required.");
        }

        userId = _currentUserService.UserId.Value;
        return null;
    }

    private async Task<(int StatusCode, string Message)?> ValidateDirectoryBrowserCallerAsync(
        CancellationToken cancellationToken)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return (StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (_currentUserService.IsAdministrator)
        {
            return null;
        }

        if (!_currentUserService.IsInRole(AppRoles.VenueAdmin))
        {
            return (StatusCodes.Status403Forbidden, "Only venue administrators and platform administrators can browse the vendor marketplace.");
        }

        if (_tenantContext.IsResolved && _tenantContext.TenantId.HasValue)
        {
            var hasAccess = _venueMembershipService is not null
                ? await _venueMembershipService.HasAccessAsync(
                    _currentUserService.UserId.Value,
                    _tenantContext.TenantId.Value,
                    VenueMembershipRoles.ReadOnly,
                    cancellationToken)
                : _currentUserService.TenantId == _tenantContext.TenantId.Value;

            if (!hasAccess)
            {
                return (StatusCodes.Status403Forbidden, "You do not have administrator access to this venue.");
            }
        }

        return null;
    }

    private static async Task<List<VendorPortfolioMediaDto>> LoadPortfolioMediaAsync(
        AppDbContext dbContext,
        Guid vendorAccountId,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.VendorPortfolioMedia
            .AsNoTracking()
            .Where(m => m.VendorAccountId == vendorAccountId)
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.CreatedAtUtc)
            .Select(MapMedia)
            .ToList();
    }

    private static async Task<List<VendorVenueRelationshipDto>> LoadVendorRelationshipsAsync(
        AppDbContext dbContext,
        Guid vendorAccountId,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.VenueVendors
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(v => v.Tenant)
            .Where(v => v.VendorAccountId == vendorAccountId && v.Tenant != null)
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(v => v.Tenant!.Name, StringComparer.OrdinalIgnoreCase)
            .Select(v => new VendorVenueRelationshipDto(
                VenueVendorId: v.Id,
                TenantId: v.TenantId,
                VenueName: v.Tenant!.Name,
                VenueSlug: v.Tenant.Slug,
                PrimaryCategory: v.PrimaryCategory,
                ApprovalStatus: v.ApprovalStatus,
                IsVisibleOnStorefront: v.IsVisibleOnStorefront,
                ApprovedAtUtc: v.ApprovedAtUtc))
            .ToList();
    }

    private static VendorMarketplaceProfileDto MapProfile(
        VendorAccount account,
        IReadOnlyList<VendorPortfolioMediaDto> media,
        IReadOnlyList<VendorVenueRelationshipDto> relationships) =>
        new(
            VendorAccountId: account.Id,
            UserId: account.UserId,
            BusinessName: account.BusinessName,
            ContactName: account.ContactName,
            Email: account.Email,
            Phone: account.Phone,
            WebsiteUrl: account.WebsiteUrl,
            Description: account.Description,
            Bio: account.Bio,
            LogoUrl: account.LogoUrl,
            PrimaryCategory: account.PrimaryCategory,
            ServiceAreaCity: account.ServiceAreaCity,
            ServiceAreaState: account.ServiceAreaState,
            ServiceAreaZip: account.ServiceAreaZip,
            ServiceRadiusMiles: account.ServiceRadiusMiles,
            YearsInBusiness: account.YearsInBusiness,
            PriceTier: account.PriceTier,
            IsListedInMarketplace: account.IsListedInMarketplace,
            IsSelfRegistered: account.IsSelfRegistered,
            PortfolioMedia: media,
            VenueRelationships: relationships,
            CreatedAtUtc: account.CreatedAtUtc,
            UpdatedAtUtc: account.UpdatedAtUtc);

    private static VendorPortfolioMediaDto MapMedia(VendorPortfolioMedia m) =>
        new(
            Id: m.Id,
            VendorAccountId: m.VendorAccountId,
            Title: m.Title,
            Caption: m.Caption,
            MediaKind: m.MediaKind,
            PublicUrl: m.PublicUrl,
            ContentType: m.ContentType,
            FileSizeBytes: m.FileSizeBytes,
            SortOrder: m.SortOrder,
            IsCover: m.IsCover,
            CreatedAtUtc: m.CreatedAtUtc);

    private static string? ValidateProfileFields(
        string? businessName,
        string? contactName,
        string? primaryCategory,
        string? phone,
        string? websiteUrl,
        string? description,
        string? bio,
        string? city,
        string? state,
        string? zip,
        int? radiusMiles,
        int? yearsInBusiness,
        string? priceTier)
    {
        if (string.IsNullOrWhiteSpace(businessName) || businessName.Trim().Length < 2 || businessName.Trim().Length > 200)
        {
            return "Business name must be between 2 and 200 characters.";
        }

        if (string.IsNullOrWhiteSpace(contactName) || contactName.Trim().Length < 2 || contactName.Trim().Length > 150)
        {
            return "Contact name must be between 2 and 150 characters.";
        }

        if (string.IsNullOrWhiteSpace(primaryCategory)
            || !VendorCategories.All.Contains(primaryCategory.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return $"Primary category must be one of: {string.Join(", ", VendorCategories.All)}.";
        }

        if (!string.IsNullOrWhiteSpace(phone) && phone.Trim().Length > 40)
        {
            return "Phone number must be 40 characters or fewer.";
        }

        if (!string.IsNullOrWhiteSpace(websiteUrl))
        {
            var trimmedUrl = websiteUrl.Trim();
            if (trimmedUrl.Length > 500
                || !Uri.TryCreate(trimmedUrl, UriKind.Absolute, out var parsed)
                || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            {
                return "Website URL must be a valid http:// or https:// URL.";
            }
        }

        if (!string.IsNullOrWhiteSpace(description) && description.Trim().Length > 2000)
        {
            return "Description must be 2000 characters or fewer.";
        }

        if (!string.IsNullOrWhiteSpace(bio) && bio.Trim().Length > 4000)
        {
            return "Bio must be 4000 characters or fewer.";
        }

        if (!string.IsNullOrWhiteSpace(city) && city.Trim().Length > 120)
        {
            return "Service area city must be 120 characters or fewer.";
        }

        if (!string.IsNullOrWhiteSpace(state) && state.Trim().Length > 60)
        {
            return "Service area state must be 60 characters or fewer.";
        }

        if (!string.IsNullOrWhiteSpace(zip) && zip.Trim().Length > 20)
        {
            return "Service area ZIP must be 20 characters or fewer.";
        }

        if (radiusMiles.HasValue && radiusMiles.Value is < 1 or > 500)
        {
            return "Service radius must be between 1 and 500 miles.";
        }

        if (yearsInBusiness.HasValue && yearsInBusiness.Value is < 0 or > 200)
        {
            return "Years in business must be between 0 and 200.";
        }

        if (!string.IsNullOrWhiteSpace(priceTier) && !AllowedPriceTiers.Contains(priceTier.Trim()))
        {
            return "Price tier must be one of: $, $$, $$$, $$$$.";
        }

        return null;
    }

    private static string NormalizeCategory(string category) =>
        VendorCategories.All.FirstOrDefault(c => string.Equals(c, category.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? VendorCategories.Other;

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

    private static bool MatchesExpectedMagicBytes(string extension, ReadOnlySpan<byte> bytes)
    {
        return extension switch
        {
            ".jpg" or ".jpeg" => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
            ".png" => bytes.Length >= 8
                      && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
                      && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A,
            ".webp" => bytes.Length >= 12
                       && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
                       && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P',
            ".avif" => bytes.Length >= 12
                       && bytes[4] == (byte)'f' && bytes[5] == (byte)'t' && bytes[6] == (byte)'y' && bytes[7] == (byte)'p'
                       && ((bytes[8] == (byte)'a' && bytes[9] == (byte)'v' && bytes[10] == (byte)'i' && bytes[11] == (byte)'f')
                           || (bytes[8] == (byte)'a' && bytes[9] == (byte)'v' && bytes[10] == (byte)'i' && bytes[11] == (byte)'s')),
            ".mp4" => bytes.Length >= 8
                      && bytes[4] == (byte)'f' && bytes[5] == (byte)'t' && bytes[6] == (byte)'y' && bytes[7] == (byte)'p',
            ".webm" => bytes.Length >= 4
                       && bytes[0] == 0x1A && bytes[1] == 0x45 && bytes[2] == 0xDF && bytes[3] == 0xA3,
            _ => false
        };
    }

    private static string ResolveCanonicalContentType(string extension) =>
        extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".avif" => "image/avif",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            _ => "application/octet-stream"
        };

    private static string ExtractTagline(string? themeJson)
    {
        if (string.IsNullOrWhiteSpace(themeJson))
        {
            return string.Empty;
        }

        try
        {
            var theme = JsonSerializer.Deserialize<TenantThemeConfig>(themeJson, JsonOptions);
            return theme?.Tagline ?? string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Self-registered marketplace vendor {VendorAccountId} (user {UserId}) in category {Category}")]
    private static partial void LogVendorSelfRegistered(ILogger logger, Guid vendorAccountId, Guid userId, string category);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed deleting portfolio blob {StorageKey} for vendor {VendorAccountId}")]
    private static partial void LogPortfolioBlobDeleteFailed(ILogger logger, Guid vendorAccountId, string storageKey, Exception exception);
}
