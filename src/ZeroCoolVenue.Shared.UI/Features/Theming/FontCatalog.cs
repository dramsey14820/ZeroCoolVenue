namespace ZeroCoolVenue.Shared.UI.Features.Theming;

public sealed record FontOption(string Label, string CssValue, string Category);

/// <summary>
/// Curated font stacks limited to the families already loaded by the web host (<c>App.razor</c>).
/// Every <see cref="FontOption.CssValue"/> must satisfy the server-side font-family pattern
/// <c>^[A-Za-z0-9 ,'"\-]+$</c>.
/// </summary>
public static class FontCatalog
{
    public const string SerifCategory = "Serif";
    public const string SansSerifCategory = "Sans-serif";

    public const string CormorantGaramond = "\"Cormorant Garamond\", Georgia, serif";
    public const string PlayfairDisplay = "\"Playfair Display\", Georgia, serif";
    public const string Lora = "\"Lora\", Georgia, serif";
    public const string Georgia = "Georgia, \"Times New Roman\", serif";

    public const string Inter = "\"Inter\", \"Segoe UI\", sans-serif";
    public const string PlusJakartaSans = "\"Plus Jakarta Sans\", \"Segoe UI\", sans-serif";
    public const string DmSans = "\"DM Sans\", \"Segoe UI\", sans-serif";
    public const string SegoeUi = "\"Segoe UI\", Arial, sans-serif";

    public static IReadOnlyList<FontOption> All { get; } =
    [
        new("Cormorant Garamond", CormorantGaramond, SerifCategory),
        new("Playfair Display", PlayfairDisplay, SerifCategory),
        new("Lora", Lora, SerifCategory),
        new("Georgia", Georgia, SerifCategory),
        new("Inter", Inter, SansSerifCategory),
        new("Plus Jakarta Sans", PlusJakartaSans, SansSerifCategory),
        new("DM Sans", DmSans, SansSerifCategory),
        new("Segoe UI (System)", SegoeUi, SansSerifCategory)
    ];

    public static IReadOnlyList<string> Categories { get; } = [SerifCategory, SansSerifCategory];

    public static IEnumerable<FontOption> InCategory(string category) =>
        All.Where(f => string.Equals(f.Category, category, StringComparison.Ordinal));

    /// <summary>True when the value's primary family name matches a catalog entry.</summary>
    public static bool IsInCatalog(string? current) => FindByPrimaryFamily(current) is not null;

    /// <summary>
    /// Returns the catalog <see cref="FontOption.CssValue"/> when the primary family matches
    /// (so legacy values such as <c>'Cormorant Garamond', serif</c> display as selected); otherwise
    /// returns the trimmed current value so it can be preserved as a "Current" option.
    /// </summary>
    public static string ResolveSelectedValue(string? current)
    {
        var match = FindByPrimaryFamily(current);
        return match?.CssValue ?? (current ?? string.Empty).Trim();
    }

    private static FontOption? FindByPrimaryFamily(string? value)
    {
        var family = ExtractPrimaryFamily(value);
        if (family.Length == 0)
        {
            return null;
        }

        return All.FirstOrDefault(f =>
            string.Equals(ExtractPrimaryFamily(f.CssValue), family, StringComparison.OrdinalIgnoreCase));
    }

    internal static string ExtractPrimaryFamily(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var first = value.Split(',', 2)[0];
        return first.Trim().Trim('"', '\'').Trim();
    }
}
