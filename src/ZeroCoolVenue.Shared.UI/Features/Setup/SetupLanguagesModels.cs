using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public static class TranslationWorkflowModes
{
    public const string OwnerSelf = "OwnerSelf";
    public const string NeedsHelp = "NeedsHelp";

    public static readonly IReadOnlyList<string> All = [OwnerSelf, NeedsHelp];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class SetupTranslationAreaStatuses
{
    public const string Translated = "Translated";
    public const string TranslatedWithPlaceholder = "TranslatedWithPlaceholder";
    public const string DraftOnly = "DraftOnly";
    public const string NeedsRefresh = "NeedsRefresh";
    public const string TranslationNeeded = "TranslationNeeded";
}

public static partial class TranslationPlaceholderDetector
{
    private static readonly string[] Markers =
    [
        "lorem ipsum",
        "[placeholder]",
        "[todo]",
        "[tbd]",
        "todo:",
        "tbd:",
        "replace me",
        "placeholder text",
        "insert text"
    ];

    public static bool ContainsPlaceholder(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var marker in Markers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return MustachePlaceholderRegex().IsMatch(text);
    }

    public static bool ContainsPlaceholderInJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return ElementContainsPlaceholder(doc.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ElementContainsPlaceholder(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.String => ContainsPlaceholder(element.GetString()),
            JsonValueKind.Object => element.EnumerateObject().Any(prop =>
                !string.Equals(prop.Name, "BlockId", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(prop.Name, "Index", StringComparison.OrdinalIgnoreCase)
                && ElementContainsPlaceholder(prop.Value)),
            JsonValueKind.Array => element.EnumerateArray().Any(ElementContainsPlaceholder),
            _ => false
        };

    [GeneratedRegex(@"\{\{[^}]+\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex MustachePlaceholderRegex();
}

public sealed record SetupLanguageOptionDto(
    string CultureCode,
    string EnglishName,
    string NativeName,
    string UrlPrefix,
    bool IsDefault,
    bool IsEnabled,
    bool IsRtl,
    string Direction,
    int TranslatedAreaCount,
    int TotalAreaCount,
    int TranslationNeededCount,
    int NeedsHelpCount,
    int PlaceholderWarningCount);

public sealed record SetupLanguageWarningDto(
    string CultureCode,
    string LanguageName,
    string EntityType,
    Guid EntityId,
    string AreaLabel,
    string Message);

public sealed record SetupTranslationAreaLanguageDto(
    string CultureCode,
    string LanguageName,
    string Direction,
    bool IsRtl,
    string Status,
    bool IsTranslationNeeded,
    bool IsStale,
    bool HasDraft,
    bool HasPublished,
    bool HasPlaceholderCopy,
    string WorkflowMode,
    string? WorkflowNote,
    DateTimeOffset? UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record SetupTranslationAreaDto(
    string EntityType,
    Guid EntityId,
    string AreaLabel,
    string AreaCategory,
    bool IsSample,
    bool EnglishHasPlaceholder,
    IReadOnlyList<SetupTranslationAreaLanguageDto> Languages);

public sealed record SetupLanguagesOverviewDto(
    string VenueName,
    string VenueSlug,
    bool CanEdit,
    bool IsStepComplete,
    string? CompletionSource,
    bool SingleLanguageConfirmed,
    int EnabledNonDefaultCount,
    int TotalAreaCount,
    int TotalTranslationNeededCount,
    int TotalNeedsHelpCount,
    int TotalOwnerTodoCount,
    int TotalTranslatedCount,
    int PlaceholderCopyWarningCount,
    bool BlocksGoLiveOnMissingTranslations,
    string FallbackPolicyNote,
    string NonBlockingPolicyNote,
    IReadOnlyList<SetupLanguageOptionDto> SupportedLanguages,
    IReadOnlyList<SetupLanguageWarningDto> PlaceholderWarnings,
    IReadOnlyList<SetupTranslationAreaDto> Areas);

public sealed record SetupTranslationFieldDto(
    string FieldKey,
    string SectionLabel,
    string FieldLabel,
    string EnglishValue,
    string TranslatedValue,
    bool IsMultiline,
    bool HasEnglishPlaceholder,
    bool HasTranslatedPlaceholder);

public sealed record SetupTranslationEditorDto(
    string EntityType,
    Guid EntityId,
    string AreaLabel,
    string CultureCode,
    string LanguageDisplayName,
    string Direction,
    bool IsRtl,
    string Status,
    bool IsStale,
    bool HasPublished,
    string WorkflowMode,
    string? WorkflowNote,
    DateTimeOffset? UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc,
    IReadOnlyList<SetupTranslationFieldDto> Fields);

public sealed record UpdateSetupLanguagesRequest(
    IReadOnlyList<string> EnabledCultureCodes);

public sealed record ConfirmSingleLanguageRequest(
    string? Note = null);

public sealed record UpdateTranslationFlagRequest(
    string EntityType,
    Guid EntityId,
    string CultureCode,
    string WorkflowMode,
    string? Note = null);

public sealed record SaveSetupAreaTranslationRequest(
    string EntityType,
    Guid EntityId,
    string CultureCode,
    IReadOnlyDictionary<string, string?> FieldValues,
    bool PublishImmediately = true);

public interface ISetupLanguagesService
{
    Task<SetupResult<SetupLanguagesOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupLanguagesOverviewDto>> UpdateEnabledLanguagesAsync(
        UpdateSetupLanguagesRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupLanguagesOverviewDto>> ConfirmSingleLanguageAsync(
        ConfirmSingleLanguageRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupLanguagesOverviewDto>> UpdateTranslationFlagAsync(
        UpdateTranslationFlagRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupTranslationEditorDto>> GetAreaTranslationEditorAsync(
        string entityType,
        Guid entityId,
        string cultureCode,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupTranslationEditorDto>> SaveAreaTranslationAsync(
        SaveSetupAreaTranslationRequest request,
        CancellationToken cancellationToken = default);
}
