namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public static class AdminAssistAuditActions
{
    public const string Started = "AdminAssistStarted";
    public const string Ended = "AdminAssistEnded";
}

public static class DoneForYouStatusHelper
{
    public static bool IsActive(string? status) =>
        string.Equals(status, DoneForYouStatuses.Requested, StringComparison.Ordinal)
        || string.Equals(status, DoneForYouStatuses.Quoted, StringComparison.Ordinal)
        || string.Equals(status, DoneForYouStatuses.AcceptedPaid, StringComparison.Ordinal)
        || string.Equals(status, DoneForYouStatuses.InProgress, StringComparison.Ordinal);

    public static bool CanOwnerWithdraw(string? status) =>
        string.Equals(status, DoneForYouStatuses.Requested, StringComparison.Ordinal)
        || string.Equals(status, DoneForYouStatuses.Quoted, StringComparison.Ordinal);
}

public sealed record SetupDoneForYouStepOptionDto(
    string StepKey,
    string Title,
    string Classification);

public sealed record DoneForYouRequestDto(
    Guid Id,
    Guid TenantId,
    string Scope,
    IReadOnlyList<string> StepKeys,
    string ContactPreference,
    string ContactValue,
    string Status,
    bool IsActive,
    int? QuoteAmountCents,
    string? QuoteNote,
    string? PlatformNotes,
    Guid? RequestedByUserId,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record SetupAuditEntryDto(
    Guid Id,
    Guid? ActorUserId,
    string ActorRole,
    bool IsAdminAssist,
    string Action,
    string TargetType,
    string? TargetKey,
    string Summary,
    DateTimeOffset CreatedAtUtc);

public sealed record SetupDoneForYouOverviewDto(
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    bool DoneForYouEnabled,
    int? DisplayPriceCents,
    bool HasActiveDoneForYou,
    bool IsOwner,
    bool CanEdit,
    bool CanSubmitRequest,
    string? CannotSubmitReason,
    DoneForYouRequestDto? ActiveRequest,
    IReadOnlyList<DoneForYouRequestDto> RequestHistory,
    IReadOnlyList<SetupDoneForYouStepOptionDto> AvailableSteps,
    IReadOnlyList<SetupAuditEntryDto> RecentAuditEntries);

public sealed record CreateDoneForYouRequest(
    string Scope,
    IReadOnlyList<string>? StepKeys,
    string ContactPreference,
    string ContactValue,
    string? Notes = null);

public sealed record PlatformDoneForYouQueueItemDto(
    Guid Id,
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string SetupState,
    string Scope,
    IReadOnlyList<string> StepKeys,
    string ContactPreference,
    string ContactValue,
    string Status,
    bool IsActive,
    int? QuoteAmountCents,
    string? QuoteNote,
    string? PlatformNotes,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string AdminSetupUrl,
    bool HasActiveAssistSession);

public sealed record PlatformDoneForYouQueueResponse(
    bool DoneForYouEnabled,
    int? DisplayPriceCents,
    int ActiveCount,
    int QuotedCount,
    int InProgressCount,
    int CompletedCount,
    IReadOnlyList<PlatformDoneForYouQueueItemDto> ActiveRequests,
    IReadOnlyList<PlatformDoneForYouQueueItemDto> ClosedRequests,
    IReadOnlyList<AdminAssistSessionDto> ActiveAssistSessions);

public sealed record UpdateDoneForYouRequest(
    string Status,
    int? QuoteAmountCents = null,
    string? QuoteNote = null,
    string? PlatformNotes = null);

public sealed record AdminAssistSessionDto(
    string SessionId,
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    Guid AdminUserId,
    string AdminName,
    string? AdminEmail,
    string? Reason,
    Guid? DoneForYouRequestId,
    DateTimeOffset StartedAtUtc,
    string AdminSetupUrl);

public sealed record AdminAssistBannerStateDto(
    bool IsPlatformAdministrator,
    bool HasActiveSession,
    AdminAssistSessionDto? ActiveSession,
    Guid? CurrentTenantId,
    string? CurrentVenueName,
    string? CurrentVenueSlug);

public sealed record StartAdminAssistRequest(
    string? Reason = null,
    Guid? DoneForYouRequestId = null);

public sealed record EndAdminAssistRequest(
    string? SummaryNote = null);

public interface ISetupDoneForYouService
{
    Task<SetupResult<SetupDoneForYouOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<DoneForYouRequestDto>> CreateRequestAsync(
        CreateDoneForYouRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<DoneForYouRequestDto>> WithdrawRequestAsync(
        Guid requestId,
        CancellationToken cancellationToken = default);
}

public interface IPlatformDoneForYouService
{
    Task<SetupResult<PlatformDoneForYouQueueResponse>> GetQueueAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<PlatformDoneForYouQueueItemDto>> UpdateRequestAsync(
        Guid requestId,
        UpdateDoneForYouRequest request,
        CancellationToken cancellationToken = default);
}

public interface IAdminAssistService
{
    Task<SetupResult<AdminAssistBannerStateDto>> GetCurrentVenueAssistStatusAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<AdminAssistSessionDto>> StartAssistSessionAsync(
        Guid tenantId,
        StartAdminAssistRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<bool>> EndAssistSessionAsync(
        Guid tenantId,
        EndAdminAssistRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<IReadOnlyList<AdminAssistSessionDto>>> GetActiveAdminSessionsAsync(
        CancellationToken cancellationToken = default);
}
