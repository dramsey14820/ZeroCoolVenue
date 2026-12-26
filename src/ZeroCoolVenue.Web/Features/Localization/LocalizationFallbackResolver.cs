using ZeroCoolVenue.Shared.UI.Features.Localization;

namespace ZeroCoolVenue.Web.Features.Localization;

public static class LocalizationFallbackResolver
{
    private const int MaxChainDepth = 5;

    public static IReadOnlyList<string> BuildChain(
        string? requestedCultureCode,
        IReadOnlyList<SupportedLanguageDto> languages)
    {
        ArgumentNullException.ThrowIfNull(languages);

        var defaultCulture = languages
            .FirstOrDefault(l => l.IsDefault && l.IsActive)?.CultureCode
            ?? LocalizationDefaults.DefaultCultureCode;

        if (string.IsNullOrWhiteSpace(requestedCultureCode))
        {
            return [defaultCulture];
        }

        var activeLanguages = languages
            .Where(l => l.IsActive)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.CultureCode, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var byCode = new Dictionary<string, SupportedLanguageDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var lang in activeLanguages)
        {
            byCode.TryAdd(lang.CultureCode, lang);
        }

        var trimmed = requestedCultureCode.Trim();
        if (!byCode.TryGetValue(trimmed, out var current))
        {
            return [defaultCulture];
        }

        var chain = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var depth = 0; depth < MaxChainDepth && current is not null; depth++)
        {
            if (!visited.Add(current.CultureCode))
            {
                break;
            }

            chain.Add(current.CultureCode);

            if (string.Equals(current.CultureCode, defaultCulture, StringComparison.OrdinalIgnoreCase))
            {
                return chain;
            }

            SupportedLanguageDto? next = null;

            if (!string.IsNullOrWhiteSpace(current.ParentCultureCode))
            {
                byCode.TryGetValue(current.ParentCultureCode.Trim(), out next);
            }

            if (next is null)
            {
                var dashIndex = current.CultureCode.IndexOf('-');
                if (dashIndex > 0)
                {
                    var primarySubtag = current.CultureCode[..dashIndex];
                    next = activeLanguages.FirstOrDefault(l =>
                        !visited.Contains(l.CultureCode)
                        && string.Equals(l.CultureCode, primarySubtag, StringComparison.OrdinalIgnoreCase))
                        ?? activeLanguages.FirstOrDefault(l =>
                            !visited.Contains(l.CultureCode)
                            && string.IsNullOrWhiteSpace(l.ParentCultureCode)
                            && l.SortOrder < current.SortOrder
                            && l.CultureCode.StartsWith(primarySubtag + "-", StringComparison.OrdinalIgnoreCase));
                }
            }

            current = next;
        }

        if (!visited.Contains(defaultCulture))
        {
            chain.Add(defaultCulture);
        }

        return chain;
    }
}
