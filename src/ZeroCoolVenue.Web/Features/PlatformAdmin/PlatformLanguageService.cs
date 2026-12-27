using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.PlatformAdmin;

public sealed partial class PlatformLanguageService : IPlatformLanguageService
{
    private const int MaxCultureCodeLength = 20;
    private const int MaxNameLength = 120;
    private const int MaxPrefixLength = 32;

    private static readonly HashSet<string> ReservedUrlPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin",
        "superadmin",
        "portal",
        "login",
        "register",
        "logout",
        "access-denied",
        "api",
        "uploads",
        "css",
        "fonts",
        "images",
        "js",
        "_framework",
        "_content",
        "_blazor",
        "about",
        "faq",
        "weddings",
        "private-events",
        "thank-you",
        "weddings-events",
        "pricing",
        "gallery",
        "book-a-tour",
        "availability",
        "payment",
        "pay-retainer",
        "sitemap.xml",
        "robots.txt",
        "favicon.ico"
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IUiStringLocalizer? _uiStringLocalizer;

    public PlatformLanguageService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        TimeProvider timeProvider,
        IUiStringLocalizer? uiStringLocalizer = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _timeProvider = timeProvider;
        _uiStringLocalizer = uiStringLocalizer;
    }

    [GeneratedRegex("^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8}){0,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex Bcp47Regex();

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex UrlPrefixRegex();

    public async Task<PlatformResult<IReadOnlyList<PlatformLanguageSummaryDto>>> GetLanguagesAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var languages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.CultureCode)
            .ToListAsync(cancellationToken);

        var contentCultures = await dbContext.ContentTranslations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(t => t.CultureCode)
            .ToListAsync(cancellationToken);

        var uiCultures = await dbContext.UiStringTranslations
            .AsNoTracking()
            .Select(t => t.CultureCode)
            .ToListAsync(cancellationToken);

        var contentCounts = CountCaseInsensitive(contentCultures);
        var uiCounts = CountCaseInsensitive(uiCultures);

        IReadOnlyList<PlatformLanguageSummaryDto> result = languages
            .Select(l => MapSummary(
                l,
                contentCounts.GetValueOrDefault(l.CultureCode, 0),
                uiCounts.GetValueOrDefault(l.CultureCode, 0)))
            .ToList();

        return PlatformResult.Ok(result);
    }

    public async Task<PlatformResult<PlatformLanguageSummaryDto>> CreateLanguageAsync(
        CreateSupportedLanguageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var rawCulture = request.CultureCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawCulture)
            || rawCulture.Length > MaxCultureCodeLength
            || !Bcp47Regex().IsMatch(rawCulture))
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status400BadRequest,
                "Culture code must be a valid BCP 47 tag (for example, 'es-HN', 'es-GT', or 'vi').");
        }

        var normalizedCulture = NormalizeBcp47(rawCulture);
        if (!IsRecognizedOrValidCultureTag(normalizedCulture))
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status400BadRequest,
                $"Culture code '{rawCulture}' is not a valid BCP 47 language tag.");
        }

        var englishName = request.EnglishName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(englishName) || englishName.Length > MaxNameLength)
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status400BadRequest,
                $"English display name is required and must be at most {MaxNameLength} characters.");
        }

        var nativeName = request.NativeName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(nativeName) || nativeName.Length > MaxNameLength)
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status400BadRequest,
                $"Native display name is required and must be at most {MaxNameLength} characters.");
        }

        var normalizedPrefix = (request.UrlPrefix ?? string.Empty).Trim().Trim('/').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedPrefix)
            || normalizedPrefix.Length > MaxPrefixLength
            || !UrlPrefixRegex().IsMatch(normalizedPrefix))
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status400BadRequest,
                "URL prefix must be a lowercase alphanumeric slug (for example, 'es-hn' or 'vi').");
        }

        if (ReservedUrlPrefixes.Contains(normalizedPrefix))
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status400BadRequest,
                $"URL prefix '{normalizedPrefix}' is reserved by an application or storefront route.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var existingLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (existingLanguages.Any(l =>
                string.Equals(l.CultureCode, normalizedCulture, StringComparison.OrdinalIgnoreCase)))
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status409Conflict,
                $"Language '{normalizedCulture}' already exists.");
        }

        if (existingLanguages.Any(l =>
                !l.IsDefault && string.Equals(l.UrlPrefix, normalizedPrefix, StringComparison.OrdinalIgnoreCase)))
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status409Conflict,
                $"URL prefix '/{normalizedPrefix}' is already assigned to another language.");
        }

        string? canonicalParent = null;
        if (!string.IsNullOrWhiteSpace(request.ParentCultureCode))
        {
            var trimmedParent = request.ParentCultureCode.Trim();
            if (string.Equals(trimmedParent, normalizedCulture, StringComparison.OrdinalIgnoreCase))
            {
                return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                    StatusCodes.Status400BadRequest,
                    "A language cannot reference itself as its parent fallback culture.");
            }

            var matchedParent = existingLanguages.FirstOrDefault(l =>
                string.Equals(l.CultureCode, trimmedParent, StringComparison.OrdinalIgnoreCase));

            if (matchedParent is null || !matchedParent.IsActive)
            {
                return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                    StatusCodes.Status400BadRequest,
                    $"Parent fallback language '{trimmedParent}' must be an existing active language.");
            }

            canonicalParent = matchedParent.CultureCode;
        }

        var nextSortOrder = request.SortOrder
            ?? (existingLanguages.Count == 0 ? 1 : existingLanguages.Max(l => l.SortOrder) + 1);

        var entity = new SupportedLanguage
        {
            Id = Guid.NewGuid(),
            CultureCode = normalizedCulture,
            ParentCultureCode = canonicalParent,
            EnglishName = englishName,
            NativeName = nativeName,
            UrlPrefix = normalizedPrefix,
            IsDefault = false,
            IsActive = true,
            SortOrder = nextSortOrder,
            CreatedAtUtc = _timeProvider.GetUtcNow()
        };

        dbContext.SupportedLanguages.Add(entity);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            var conflict = await dbContext.SupportedLanguages
                .AsNoTracking()
                .AnyAsync(l => l.CultureCode == normalizedCulture || (!l.IsDefault && l.UrlPrefix == normalizedPrefix), cancellationToken);
            if (conflict)
            {
                return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                    StatusCodes.Status409Conflict,
                    $"Language '{normalizedCulture}' or URL prefix '/{normalizedPrefix}' already exists.");
            }

            throw;
        }

        _uiStringLocalizer?.InvalidateCache();

        return PlatformResult.Ok(MapSummary(entity, 0, 0), StatusCodes.Status201Created);
    }

    public async Task<PlatformResult<PlatformLanguageSummaryDto>> SetLanguageStatusAsync(
        Guid languageId,
        SetLanguageStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.SupportedLanguages
            .FirstOrDefaultAsync(l => l.Id == languageId, cancellationToken);

        if (entity is null)
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status404NotFound,
                "Supported language not found.");
        }

        if (entity.IsDefault && !request.IsActive)
        {
            return PlatformResult.Fail<PlatformLanguageSummaryDto>(
                StatusCodes.Status400BadRequest,
                "The default English (en-US) language cannot be deactivated.");
        }

        entity.IsActive = request.IsActive;
        await dbContext.SaveChangesAsync(cancellationToken);
        _uiStringLocalizer?.InvalidateCache();

        var contentCount = await CountContentTranslationsAsync(dbContext, entity.CultureCode, cancellationToken);
        var uiCount = await CountUiOverridesAsync(dbContext, entity.CultureCode, cancellationToken);

        return PlatformResult.Ok(MapSummary(entity, contentCount, uiCount));
    }

    public async Task<PlatformResult> DeleteLanguageAsync(
        Guid languageId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.SupportedLanguages
            .FirstOrDefaultAsync(l => l.Id == languageId, cancellationToken);

        if (entity is null)
        {
            return PlatformResult.Fail(StatusCodes.Status404NotFound, "Supported language not found.");
        }

        if (entity.IsDefault)
        {
            return PlatformResult.Fail(
                StatusCodes.Status400BadRequest,
                "The default English (en-US) language cannot be deleted.");
        }

        var childLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.Id != languageId && l.ParentCultureCode != null)
            .Select(l => l.ParentCultureCode!)
            .ToListAsync(cancellationToken);

        if (childLanguages.Any(p => string.Equals(p, entity.CultureCode, StringComparison.OrdinalIgnoreCase)))
        {
            return PlatformResult.Fail(
                StatusCodes.Status409Conflict,
                $"Cannot delete '{entity.CultureCode}' because another language uses it as a parent fallback. Deactivate it instead.");
        }

        var contentCount = await CountContentTranslationsAsync(dbContext, entity.CultureCode, cancellationToken);
        var uiCount = await CountUiOverridesAsync(dbContext, entity.CultureCode, cancellationToken);

        if (contentCount > 0 || uiCount > 0)
        {
            return PlatformResult.Fail(
                StatusCodes.Status409Conflict,
                $"Cannot delete '{entity.CultureCode}' because it has {contentCount} content translation(s) and {uiCount} UI string override(s). Deactivate it instead to preserve existing translations.");
        }

        dbContext.SupportedLanguages.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        _uiStringLocalizer?.InvalidateCache();

        return PlatformResult.Ok(StatusCodes.Status204NoContent);
    }

    private static async Task<int> CountContentTranslationsAsync(
        AppDbContext dbContext,
        string cultureCode,
        CancellationToken cancellationToken)
    {
        var all = await dbContext.ContentTranslations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(t => t.CultureCode)
            .ToListAsync(cancellationToken);

        return all.Count(c => string.Equals(c, cultureCode, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<int> CountUiOverridesAsync(
        AppDbContext dbContext,
        string cultureCode,
        CancellationToken cancellationToken)
    {
        var all = await dbContext.UiStringTranslations
            .AsNoTracking()
            .Select(t => t.CultureCode)
            .ToListAsync(cancellationToken);

        return all.Count(c => string.Equals(c, cultureCode, StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<string, int> CountCaseInsensitive(List<string> values)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            counts[value] = counts.GetValueOrDefault(value, 0) + 1;
        }

        return counts;
    }

    private static string NormalizeBcp47(string raw)
    {
        var parts = raw.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return raw;
        }

        parts[0] = parts[0].ToLowerInvariant();
        for (var i = 1; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Length == 2 && part.All(char.IsLetter))
            {
                parts[i] = part.ToUpperInvariant();
            }
            else if (part.Length == 4 && part.All(char.IsLetter))
            {
                parts[i] = char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant();
            }
            else
            {
                parts[i] = part.ToLowerInvariant();
            }
        }

        return string.Join('-', parts);
    }

    private static bool IsRecognizedOrValidCultureTag(string cultureCode)
    {
        try
        {
            _ = CultureInfo.GetCultureInfo(cultureCode);
            return true;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    private static PlatformLanguageSummaryDto MapSummary(
        SupportedLanguage entity,
        int contentCount,
        int uiStringCount) =>
        new(
            Id: entity.Id,
            CultureCode: entity.CultureCode,
            ParentCultureCode: entity.ParentCultureCode,
            EnglishName: entity.EnglishName,
            NativeName: entity.NativeName,
            UrlPrefix: entity.UrlPrefix,
            IsDefault: entity.IsDefault,
            IsActive: entity.IsActive,
            SortOrder: entity.SortOrder,
            ContentTranslationCount: contentCount,
            UiStringOverrideCount: uiStringCount,
            CreatedAtUtc: entity.CreatedAtUtc);
}
