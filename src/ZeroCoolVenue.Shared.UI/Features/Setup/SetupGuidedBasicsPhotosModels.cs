namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public sealed record SetupVenueBasicsDto(
    string Name,
    string? ShortDescription,
    string ContactEmail,
    string ContactPhone,
    string AddressLine,
    string CityStateZip,
    string TimeZoneId,
    int? MaxGuestCapacity,
    string? BusinessHoursSummary,
    bool IsComplete,
    bool CanEdit,
    DateTimeOffset? UpdatedAtUtc);

public sealed record UpdateSetupVenueBasicsRequest(
    string Name,
    string? ShortDescription,
    string? ContactEmail,
    string? ContactPhone,
    string? AddressLine,
    string? CityStateZip,
    string? TimeZoneId,
    int? MaxGuestCapacity,
    string? BusinessHoursSummary);

public sealed record SetupPhotoSlotItemDto(
    Guid Id,
    string Title,
    string AltText,
    string PublicUrl,
    string? ThumbnailUrl,
    string MediaSlot,
    int SortOrder,
    bool IsSample,
    DateTimeOffset? StockConfirmedAtUtc,
    bool IsConfirmedForGoLive,
    DateTimeOffset CreatedAtUtc);

public sealed record SetupPhotosSummaryDto(
    string VenueName,
    bool CanEdit,
    int RecommendedGalleryCount,
    SetupPhotoSlotItemDto? HeroPhoto,
    SetupPhotoSlotItemDto? LogoPhoto,
    IReadOnlyList<SetupPhotoSlotItemDto> GalleryPhotos,
    bool HasUnconfirmedSampleHero,
    int ConfirmedGalleryCount,
    bool IsHeroComplete,
    bool IsGalleryComplete,
    bool IsLogoComplete);

public sealed record UploadSetupPhotoRequest(
    string MediaSlot,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    string? Title = null,
    string? AltText = null,
    bool IsSample = false);

public sealed record UpdateSetupPhotoMetadataRequest(
    string? Title,
    string? AltText,
    string? MediaSlot = null,
    bool? IsSample = null);

public sealed record ReorderSetupPhotosRequest(
    IReadOnlyList<Guid> OrderedIds);

public interface ISetupGuidedMediaService
{
    Task<SetupResult<SetupVenueBasicsDto>> GetVenueBasicsAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupVenueBasicsDto>> SaveVenueBasicsAsync(
        UpdateSetupVenueBasicsRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPhotosSummaryDto>> GetPhotosSummaryAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPhotoSlotItemDto>> UploadSetupPhotoAsync(
        UploadSetupPhotoRequest request,
        Stream content,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPhotoSlotItemDto>> UpdateSetupPhotoAsync(
        Guid mediaId,
        UpdateSetupPhotoMetadataRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPhotoSlotItemDto>> ConfirmStockPhotoAsync(
        Guid mediaId,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPhotosSummaryDto>> ReorderGalleryPhotosAsync(
        ReorderSetupPhotosRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPhotosSummaryDto>> DeleteSetupPhotoAsync(
        Guid mediaId,
        CancellationToken cancellationToken = default);
}
