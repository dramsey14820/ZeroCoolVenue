namespace ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

public sealed record PlatformLanguageSummaryDto(
    Guid Id,
    string CultureCode,
    string? ParentCultureCode,
    string EnglishName,
    string NativeName,
    string UrlPrefix,
    bool IsDefault,
    bool IsActive,
    int SortOrder,
    int ContentTranslationCount,
    int UiStringOverrideCount,
    DateTimeOffset CreatedAtUtc);

public sealed record CreateSupportedLanguageRequest(
    string CultureCode,
    string? ParentCultureCode,
    string EnglishName,
    string NativeName,
    string UrlPrefix,
    int? SortOrder = null);

public sealed record SetLanguageStatusRequest(bool IsActive);

public interface IPlatformLanguageService
{
    Task<PlatformResult<IReadOnlyList<PlatformLanguageSummaryDto>>> GetLanguagesAsync(
        CancellationToken cancellationToken = default);

    Task<PlatformResult<PlatformLanguageSummaryDto>> CreateLanguageAsync(
        CreateSupportedLanguageRequest request,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<PlatformLanguageSummaryDto>> SetLanguageStatusAsync(
        Guid languageId,
        SetLanguageStatusRequest request,
        CancellationToken cancellationToken = default);

    Task<PlatformResult> DeleteLanguageAsync(
        Guid languageId,
        CancellationToken cancellationToken = default);
}
