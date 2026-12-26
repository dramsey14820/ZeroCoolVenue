namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class UiStringTranslation
{
    public Guid Id { get; set; }
    public string CultureCode { get; set; } = string.Empty;
    public string StringKey { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
