namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public sealed record SetupResult<T>(
    bool Succeeded,
    int StatusCode,
    T? Value,
    string? ErrorMessage);

public static class SetupResult
{
    public static SetupResult<T> Ok<T>(T value, int statusCode = 200) =>
        new(true, statusCode, value, null);

    public static SetupResult<T> Fail<T>(int statusCode, string errorMessage) =>
        new(false, statusCode, default, errorMessage);
}

public sealed record SetupStepItemDto(
    string StepKey,
    string Title,
    string Description,
    string Classification,
    string Status,
    int EstimatedMinutes,
    int SortOrder,
    string DependencyFeature,
    string? CompletionSource,
    DateTimeOffset? CompletedAtUtc,
    string? BlockedReason,
    string RouteHref,
    string ActionLabel,
    bool CanSkip,
    bool IsOwnerOnlyCommit,
    bool CountsTowardProgress,
    string? SummaryNote);

public sealed record SetupChecklistSummaryDto(
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string State,
    bool IsSitePublished,
    int ProgressPercent,
    int CompletedApplicableCount,
    int TotalApplicableCount,
    int RequiredRemainingCount,
    int RecommendedRemainingCount,
    bool CanRequestGoLive,
    bool IsOwner,
    bool CanEdit,
    bool HasActiveDoneForYou,
    string EffectiveGoLiveGateMode,
    string? RecommendedNextStepKey,
    string? RecommendedNextStepTitle,
    string? RecommendedNextStepRoute,
    DateTimeOffset? LastActivityAtUtc,
    DateTimeOffset? GoLiveAtUtc,
    IReadOnlyList<SetupStepItemDto> Steps);

public sealed record SetupResumeInfoDto(
    bool ShouldLandOnSetup,
    string State,
    int ProgressPercent,
    string? NextStepKey,
    string? NextStepTitle,
    string NextStepRoute);

public sealed record SkipSetupStepRequest(string? Note = null);

public interface ISetupChecklistService
{
    Task<SetupResult<SetupChecklistSummaryDto>> GetChecklistAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupChecklistSummaryDto>> SkipRecommendedStepAsync(
        string stepKey,
        SkipSetupStepRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupChecklistSummaryDto>> UnskipStepAsync(
        string stepKey,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupResumeInfoDto>> GetResumeInfoAsync(
        CancellationToken cancellationToken = default);
}

public sealed record SetupStepMetadata(
    string StepKey,
    string Title,
    string Description,
    string RouteHref,
    string ActionLabel,
    bool IsOwnerOnlyCommit);

public static class SetupStepCatalog
{
    private static readonly Dictionary<string, SetupStepMetadata> Entries = new(StringComparer.Ordinal)
    {
        [SetupStepKeys.VenueBasics] = new(
            SetupStepKeys.VenueBasics,
            "Venue Basics",
            "Confirm your venue name, contact details, street address, and timezone.",
            "/admin/setup/basics",
            "Edit Venue Basics",
            IsOwnerOnlyCommit: false),
        [SetupStepKeys.StartingDesign] = new(
            SetupStepKeys.StartingDesign,
            "Starting Design & Colors",
            "Pick your brand colors and typography or start cleanly from the default theme.",
            "/admin/setup/design",
            "Customize Design",
            IsOwnerOnlyCommit: false),
        [SetupStepKeys.PhotosHero] = new(
            SetupStepKeys.PhotosHero,
            "Main Hero Photo",
            "Upload your main venue photo (or confirm a starter photo) for the top of your site.",
            "/admin/setup/photos",
            "Add Hero Photo",
            IsOwnerOnlyCommit: false),
        [SetupStepKeys.PhotosGallery] = new(
            SetupStepKeys.PhotosGallery,
            "Photo Gallery",
            "Add at least 5 real photos showcasing your spaces and past events.",
            "/admin/setup/photos",
            "Upload Gallery Photos",
            IsOwnerOnlyCommit: false),
        [SetupStepKeys.PhotosLogo] = new(
            SetupStepKeys.PhotosLogo,
            "Venue Logo",
            "Upload an optional logo image to display in your storefront header.",
            "/admin/setup/photos",
            "Upload Logo",
            IsOwnerOnlyCommit: false),
        [SetupStepKeys.Packages] = new(
            SetupStepKeys.Packages,
            "Packages & Pricing",
            "Create at least one real, bookable event package with clear pricing.",
            "/admin/setup/packages",
            "Configure Packages",
            IsOwnerOnlyCommit: false),
        [SetupStepKeys.AddOns] = new(
            SetupStepKeys.AddOns,
            "Optional Extras & Add-Ons",
            "List venue-owned extras like linens, tables, lighting, or extra hours.",
            "/admin/setup/packages",
            "Manage Extras",
            IsOwnerOnlyCommit: false),
        [SetupStepKeys.Contract] = new(
            SetupStepKeys.Contract,
            "Rental Contract Template",
            "Upload your venue rental agreement PDF/DOCX, or defer this step until after launch.",
            "/admin/setup/contract",
            "Review Contract Step",
            IsOwnerOnlyCommit: true),
        [SetupStepKeys.Vendors] = new(
            SetupStepKeys.Vendors,
            "Preferred Vendors",
            "Invite trusted caterers, photographers, or DJs—or note that you don't use outside vendors.",
            "/admin/setup/vendors",
            "Manage Vendors",
            IsOwnerOnlyCommit: true),
        [SetupStepKeys.Languages] = new(
            SetupStepKeys.Languages,
            "Site Languages",
            "Choose which languages visitors can browse your venue website in.",
            "/admin/setup/languages",
            "Configure Languages",
            IsOwnerOnlyCommit: false),
        [SetupStepKeys.Payments] = new(
            SetupStepKeys.Payments,
            "Connect Stripe Payments",
            "Connect your venue's Stripe account so 100% of customer deposits go directly to you.",
            "/admin/setup/payments",
            "Connect Stripe",
            IsOwnerOnlyCommit: true),
        [SetupStepKeys.ReviewGoLive] = new(
            SetupStepKeys.ReviewGoLive,
            "Preview & Request Go-Live",
            "Review your finished draft site and submit it to go live for public visitors.",
            "/admin/setup/go-live",
            "Preview & Go Live",
            IsOwnerOnlyCommit: true)
    };

    public static SetupStepMetadata GetMetadata(string stepKey)
    {
        if (!string.IsNullOrWhiteSpace(stepKey) && Entries.TryGetValue(stepKey, out var metadata))
        {
            return metadata;
        }

        var normalized = string.IsNullOrWhiteSpace(stepKey) ? "step" : stepKey.Trim();
        return new SetupStepMetadata(
            normalized,
            normalized,
            "Complete this setup step to prepare your venue for launch.",
            "/admin/setup",
            "Open Step",
            IsOwnerOnlyCommit: false);
    }
}
