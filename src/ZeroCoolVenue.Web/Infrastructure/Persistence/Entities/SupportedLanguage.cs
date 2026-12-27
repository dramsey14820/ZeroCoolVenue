namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class SupportedLanguage
{
    public Guid Id { get; set; }
    public string CultureCode { get; set; } = string.Empty;
    public string? ParentCultureCode { get; set; }
    public string EnglishName { get; set; } = string.Empty;
    public string NativeName { get; set; } = string.Empty;
    public string UrlPrefix { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
