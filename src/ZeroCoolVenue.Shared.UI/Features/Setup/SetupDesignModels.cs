using ZeroCoolVenue.Shared.UI.Features.Homepage;

namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public sealed record SetupPresetSummaryDto(
    string Key,
    string Name,
    string Description,
    string Category,
    string? PreviewImageUrl,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string HeadingFont,
    string BodyFont);

public sealed record SetupPresetCatalogDto(
    bool IsAvailable,
    string? UnavailableReason,
    IReadOnlyList<SetupPresetSummaryDto> Presets);

public sealed record SetupPlaceholderSummaryDto(
    int UnconfirmedSamplePhotoCount,
    int SampleOrDraftPackageCount,
    int SampleOrDraftAddOnCount,
    int TotalPlaceholderCount,
    IReadOnlyList<string> Warnings);

public sealed record SetupDesignOverviewDto(
    string VenueName,
    bool CanEdit,
    bool IsDesignComplete,
    string? CompletionSource,
    string? SelectedPresetKey,
    bool BlankStartConfirmed,
    DateTimeOffset? CompletedAtUtc,
    SetupPresetCatalogDto PresetCatalog,
    HomePageStyleDto CurrentStyle,
    SetupPlaceholderSummaryDto Placeholders);

public sealed record ConfirmBlankDesignRequest(string? Note = null);

public sealed record ApplySetupPresetRequest(string PresetKey);

public sealed record UpdateSetupBrandStyleRequest(
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string HeadingFont,
    string BodyFont,
    string ButtonShape);

public interface ISetupPresetProvider
{
    Task<SetupPresetCatalogDto> GetAvailablePresetsAsync(
        CancellationToken cancellationToken = default);

    Task<SetupPresetSummaryDto?> GetPresetByKeyAsync(
        string presetKey,
        CancellationToken cancellationToken = default);
}

public interface ISetupDesignService
{
    Task<SetupResult<SetupDesignOverviewDto>> GetDesignOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupDesignOverviewDto>> ConfirmBlankStartAsync(
        ConfirmBlankDesignRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupDesignOverviewDto>> ApplyPresetAsync(
        ApplySetupPresetRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupDesignOverviewDto>> SaveQuickBrandStyleAsync(
        UpdateSetupBrandStyleRequest request,
        CancellationToken cancellationToken = default);
}
