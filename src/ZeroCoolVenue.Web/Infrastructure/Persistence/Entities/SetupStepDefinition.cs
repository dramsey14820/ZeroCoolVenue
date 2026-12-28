using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class SetupStepDefinition
{
    public Guid Id { get; set; }
    public string StepKey { get; set; } = string.Empty;
    public string TitleKey { get; set; } = string.Empty;
    public string DescriptionKey { get; set; } = string.Empty;
    public int EstimatedMinutes { get; set; } = 5;
    public string Classification { get; set; } = SetupStepClassifications.Required;
    public int SortOrder { get; set; }
    public string DependencyFeature { get; set; } = SetupDependencyFeatures.None;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
