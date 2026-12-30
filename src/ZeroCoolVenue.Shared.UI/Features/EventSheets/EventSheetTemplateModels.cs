namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public static class EventSheetTemplateApplyModes
{
    public const string Append = "Append";
    public const string Replace = "Replace";

    public static readonly IReadOnlyList<string> All = [Append, Replace];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public sealed record EventSheetTemplateItemDto(
    Guid Id,
    string AnchorType,
    int OffsetMinutes,
    int DurationMinutes,
    string Title,
    string? TitleLocalizationKey,
    string Category,
    string DefaultOwnerType,
    bool IsExclusive,
    string Visibility,
    int SortOrder);

public sealed record EventSheetTemplateSummaryDto(
    Guid Id,
    bool IsPlatformSeed,
    string Name,
    string? NameLocalizationKey,
    string EventType,
    Guid? DefaultPackageId,
    string? DefaultLayoutNotes,
    int ItemCount,
    bool CanEdit,
    DateTimeOffset UpdatedAtUtc);

public sealed record EventSheetTemplateDetailDto(
    Guid Id,
    bool IsPlatformSeed,
    string Name,
    string? NameLocalizationKey,
    string EventType,
    Guid? DefaultPackageId,
    string? DefaultLayoutNotes,
    bool CanEdit,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<EventSheetTemplateItemDto> Items);

public sealed record UpsertEventSheetTemplateItemRequest(
    string AnchorType,
    int OffsetMinutes,
    int DurationMinutes,
    string Title,
    string Category,
    string DefaultOwnerType,
    bool IsExclusive,
    string Visibility,
    int SortOrder);

public sealed record UpsertEventSheetTemplateRequest(
    string Name,
    string EventType,
    Guid? DefaultPackageId,
    string? DefaultLayoutNotes,
    IReadOnlyList<UpsertEventSheetTemplateItemRequest> Items);

public sealed record CopyEventSheetTemplateRequest(string? NewName = null);

public sealed record ApplyEventSheetTemplateRequest(
    Guid TemplateId,
    TimeOnly? EventStartLocal = null,
    string Mode = EventSheetTemplateApplyModes.Append,
    bool ConfirmReplaceExistingItems = false);

public interface IEventSheetTemplateService
{
    Task<EventSheetResult<IReadOnlyList<EventSheetTemplateSummaryDto>>> GetTemplatesAsync(
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTemplateDetailDto>> GetTemplateAsync(
        Guid templateId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTemplateDetailDto>> CreateVenueTemplateAsync(
        UpsertEventSheetTemplateRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTemplateDetailDto>> UpdateVenueTemplateAsync(
        Guid templateId,
        UpsertEventSheetTemplateRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTemplateDetailDto>> CopyTemplateToVenueAsync(
        Guid sourceTemplateId,
        CopyEventSheetTemplateRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> DeleteVenueTemplateAsync(
        Guid templateId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetDetailDto>> ApplyTemplateToSheetAsync(
        Guid reservationId,
        ApplyEventSheetTemplateRequest request,
        CancellationToken cancellationToken = default);
}
