using ZeroCoolVenue.Shared.UI.Features.Cms;

namespace ZeroCoolVenue.Shared.UI.Features.Localization;

public sealed record AlternateLanguageLink(string HrefLang, string Href);

public sealed record ParsedLocalizedPath(
    SupportedLanguageDto Language,
    string LogicalPath,
    bool HasPrefix);

public interface ILanguageContext
{
    SupportedLanguageDto CurrentLanguage { get; }
    string CurrentCultureCode { get; }
    string CurrentUrlPrefix { get; }
    bool IsDefaultLanguage { get; }
    IReadOnlyList<SupportedLanguageDto> EnabledLanguages { get; }
    bool IsInvalidLanguagePrefix { get; }

    void SetLanguage(
        SupportedLanguageDto currentLanguage,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages,
        bool isInvalidLanguagePrefix = false);
}

public sealed class LanguageContext : ILanguageContext
{
    public static SupportedLanguageDto DefaultEnglishLanguage { get; } = new(
        Id: Guid.Empty,
        CultureCode: LocalizationDefaults.DefaultCultureCode,
        ParentCultureCode: null,
        EnglishName: "English (US)",
        NativeName: "English",
        UrlPrefix: string.Empty,
        IsDefault: true,
        IsActive: true,
        SortOrder: 0);

    public SupportedLanguageDto CurrentLanguage { get; private set; } = DefaultEnglishLanguage;

    public string CurrentCultureCode => CurrentLanguage.CultureCode;

    public string CurrentUrlPrefix => CurrentLanguage.IsDefault
        ? string.Empty
        : (CurrentLanguage.UrlPrefix ?? string.Empty).Trim().Trim('/');

    public bool IsDefaultLanguage =>
        CurrentLanguage.IsDefault
        || string.Equals(CurrentLanguage.CultureCode, LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<SupportedLanguageDto> EnabledLanguages { get; private set; } = [DefaultEnglishLanguage];

    public bool IsInvalidLanguagePrefix { get; private set; }

    public void SetLanguage(
        SupportedLanguageDto currentLanguage,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages,
        bool isInvalidLanguagePrefix = false)
    {
        ArgumentNullException.ThrowIfNull(currentLanguage);
        ArgumentNullException.ThrowIfNull(enabledLanguages);

        CurrentLanguage = currentLanguage;
        EnabledLanguages = enabledLanguages.Count > 0 ? enabledLanguages : [DefaultEnglishLanguage];
        IsInvalidLanguagePrefix = isInvalidLanguagePrefix;
    }
}

public static class LocalizationPathHelper
{
    private static readonly string[] NonLocalizedPrefixes =
    [
        "/admin",
        "/superadmin",
        "/portal",
        "/account",
        "/login",
        "/register",
        "/logout",
        "/access-denied",
        "/api",
        "/uploads",
        "/_framework",
        "/_content",
        "/_blazor",
        "/css",
        "/sitemap.xml",
        "/robots.txt",
        "/favicon.ico"
    ];

    public static ParsedLocalizedPath ParsePath(
        string? rawPath,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages)
    {
        var defaultLanguage = ResolveDefaultLanguage(enabledLanguages);
        var normalized = NormalizePathOnly(rawPath);

        if (string.Equals(normalized, "/", StringComparison.Ordinal))
        {
            return new ParsedLocalizedPath(defaultLanguage, "/", false);
        }

        var trimmed = normalized.Trim('/');
        var slashIndex = trimmed.IndexOf('/', StringComparison.Ordinal);
        var firstSegment = slashIndex >= 0 ? trimmed[..slashIndex] : trimmed;

        if (TryMatchEnabledNonDefaultPrefix(firstSegment, enabledLanguages, out var matched)
            && matched is not null)
        {
            var remainder = slashIndex >= 0 ? trimmed[(slashIndex + 1)..] : string.Empty;
            var logicalPath = string.IsNullOrEmpty(remainder) ? "/" : $"/{remainder}";
            return new ParsedLocalizedPath(matched, logicalPath, true);
        }

        return new ParsedLocalizedPath(defaultLanguage, normalized, false);
    }

    public static bool TryMatchEnabledNonDefaultPrefix(
        string? candidatePrefix,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages,
        out SupportedLanguageDto? matched)
    {
        matched = null;
        if (string.IsNullOrWhiteSpace(candidatePrefix) || enabledLanguages is null || enabledLanguages.Count == 0)
        {
            return false;
        }

        var normalizedCandidate = candidatePrefix.Trim().Trim('/');
        if (string.IsNullOrEmpty(normalizedCandidate))
        {
            return false;
        }

        foreach (var language in enabledLanguages)
        {
            if (language.IsDefault || !language.IsActive)
            {
                continue;
            }

            var prefix = (language.UrlPrefix ?? string.Empty).Trim().Trim('/');
            if (!string.IsNullOrEmpty(prefix)
                && string.Equals(prefix, normalizedCandidate, StringComparison.OrdinalIgnoreCase))
            {
                matched = language;
                return true;
            }
        }

        return false;
    }

    public static bool IsNonLocalizedAppPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var normalized = NormalizePathOnly(path);
        foreach (var prefix in NonLocalizedPrefixes)
        {
            if (string.Equals(normalized, prefix, StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string BuildLocalizedPath(string? href, string? urlPrefix)
    {
        var cleanPrefix = (urlPrefix ?? string.Empty).Trim().Trim('/');
        var safeRoot = string.IsNullOrEmpty(cleanPrefix) ? "/" : $"/{cleanPrefix}";

        if (string.IsNullOrWhiteSpace(href))
        {
            return safeRoot;
        }

        var trimmedHref = href.Trim();

        // Preserve fragments, mailto/tel, and safe external https URLs unchanged.
        if (trimmedHref.StartsWith('#')
            || trimmedHref.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || trimmedHref.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
            || CmsRenderHelpers.IsExternalUrl(trimmedHref))
        {
            return trimmedHref;
        }

        // Reject protocol-relative URLs (//evil.com) and non-https schemes (javascript:, data:, http:).
        if (!trimmedHref.StartsWith('/') || trimmedHref.StartsWith("//", StringComparison.Ordinal))
        {
            return safeRoot;
        }

        var (pathOnly, suffix) = SplitPathAndSuffix(trimmedHref);
        var normalizedPath = NormalizePathOnly(pathOnly);

        if (IsNonLocalizedAppPath(normalizedPath))
        {
            return normalizedPath + suffix;
        }

        if (string.IsNullOrEmpty(cleanPrefix))
        {
            return normalizedPath + suffix;
        }

        // Avoid double-prefixing if the href already starts with this prefix.
        if (string.Equals(normalizedPath, $"/{cleanPrefix}", StringComparison.OrdinalIgnoreCase)
            || normalizedPath.StartsWith($"/{cleanPrefix}/", StringComparison.OrdinalIgnoreCase))
        {
            return normalizedPath + suffix;
        }

        var localizedPath = string.Equals(normalizedPath, "/", StringComparison.Ordinal)
            ? $"/{cleanPrefix}"
            : $"/{cleanPrefix}{normalizedPath}";

        return localizedPath + suffix;
    }

    public static string BuildSwitchUrl(
        string currentRelativeUri,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages,
        SupportedLanguageDto targetLanguage)
    {
        ArgumentNullException.ThrowIfNull(targetLanguage);

        var normalizedInput = string.IsNullOrWhiteSpace(currentRelativeUri)
            ? "/"
            : currentRelativeUri.Trim();

        if (!normalizedInput.StartsWith('/'))
        {
            normalizedInput = "/" + normalizedInput;
        }

        var (pathOnly, suffix) = SplitPathAndSuffix(normalizedInput);
        var parsed = ParsePath(pathOnly, enabledLanguages);
        var targetPrefix = targetLanguage.IsDefault ? string.Empty : targetLanguage.UrlPrefix;

        return BuildLocalizedPath(parsed.LogicalPath + suffix, targetPrefix);
    }

    public static IReadOnlyList<AlternateLanguageLink> BuildAlternateLinks(
        string canonicalHost,
        string logicalPath,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages)
    {
        if (enabledLanguages is null || enabledLanguages.Count <= 1)
        {
            return [];
        }

        var host = string.IsNullOrWhiteSpace(canonicalHost)
            ? "oasisgrandhall.com"
            : canonicalHost.Trim();
        var normalizedLogical = NormalizePathOnly(logicalPath);
        var defaultUrl = $"https://{host}{normalizedLogical}";

        var links = new List<AlternateLanguageLink>(enabledLanguages.Count + 1);
        foreach (var language in enabledLanguages.Where(l => l.IsActive))
        {
            var localizedPath = BuildLocalizedPath(
                normalizedLogical,
                language.IsDefault ? string.Empty : language.UrlPrefix);
            links.Add(new AlternateLanguageLink(language.CultureCode, $"https://{host}{localizedPath}"));
        }

        links.Add(new AlternateLanguageLink("x-default", defaultUrl));
        return links;
    }

    private static SupportedLanguageDto ResolveDefaultLanguage(IReadOnlyList<SupportedLanguageDto>? enabledLanguages)
    {
        if (enabledLanguages is not null)
        {
            var explicitDefault = enabledLanguages.FirstOrDefault(l => l.IsDefault)
                ?? enabledLanguages.FirstOrDefault(l =>
                    string.Equals(l.CultureCode, LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase));
            if (explicitDefault is not null)
            {
                return explicitDefault;
            }
        }

        return LanguageContext.DefaultEnglishLanguage;
    }

    private static string NormalizePathOnly(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return "/";
        }

        var (pathOnly, _) = SplitPathAndSuffix(rawPath.Trim());
        var trimmed = pathOnly.Trim('/');
        return string.IsNullOrEmpty(trimmed) ? "/" : $"/{trimmed}";
    }

    private static (string PathOnly, string Suffix) SplitPathAndSuffix(string value)
    {
        var suffixIndex = value.IndexOfAny(['?', '#']);
        if (suffixIndex < 0)
        {
            return (value, string.Empty);
        }

        return (value[..suffixIndex], value[suffixIndex..]);
    }
}

public static class LocalizationDirectionHelper
{
    private static readonly HashSet<string> RtlPrimarySubtags = new(StringComparer.OrdinalIgnoreCase)
    {
        "ar",
        "he",
        "iw",
        "fa",
        "ur",
        "ps",
        "sd",
        "yi",
        "dv",
        "ug",
        "syr",
        "nqo"
    };

    public static bool IsRightToLeft(string? cultureCode)
    {
        if (string.IsNullOrWhiteSpace(cultureCode))
        {
            return false;
        }

        var trimmed = cultureCode.Trim();
        var sepIndex = trimmed.IndexOfAny(['-', '_']);
        var primary = sepIndex > 0 ? trimmed[..sepIndex] : trimmed;
        if (RtlPrimarySubtags.Contains(primary))
        {
            return true;
        }

        try
        {
            return System.Globalization.CultureInfo.GetCultureInfo(trimmed).TextInfo.IsRightToLeft;
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            return false;
        }
    }

    public static string GetDirection(string? cultureCode) =>
        IsRightToLeft(cultureCode) ? "rtl" : "ltr";
}
