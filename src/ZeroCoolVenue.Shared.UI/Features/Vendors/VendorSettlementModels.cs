using System.Globalization;
using System.Text;

namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public sealed record UpdateFinalGuestCountRequest(
    int NewGuestCount,
    string? Reason = null);

public sealed record FinalCountLegAdjustmentDto(
    Guid LegId,
    string VendorName,
    string OfferingName,
    int OldSubtotalCents,
    int NewSubtotalCents,
    int DeltaCents,
    int EffectiveGuestCount,
    string? ExternalRefundId);

public sealed record FinalCountAdjustmentResponse(
    Guid ReservationId,
    int PreviousGuestCount,
    int NewGuestCount,
    int NetDeltaCents,
    int TotalRefundedCents,
    int AdditionalBalanceDueCents,
    string? BalanceCheckoutUrl,
    string ComplianceStatus,
    string? ComplianceSummary,
    IReadOnlyList<FinalCountLegAdjustmentDto> AdjustedLegs);

public sealed record SettlementLedgerEntryDto(
    Guid Id,
    Guid ReservationId,
    Guid VenueVendorId,
    Guid? ReservationVendorLegId,
    string EntryType,
    int AmountCents,
    string Description,
    bool IsPaid,
    DateTimeOffset? PaidAtUtc,
    Guid? MarkedPaidByUserId,
    string? PaymentReference,
    DateTimeOffset CreatedAtUtc);

public sealed record VendorEventSettlementRowDto(
    Guid ReservationId,
    DateOnly EventDate,
    string PackageName,
    string CustomerName,
    Guid VenueVendorId,
    string VendorName,
    string Category,
    int CollectedCents,
    int RefundsCents,
    int AdjustmentsCents,
    int NetOwedCents,
    int PaidCents,
    int UnpaidCents,
    bool IsFullyPaid,
    string? LatestPaymentReference,
    DateTimeOffset? LatestPaidAtUtc,
    IReadOnlyList<SettlementLedgerEntryDto> Entries);

public sealed record SettlementSummaryResponse(
    int TotalCollectedCents,
    int TotalRefundsCents,
    int TotalAdjustmentsCents,
    int TotalNetOwedCents,
    int TotalPaidCents,
    int TotalUnpaidCents,
    IReadOnlyList<VendorEventSettlementRowDto> Rows);

public sealed record MarkSettlementPaidRequest(
    Guid ReservationId,
    Guid VenueVendorId,
    bool IsPaid,
    string? PaymentReference = null);

public sealed record EventDayVendorRosterItemDto(
    Guid LegId,
    Guid VenueVendorId,
    string VendorName,
    string Category,
    string? ContactName,
    string? ContactEmail,
    string? ContactPhone,
    string OfferingName,
    int Quantity,
    int? GuestCountSnapshot,
    decimal? DurationHoursSnapshot,
    string LegStatus,
    string? LoadInNotes,
    string? AssignedRosterPersonName,
    string? AssignedLicenseNumber,
    DateOnly? AssignedLicenseExpiresOn,
    string DocumentStatusSummary,
    bool HasComplianceIssues,
    TimeOnly? ArrivalLocal = null,
    TimeOnly? SetupReadyLocal = null,
    TimeOnly? TeardownStartLocal = null,
    TimeOnly? DepartureLocal = null);

public sealed record EventDayRosterDto(
    Guid ReservationId,
    DateOnly EventDate,
    string PackageName,
    string CustomerName,
    int? GuestCount,
    decimal? EventDurationHours,
    string ComplianceStatus,
    IReadOnlyList<EventDayVendorRosterItemDto> Vendors);

public sealed record FinalCountReminderSweepResult(
    int RemindersSent,
    int UpcomingReservationsInspected);

public static class SettlementCsvFormatter
{
    public static string BuildCsv(IReadOnlyList<VendorEventSettlementRowDto> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var sb = new StringBuilder();
        sb.AppendLine("EventDate,Package,Customer,Vendor,Category,CollectedUSD,RefundsUSD,AdjustmentsUSD,NetOwedUSD,PaidStatus,PaymentReference,PaidAtUtc");

        foreach (var row in rows)
        {
            sb.Append(EscapeCell(row.EventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeCell(row.PackageName)).Append(',');
            sb.Append(EscapeCell(row.CustomerName)).Append(',');
            sb.Append(EscapeCell(row.VendorName)).Append(',');
            sb.Append(EscapeCell(row.Category)).Append(',');
            sb.Append(FormatDecimal(row.CollectedCents)).Append(',');
            sb.Append(FormatDecimal(row.RefundsCents)).Append(',');
            sb.Append(FormatDecimal(row.AdjustmentsCents)).Append(',');
            sb.Append(FormatDecimal(row.NetOwedCents)).Append(',');
            sb.Append(row.IsFullyPaid ? "Paid" : "Unpaid").Append(',');
            sb.Append(EscapeCell(row.LatestPaymentReference ?? string.Empty)).Append(',');
            sb.AppendLine(EscapeCell(row.LatestPaidAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty));
        }

        return sb.ToString();
    }

    private static string FormatDecimal(int cents) =>
        (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// RFC 4180 CSV escaping with spreadsheet formula-injection neutralization.
    /// </summary>
    public static string EscapeCell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            text = "'" + text;
        }

        if (text.IndexOfAny([',', '"', '\r', '\n']) >= 0)
        {
            return $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return text;
    }
}

public interface IVendorSettlementService
{
    Task<VendorResult<FinalCountAdjustmentResponse>> AdjustFinalGuestCountAsCustomerAsync(
        Guid reservationId,
        UpdateFinalGuestCountRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<FinalCountAdjustmentResponse>> AdjustFinalGuestCountAsAdminAsync(
        Guid reservationId,
        UpdateFinalGuestCountRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<SettlementSummaryResponse>> GetSettlementSummaryAsync(
        Guid? reservationId = null,
        Guid? venueVendorId = null,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorEventSettlementRowDto>> MarkSettlementPaidAsync(
        MarkSettlementPaidRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<string>> ExportSettlementCsvAsync(
        Guid? reservationId = null,
        Guid? venueVendorId = null,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<EventDayRosterDto>>> GetEventDayRostersAsync(
        Guid? reservationId = null,
        CancellationToken cancellationToken = default);

    Task<VendorResult<FinalCountReminderSweepResult>> SendFinalCountDeadlineRemindersAsync(
        CancellationToken cancellationToken = default);
}
