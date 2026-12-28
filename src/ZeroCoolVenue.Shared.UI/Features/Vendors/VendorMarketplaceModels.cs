namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public sealed record VendorSelfRegisterRequest(
    string BusinessName,
    string ContactName,
    string Email,
    string Password,
    string PrimaryCategory,
    string? Phone = null,
    string? WebsiteUrl = null,
    string? Description = null,
    string? Bio = null,
    string? ServiceAreaCity = null,
    string? ServiceAreaState = null,
    string? ServiceAreaZip = null,
    int? ServiceRadiusMiles = null,
    int? YearsInBusiness = null,
    string? PriceTier = null);

public sealed record UpdateVendorMarketplaceProfileRequest(
    string BusinessName,
    string ContactName,
    string PrimaryCategory,
    string? Phone = null,
    string? WebsiteUrl = null,
    string? Description = null,
    string? Bio = null,
    string? ServiceAreaCity = null,
    string? ServiceAreaState = null,
    string? ServiceAreaZip = null,
    int? ServiceRadiusMiles = null,
    int? YearsInBusiness = null,
    string? PriceTier = null,
    bool IsListedInMarketplace = true);

public sealed record VendorPortfolioMediaDto(
    Guid Id,
    Guid VendorAccountId,
    string Title,
    string? Caption,
    string MediaKind,
    string PublicUrl,
    string ContentType,
    long FileSizeBytes,
    int SortOrder,
    bool IsCover,
    DateTimeOffset CreatedAtUtc);

public sealed record VendorVenueRelationshipDto(
    Guid VenueVendorId,
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string PrimaryCategory,
    string ApprovalStatus,
    bool IsVisibleOnStorefront,
    DateTimeOffset? ApprovedAtUtc);

public sealed record VendorMarketplaceProfileDto(
    Guid VendorAccountId,
    Guid? UserId,
    string BusinessName,
    string ContactName,
    string Email,
    string? Phone,
    string? WebsiteUrl,
    string? Description,
    string? Bio,
    string? LogoUrl,
    string PrimaryCategory,
    string? ServiceAreaCity,
    string? ServiceAreaState,
    string? ServiceAreaZip,
    int? ServiceRadiusMiles,
    int? YearsInBusiness,
    string? PriceTier,
    bool IsListedInMarketplace,
    bool IsSelfRegistered,
    IReadOnlyList<VendorPortfolioMediaDto> PortfolioMedia,
    IReadOnlyList<VendorVenueRelationshipDto> VenueRelationships,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record MarketplaceVendorDirectoryItemDto(
    Guid VendorAccountId,
    string BusinessName,
    string ContactName,
    string PrimaryCategory,
    string? Description,
    string? ServiceAreaCity,
    string? ServiceAreaState,
    int? ServiceRadiusMiles,
    int? YearsInBusiness,
    string? PriceTier,
    string? CoverImageUrl,
    int PortfolioCount,
    string? CurrentVenueRelationshipStatus,
    IReadOnlyList<VendorPortfolioMediaDto> PortfolioMedia);

public sealed record MarketplaceVenueOptionDto(
    Guid TenantId,
    string VenueName,
    string Slug,
    string CityStateZip,
    string TimeZoneId,
    string Tagline,
    string? CurrentVendorRelationshipStatus);

public sealed record UploadVendorPortfolioMediaInput(
    string FileName,
    string ContentType,
    long Length,
    Stream Content,
    string? Title = null,
    string? Caption = null,
    bool IsCover = false);

public interface IVendorMarketplaceService
{
    Task<VendorResult<VendorMarketplaceProfileDto>> RegisterVendorAsync(
        VendorSelfRegisterRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorMarketplaceProfileDto>> GetMyProfileAsync(
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorMarketplaceProfileDto>> UpdateMyProfileAsync(
        UpdateVendorMarketplaceProfileRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorPortfolioMediaDto>> UploadPortfolioMediaAsync(
        UploadVendorPortfolioMediaInput input,
        CancellationToken cancellationToken = default);

    Task<VendorResult> DeletePortfolioMediaAsync(
        Guid mediaId,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<MarketplaceVendorDirectoryItemDto>>> BrowseMarketplaceVendorsAsync(
        string? category = null,
        string? search = null,
        string? city = null,
        string? state = null,
        CancellationToken cancellationToken = default);

    Task<VendorResult<MarketplaceVendorDirectoryItemDto>> GetMarketplaceVendorByIdAsync(
        Guid vendorAccountId,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<MarketplaceVenueOptionDto>>> BrowseActiveVenuesAsync(
        string? search = null,
        string? city = null,
        string? state = null,
        CancellationToken cancellationToken = default);
}
