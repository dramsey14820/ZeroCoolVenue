namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public sealed record VendorLegDecisionRequest(
    bool Accept,
    string? Reason = null,
    Guid? AssignedRosterPersonId = null);

public sealed record VendorLegTokenDecisionRequest(
    string Token,
    bool Accept,
    string? Reason = null,
    Guid? AssignedRosterPersonId = null);

public sealed record VendorLegTokenPreviewResponse(
    Guid LegId,
    string VenueName,
    string VendorName,
    string OfferingName,
    string Category,
    DateOnly EventDate,
    int? GuestCount,
    decimal? EventDurationHours,
    int Quantity,
    int SubtotalCents,
    string LegStatus,
    DateTimeOffset HoldExpiresAtUtc);

public sealed record VendorLegDecisionResponse(
    Guid LegId,
    Guid ReservationId,
    string LegStatus,
    bool AlreadyProcessed,
    int RefundedCents,
    string? ExternalRefundId,
    string ReservationComplianceStatus,
    string? ComplianceSummary,
    DateTimeOffset? RespondedAtUtc);

public sealed record CustomerCancelLegRequest(string? Reason = null);

public sealed record CreateSubstituteLegRequest(
    Guid ReplacementOfferingId,
    int Quantity = 1,
    string? Reason = null);

public sealed record VendorHoldExpirySweepResult(
    int ExpiredCount,
    int RefundedCount);

public interface IVendorBookingRequestService
{
    Task<VendorResult<int>> NotifyPendingLegsForReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorLegDecisionResponse>> RespondToLegAsVendorAsync(
        Guid legId,
        VendorLegDecisionRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorLegTokenPreviewResponse>> PreviewLegResponseTokenAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorLegDecisionResponse>> RespondToLegByTokenAsync(
        VendorLegTokenDecisionRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorHoldExpirySweepResult>> ExpireOverdueLegsForCurrentTenantAsync(
        CancellationToken cancellationToken = default);

    Task<VendorHoldExpirySweepResult> ExpireAllTenantsOverdueLegsAsync(
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorLegDecisionResponse>> CancelLegAsCustomerAsync(
        Guid legId,
        CustomerCancelLegRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<ReservationVendorLegDto>> CreateSubstituteLegAsAdminAsync(
        Guid failedLegId,
        CreateSubstituteLegRequest request,
        CancellationToken cancellationToken = default);
}
