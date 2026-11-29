namespace ZeroCoolVenue.Shared.UI.Features.Theming;

public sealed record TenantThemeSnapshot(
    string VenueName,
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string HeadingFont,
    string BodyFont);
