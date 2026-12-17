using System.Globalization;
using System.Text;

namespace ZeroCoolVenue.Shared.UI.Features.Theming;

public static class ThemeCssBuilder
{
    public static string BuildShellStyle(TenantThemeSnapshot? theme)
    {
        if (theme is null)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(384);
        AppendToken(builder, "--brand-primary", theme.PrimaryColor);
        AppendToken(builder, "--brand-secondary", theme.SecondaryColor);
        AppendToken(builder, "--brand-accent", theme.AccentColor);
        AppendToken(builder, "--brand-text", theme.TextColor);
        AppendToken(builder, "--surface-warm", theme.SurfaceWarmColor);
        AppendToken(builder, "--brand-error", theme.ErrorColor);
        AppendToken(builder, "--font-heading", theme.HeadingFont);
        AppendToken(builder, "--font-body", theme.BodyFont);
        AppendToken(builder, "--btn-radius", ResolveButtonRadius(theme.ButtonShape));
        AppendToken(builder, "--hero-overlay-opacity", theme.HeroOverlayOpacity.ToString("0.##", CultureInfo.InvariantCulture));
        AppendToken(builder, "--tour-banner-overlay-opacity", theme.TourBannerOverlayOpacity.ToString("0.##", CultureInfo.InvariantCulture));

        AppendOptionalToken(builder, "--section-film-bg", theme.FilmSectionBg);
        AppendOptionalToken(builder, "--section-about-bg", theme.AboutSectionBg);
        AppendOptionalToken(builder, "--section-experiences-bg", theme.ExperiencesSectionBg);
        AppendOptionalToken(builder, "--section-gallery-bg", theme.GallerySectionBg);
        AppendOptionalToken(builder, "--section-footer-bg", theme.FooterBg);

        return builder.ToString().TrimEnd();
    }

    public static string ResolveButtonRadius(string? buttonShape)
    {
        if (string.IsNullOrWhiteSpace(buttonShape))
        {
            return "999px";
        }

        return buttonShape.Trim().ToLowerInvariant() switch
        {
            ButtonShapes.Rounded => "12px",
            ButtonShapes.Square => "2px",
            _ => "999px"
        };
    }

    public static string BuildGoogleMapsUrl(string? addressLine, string? cityStateZip)
    {
        var hasAddress = !string.IsNullOrWhiteSpace(addressLine);
        var hasCity = !string.IsNullOrWhiteSpace(cityStateZip);

        if (!hasAddress && !hasCity)
        {
            return string.Empty;
        }

        var query = hasAddress && hasCity
            ? $"{addressLine!.Trim()}, {cityStateZip!.Trim()}"
            : (hasAddress ? addressLine!.Trim() : cityStateZip!.Trim());

        return $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(query)}";
    }

    public static string BuildTelHref(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return string.Empty;
        }

        var trimmed = phone.Trim();
        var builder = new StringBuilder(trimmed.Length);

        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (ch == '+' && builder.Length == 0)
            {
                builder.Append(ch);
            }
            else if (char.IsAsciiDigit(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.Length == 0 || (builder.Length == 1 && builder[0] == '+')
            ? string.Empty
            : $"tel:{builder}";
    }

    private static void AppendToken(StringBuilder builder, string name, string value)
    {
        builder.Append(name)
            .Append(": ")
            .Append(value)
            .Append("; ");
    }

    private static void AppendOptionalToken(StringBuilder builder, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            AppendToken(builder, name, value.Trim());
        }
    }
}
