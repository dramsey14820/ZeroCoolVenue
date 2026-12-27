using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.Localization;

public sealed class UiStringLocalizer : IUiStringLocalizer
{
    private const string SnapshotCacheKey = "ZeroCoolVenue:Localization:UiStringsSnapshot";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    private static readonly IReadOnlyList<SupportedLanguageDto> FallbackDefaultLanguages =
    [
        LanguageContext.DefaultEnglishLanguage,
        new(Guid.Empty, "es-US", null, "Spanish (US)", "Español", "es", false, true, 1),
        new(Guid.Empty, "bn", null, "Bengali", "বাংলা", "bn", false, true, 2),
        new(Guid.Empty, "ne", null, "Nepali", "नेपाली", "ne", false, true, 3)
    ];

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ILanguageContext _languageContext;
    private readonly IMemoryCache _memoryCache;
    private readonly TimeProvider _timeProvider;

    public UiStringLocalizer(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ILanguageContext languageContext,
        IMemoryCache memoryCache,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(languageContext);
        ArgumentNullException.ThrowIfNull(memoryCache);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _languageContext = languageContext;
        _memoryCache = memoryCache;
        _timeProvider = timeProvider;
    }

    public string this[string key] => Get(key);

    public string Get(string key, string? cultureCode = null)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        var targetCulture = string.IsNullOrWhiteSpace(cultureCode)
            ? _languageContext.CurrentCultureCode
            : cultureCode.Trim();

        var snapshot = GetCachedSnapshotOrDefault();
        var (value, _) = ResolveFromSnapshot(key, targetCulture, snapshot);
        return value;
    }

    public string Format(string key, params object[] args)
    {
        var template = Get(key);
        if (args is null || args.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public async Task PreloadAsync(CancellationToken cancellationToken = default)
    {
        if (_memoryCache.TryGetValue(SnapshotCacheKey, out UiStringsSnapshot? existing) && existing is not null)
        {
            return;
        }

        await LoadAndCacheSnapshotAsync(cancellationToken);
    }

    public async Task<LocalizationResult<IReadOnlyList<UiStringEntryDto>>> GetUiStringsForCultureAsync(
        string cultureCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cultureCode))
        {
            return LocalizationResult.Fail<IReadOnlyList<UiStringEntryDto>>(
                StatusCodes.Status400BadRequest,
                "Culture code is required.");
        }

        var snapshot = await LoadAndCacheSnapshotAsync(cancellationToken);
        var trimmedCulture = cultureCode.Trim();

        var allKeys = new HashSet<string>(UiStringDefaults.AllKeys, StringComparer.Ordinal);
        foreach (var cultureMap in snapshot.OverridesByCulture.Values)
        {
            foreach (var key in cultureMap.Keys)
            {
                allKeys.Add(key);
            }
        }

        snapshot.OverridesByCulture.TryGetValue(trimmedCulture, out var cultureOverrides);
        var entries = new List<UiStringEntryDto>(allKeys.Count);

        foreach (var key in allKeys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var englishDefault = UiStringDefaults.GetEnglishDefault(key);
            var builtIn = UiStringDefaults.TryGetBuiltIn(trimmedCulture, key, out var builtInVal)
                ? builtInVal
                : null;
            var overrideVal = cultureOverrides is not null && cultureOverrides.TryGetValue(key, out var ov)
                ? ov
                : null;
            var (effectiveVal, resolvedCulture) = ResolveFromSnapshot(key, trimmedCulture, snapshot);

            entries.Add(new UiStringEntryDto(
                Key: key,
                Category: UiStringDefaults.GetCategory(key),
                EnglishDefault: englishDefault,
                BuiltInValue: builtIn,
                OverrideValue: overrideVal,
                EffectiveValue: effectiveVal,
                ResolvedFromCulture: resolvedCulture));
        }

        return LocalizationResult.Ok<IReadOnlyList<UiStringEntryDto>>(entries);
    }

    public async Task<LocalizationResult<UiStringEntryDto>> UpsertUiStringAsync(
        UpsertUiStringRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.CultureCode))
        {
            return LocalizationResult.Fail<UiStringEntryDto>(
                StatusCodes.Status400BadRequest,
                "CultureCode is required.");
        }

        if (string.IsNullOrWhiteSpace(request.StringKey))
        {
            return LocalizationResult.Fail<UiStringEntryDto>(
                StatusCodes.Status400BadRequest,
                "StringKey is required.");
        }

        var trimmedCulture = request.CultureCode.Trim();
        var trimmedKey = request.StringKey.Trim();
        var normalizedValue = string.IsNullOrWhiteSpace(request.Value) ? null : request.Value.Trim();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var languages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var matchedLanguage = languages.FirstOrDefault(l =>
            string.Equals(l.CultureCode, trimmedCulture, StringComparison.OrdinalIgnoreCase));

        if (matchedLanguage is null)
        {
            return LocalizationResult.Fail<UiStringEntryDto>(
                StatusCodes.Status404NotFound,
                $"Supported language '{trimmedCulture}' not found.");
        }

        var canonicalCulture = matchedLanguage.CultureCode;
        var existingRows = await dbContext.UiStringTranslations
            .Where(t => t.StringKey == trimmedKey)
            .ToListAsync(cancellationToken);

        var existing = existingRows.FirstOrDefault(t =>
            string.Equals(t.CultureCode, canonicalCulture, StringComparison.OrdinalIgnoreCase));

        if (normalizedValue is null)
        {
            if (existing is not null)
            {
                dbContext.UiStringTranslations.Remove(existing);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }
        else if (existing is null)
        {
            dbContext.UiStringTranslations.Add(new UiStringTranslation
            {
                Id = Guid.NewGuid(),
                CultureCode = canonicalCulture,
                StringKey = trimmedKey,
                Value = normalizedValue,
                UpdatedAtUtc = _timeProvider.GetUtcNow()
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            existing.Value = normalizedValue;
            existing.UpdatedAtUtc = _timeProvider.GetUtcNow();
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        InvalidateCache();
        var snapshot = await LoadAndCacheSnapshotAsync(cancellationToken);
        var (effectiveVal, resolvedCulture) = ResolveFromSnapshot(trimmedKey, canonicalCulture, snapshot);
        var builtIn = UiStringDefaults.TryGetBuiltIn(canonicalCulture, trimmedKey, out var builtInVal)
            ? builtInVal
            : null;

        return LocalizationResult.Ok(new UiStringEntryDto(
            Key: trimmedKey,
            Category: UiStringDefaults.GetCategory(trimmedKey),
            EnglishDefault: UiStringDefaults.GetEnglishDefault(trimmedKey),
            BuiltInValue: builtIn,
            OverrideValue: normalizedValue,
            EffectiveValue: effectiveVal,
            ResolvedFromCulture: resolvedCulture));
    }

    public void InvalidateCache() => _memoryCache.Remove(SnapshotCacheKey);

    private UiStringsSnapshot GetCachedSnapshotOrDefault()
    {
        if (_memoryCache.TryGetValue(SnapshotCacheKey, out UiStringsSnapshot? cached) && cached is not null)
        {
            return cached;
        }

        var languages = _languageContext.EnabledLanguages.Count > 0
            ? _languageContext.EnabledLanguages
            : FallbackDefaultLanguages;

        return new UiStringsSnapshot(
            languages,
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase));
    }

    private async Task<UiStringsSnapshot> LoadAndCacheSnapshotAsync(CancellationToken cancellationToken)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var activeLanguages = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.CultureCode)
            .Select(l => new SupportedLanguageDto(
                l.Id,
                l.CultureCode,
                l.ParentCultureCode,
                l.EnglishName,
                l.NativeName,
                l.UrlPrefix,
                l.IsDefault,
                l.IsActive,
                l.SortOrder))
            .ToListAsync(cancellationToken);

        var rows = await dbContext.UiStringTranslations
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var overrides = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.CultureCode)
                || string.IsNullOrWhiteSpace(row.StringKey)
                || string.IsNullOrWhiteSpace(row.Value))
            {
                continue;
            }

            if (!overrides.TryGetValue(row.CultureCode, out var map))
            {
                map = new Dictionary<string, string>(StringComparer.Ordinal);
                overrides[row.CultureCode] = map;
            }

            map[row.StringKey] = row.Value.Trim();
        }

        var effectiveLanguages = activeLanguages.Count > 0
            ? (IReadOnlyList<SupportedLanguageDto>)activeLanguages
            : FallbackDefaultLanguages;

        var snapshot = new UiStringsSnapshot(effectiveLanguages, overrides);
        _memoryCache.Set(SnapshotCacheKey, snapshot, CacheDuration);
        return snapshot;
    }

    private static (string Value, string ResolvedFromCulture) ResolveFromSnapshot(
        string key,
        string targetCulture,
        UiStringsSnapshot snapshot)
    {
        var chain = LocalizationFallbackResolver.BuildChain(targetCulture, snapshot.ActiveLanguages);

        foreach (var culture in chain)
        {
            if (snapshot.OverridesByCulture.TryGetValue(culture, out var cultureOverrides)
                && cultureOverrides.TryGetValue(key, out var overrideVal)
                && !string.IsNullOrWhiteSpace(overrideVal))
            {
                return (overrideVal, culture);
            }

            if (UiStringDefaults.TryGetBuiltIn(culture, key, out var builtInVal))
            {
                return (builtInVal, culture);
            }
        }

        return (UiStringDefaults.GetEnglishDefault(key), LocalizationDefaults.DefaultCultureCode);
    }

    private sealed record UiStringsSnapshot(
        IReadOnlyList<SupportedLanguageDto> ActiveLanguages,
        Dictionary<string, Dictionary<string, string>> OverridesByCulture);
}
