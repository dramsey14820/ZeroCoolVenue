using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public static class LocalizationSeeder
{
    private static readonly (string CultureCode, string? ParentCultureCode, string EnglishName, string NativeName, string UrlPrefix, bool IsDefault, int SortOrder)[] DefaultLanguages =
    [
        (LocalizationDefaults.DefaultCultureCode, null, "English (US)", "English", string.Empty, true, 0),
        ("es-US", null, "Spanish (US)", "Español", "es", false, 1),
        ("bn", null, "Bengali", "বাংলা", "bn", false, 2),
        ("ne", null, "Nepali", "नेपाली", "ne", false, 3)
    ];

    public static async Task SeedDefaultLanguagesAsync(
        AppDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var existingCodes = await dbContext.SupportedLanguages
            .AsNoTracking()
            .Select(l => l.CultureCode)
            .ToListAsync(cancellationToken);

        var existingSet = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);
        var now = timeProvider.GetUtcNow();
        var addedAny = false;

        foreach (var seed in DefaultLanguages)
        {
            if (existingSet.Contains(seed.CultureCode))
            {
                continue;
            }

            dbContext.SupportedLanguages.Add(new SupportedLanguage
            {
                Id = Guid.NewGuid(),
                CultureCode = seed.CultureCode,
                ParentCultureCode = seed.ParentCultureCode,
                EnglishName = seed.EnglishName,
                NativeName = seed.NativeName,
                UrlPrefix = seed.UrlPrefix,
                IsDefault = seed.IsDefault,
                IsActive = true,
                SortOrder = seed.SortOrder,
                CreatedAtUtc = now
            });
            existingSet.Add(seed.CultureCode);
            addedAny = true;
        }

        if (addedAny)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
