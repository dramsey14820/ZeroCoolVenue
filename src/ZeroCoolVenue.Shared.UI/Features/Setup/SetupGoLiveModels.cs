namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public static class SetupGoLiveWarningCategories
{
    public const string Contract = "Contract";
    public const string Vendors = "Vendors";
    public const string Translations = "Translations";
    public const string Placeholders = "Placeholders";
    public const string RecommendedSteps = "RecommendedSteps";
    public const string PaymentsMode = "PaymentsMode";
}

public sealed record SetupGoLivePreviewLinkDto(
    string CultureCode,
    string LanguageName,
    string UrlPrefix,
    string PreviewPath,
    bool IsDefault,
    bool IsRtl);

public sealed record SetupGoLiveBlockerDto(
    string StepKey,
    string Title,
    string Reason,
    string RouteHref);

public sealed record SetupGoLiveWarningDto(
    string Category,
    string Severity,
    string Title,
    string Detail,
    string? RouteHref);

public sealed record SetupGoLiveReviewHistoryItemDto(
    Guid Id,
    Guid TenantId,
    string Decision,
    string GateModeApplied,
    Guid? RequestedByUserId,
    DateTimeOffset RequestedAtUtc,
    Guid? DecidedByUserId,
    DateTimeOffset? DecidedAtUtc,
    string? Note,
    int ProgressPercentAtSubmission,
    int WarningCountAtSubmission);

public sealed record SetupGoLiveOverviewDto(
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string SetupState,
    bool IsSitePublished,
    DateTimeOffset? SitePublishedAtUtc,
    DateTimeOffset? GoLiveAtUtc,
    int ProgressPercent,
    int CompletedApplicableCount,
    int TotalApplicableCount,
    string EffectiveGateMode,
    string? TenantGateModeOverride,
    string PlatformDefaultGateMode,
    bool RequiresPlatformReviewOnNextGoLive,
    bool IsOwner,
    bool CanEdit,
    bool CanRequestGoLive,
    bool HasPendingReview,
    string? CannotRequestReason,
    bool ContractDeferred,
    int PendingVendorCount,
    int TranslationNeededCount,
    int PlaceholderWarningCount,
    int RemainingRecommendedCount,
    IReadOnlyList<SetupGoLiveBlockerDto> Blockers,
    IReadOnlyList<SetupGoLiveWarningDto> Warnings,
    IReadOnlyList<SetupGoLivePreviewLinkDto> PreviewLinks,
    SetupGoLiveReviewHistoryItemDto? LatestReview,
    IReadOnlyList<SetupGoLiveReviewHistoryItemDto> ReviewHistory);

public sealed record RequestGoLiveRequest(string? SubmissionNote = null);

public sealed record RequestGoLiveResponse(
    bool WentLiveImmediately,
    string SetupState,
    string EffectiveGateMode,
    SetupGoLiveReviewHistoryItemDto Review,
    SetupGoLiveOverviewDto Overview);

public sealed record PlatformGoLiveQueueItemDto(
    Guid ReviewId,
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string? PrimaryHostName,
    string PreviewUrl,
    string SetupState,
    bool IsSitePublished,
    string Decision,
    string GateModeApplied,
    string? TenantGateModeOverride,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset? DecidedAtUtc,
    string? Note,
    int ProgressPercent,
    int WarningCount,
    bool ContractDeferred,
    int PendingVendorCount,
    int TranslationNeededCount,
    int PlaceholderWarningCount,
    IReadOnlyList<SetupGoLiveWarningDto> WarningsSnapshot);

public sealed record PlatformGoLiveQueueResponse(
    string PlatformDefaultGateMode,
    int PendingCount,
    int ChangesRequestedCount,
    int ApprovedCount,
    IReadOnlyList<PlatformGoLiveQueueItemDto> PendingReviews,
    IReadOnlyList<PlatformGoLiveQueueItemDto> RecentDecisions);

public sealed record DecideGoLiveReviewRequest(string? Note = null);

public sealed record UpdateVenueGoLiveGateModeRequest(string? GateModeOverride);

public interface ISetupGoLiveService
{
    Task<SetupResult<SetupGoLiveOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<RequestGoLiveResponse>> RequestGoLiveAsync(
        RequestGoLiveRequest? request = null,
        CancellationToken cancellationToken = default);
}

public interface IPlatformGoLiveReviewService
{
    Task<SetupResult<PlatformGoLiveQueueResponse>> GetReviewQueueAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<PlatformGoLiveQueueItemDto>> ApproveReviewAsync(
        Guid reviewId,
        DecideGoLiveReviewRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<PlatformGoLiveQueueItemDto>> RequestChangesAsync(
        Guid reviewId,
        DecideGoLiveReviewRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<string>> UpdateTenantGateModeOverrideAsync(
        Guid tenantId,
        UpdateVenueGoLiveGateModeRequest request,
        CancellationToken cancellationToken = default);
}
