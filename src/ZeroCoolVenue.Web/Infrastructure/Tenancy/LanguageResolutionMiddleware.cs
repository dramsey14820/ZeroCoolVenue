using System.Globalization;
using ZeroCoolVenue.Shared.UI.Features.Localization;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed class LanguageResolutionMiddleware
{
    private readonly RequestDelegate _next;

    public LanguageResolutionMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITenantContext tenantContext,
        ILocalizationService localizationService,
        ILanguageContext languageContext,
        IUiStringLocalizer? uiStringLocalizer = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(languageContext);

        var path = context.Request.Path;
        if (tenantContext.IsPlatformRoot
            || !tenantContext.IsResolved
            || !tenantContext.TenantId.HasValue
            || ShouldBypassLanguageResolution(path))
        {
            await _next(context);
            return;
        }

        IReadOnlyList<SupportedLanguageDto> enabledLanguages;
        var enabledResult = await localizationService.GetTenantEnabledLanguagesAsync(
            tenantContext.TenantId.Value,
            context.RequestAborted);

        if (enabledResult.Succeeded && enabledResult.Value is { Count: > 0 })
        {
            enabledLanguages = enabledResult.Value;
        }
        else
        {
            enabledLanguages = [LanguageContext.DefaultEnglishLanguage];
        }

        var defaultLanguage = enabledLanguages.FirstOrDefault(l => l.IsDefault)
            ?? enabledLanguages.FirstOrDefault(l =>
                string.Equals(l.CultureCode, LocalizationDefaults.DefaultCultureCode, StringComparison.OrdinalIgnoreCase))
            ?? LanguageContext.DefaultEnglishLanguage;

        if (path.StartsWithSegments("/api/storefront", StringComparison.OrdinalIgnoreCase))
        {
            var requestedLang = context.Request.Query["lang"].FirstOrDefault();
            var apiLanguage = ResolveRequestedApiLanguage(requestedLang, enabledLanguages) ?? defaultLanguage;
            languageContext.SetLanguage(apiLanguage, enabledLanguages, isInvalidLanguagePrefix: false);
            ApplyThreadCulture(apiLanguage.CultureCode);
            if (uiStringLocalizer is not null)
            {
                await uiStringLocalizer.PreloadAsync(context.RequestAborted);
            }

            await _next(context);
            return;
        }

        var rawPath = path.HasValue ? path.Value! : "/";
        var parsed = LocalizationPathHelper.ParsePath(rawPath, enabledLanguages);
        var isInvalidPrefix = !parsed.HasPrefix && IsMultiSegmentPublicPath(rawPath);

        languageContext.SetLanguage(parsed.Language, enabledLanguages, isInvalidLanguagePrefix: isInvalidPrefix);
        ApplyThreadCulture(parsed.Language.CultureCode);

        if (uiStringLocalizer is not null)
        {
            await uiStringLocalizer.PreloadAsync(context.RequestAborted);
        }

        if (isInvalidPrefix)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }

        await _next(context);
    }

    internal static void ApplyThreadCulture(string cultureCode)
    {
        if (string.IsNullOrWhiteSpace(cultureCode))
        {
            return;
        }

        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureCode);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }
        catch (CultureNotFoundException)
        {
            var fallback = CultureInfo.GetCultureInfo(LocalizationDefaults.DefaultCultureCode);
            CultureInfo.CurrentCulture = fallback;
            CultureInfo.CurrentUICulture = fallback;
        }
    }

    private static SupportedLanguageDto? ResolveRequestedApiLanguage(
        string? requestedLang,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages)
    {
        if (string.IsNullOrWhiteSpace(requestedLang))
        {
            return null;
        }

        var trimmed = requestedLang.Trim();
        return enabledLanguages.FirstOrDefault(l =>
            string.Equals(l.CultureCode, trimmed, StringComparison.OrdinalIgnoreCase)
            || (!l.IsDefault && string.Equals(l.UrlPrefix, trimmed, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsMultiSegmentPublicPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || LocalizationPathHelper.IsNonLocalizedAppPath(rawPath))
        {
            return false;
        }

        var trimmed = rawPath.Trim('/');
        if (trimmed.StartsWith("reviews/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return trimmed.Contains('/', StringComparison.Ordinal);
    }

    private static bool ShouldBypassLanguageResolution(PathString path) =>
        path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_content", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_blazor", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/css", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/uploads", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/superadmin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/portal", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/account", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/login", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/register", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/logout", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/access-denied", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/health", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/admin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/superadmin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/portal", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/payments", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/tours", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/pipeline", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/gallery", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/reviews", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/sitemap.xml", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/robots.txt", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/favicon.ico", StringComparison.OrdinalIgnoreCase)
        || (path.HasValue && path.Value.EndsWith(".styles.css", StringComparison.OrdinalIgnoreCase));
}
