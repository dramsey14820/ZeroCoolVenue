namespace ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

public sealed record VenueRollupRowDto(
    Guid TenantId,
    string Name,
    string Slug,
    string CityStateZip,
    string Role,
    int BookingCount,
    int ContractValueCents,
    int CollectedRevenueCents,
    string Currency);

public sealed record OwnerRollupReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    bool HasMultipleVenues,
    int CombinedBookingCount,
    int CombinedContractValueCents,
    int CombinedCollectedRevenueCents,
    string Currency,
    IReadOnlyList<VenueRollupRowDto> Venues);

public sealed record VenueBookingMetricInput(
    Guid ReservationId,
    DateOnly EventDate,
    string Status,
    int TotalContractCents);

public sealed record VenuePaymentMetricInput(
    Guid? ReservationId,
    string Status,
    int AmountCents,
    DateTimeOffset CreatedAtUtc);

public interface IOwnerRollupService
{
    Task<VenueAdminResult<VenueRollupRowDto>> GetCurrentVenueSummaryAsync(
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default);

    Task<VenueAdminResult<OwnerRollupReportDto>> GetOwnerRollupAsync(
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default);
}

public static class VenueReportingMetricsCalculator
{
    public const string CancelledReservationStatus = "Cancelled";
    public const string SucceededPaymentStatus = "Succeeded";

    public static (DateOnly FromDate, DateOnly ToDate, string? ErrorMessage) ResolveDateRange(
        DateOnly? fromDate,
        DateOnly? toDate,
        DateOnly todayUtc)
    {
        DateOnly resolvedFrom;
        DateOnly resolvedTo;

        if (!fromDate.HasValue && !toDate.HasValue)
        {
            resolvedFrom = new DateOnly(todayUtc.Year, 1, 1);
            resolvedTo = new DateOnly(todayUtc.Year, 12, 31);
        }
        else if (fromDate.HasValue && !toDate.HasValue)
        {
            resolvedFrom = fromDate.Value;
            resolvedTo = fromDate.Value.AddYears(1).AddDays(-1);
        }
        else if (!fromDate.HasValue && toDate.HasValue)
        {
            resolvedTo = toDate.Value;
            resolvedFrom = toDate.Value.AddYears(-1).AddDays(1);
        }
        else
        {
            resolvedFrom = fromDate!.Value;
            resolvedTo = toDate!.Value;
        }

        if (resolvedFrom > resolvedTo)
        {
            return (resolvedFrom, resolvedTo, "Start date (from) must be on or before end date (to).");
        }

        return (resolvedFrom, resolvedTo, null);
    }

    public static VenueRollupRowDto ComputeRow(
        Guid tenantId,
        string name,
        string slug,
        string cityStateZip,
        string role,
        IReadOnlyList<VenueBookingMetricInput> reservations,
        IReadOnlyList<VenuePaymentMetricInput> payments,
        DateOnly fromDate,
        DateOnly toDate,
        string currency = "usd")
    {
        ArgumentNullException.ThrowIfNull(reservations);
        ArgumentNullException.ThrowIfNull(payments);

        var reservationDateById = new Dictionary<Guid, DateOnly>(reservations.Count);
        var bookingCount = 0;
        var contractValueCents = 0;

        foreach (var reservation in reservations)
        {
            reservationDateById[reservation.ReservationId] = reservation.EventDate;

            if (string.Equals(reservation.Status, CancelledReservationStatus, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (reservation.EventDate >= fromDate && reservation.EventDate <= toDate)
            {
                bookingCount++;
                contractValueCents += reservation.TotalContractCents;
            }
        }

        var collectedRevenueCents = 0;
        foreach (var payment in payments)
        {
            if (!string.Equals(payment.Status, SucceededPaymentStatus, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var effectiveDate = payment.ReservationId.HasValue
                && reservationDateById.TryGetValue(payment.ReservationId.Value, out var eventDate)
                ? eventDate
                : DateOnly.FromDateTime(payment.CreatedAtUtc.UtcDateTime);

            if (effectiveDate >= fromDate && effectiveDate <= toDate)
            {
                collectedRevenueCents += payment.AmountCents;
            }
        }

        return new VenueRollupRowDto(
            TenantId: tenantId,
            Name: name,
            Slug: slug,
            CityStateZip: cityStateZip,
            Role: role,
            BookingCount: bookingCount,
            ContractValueCents: contractValueCents,
            CollectedRevenueCents: collectedRevenueCents,
            Currency: currency);
    }
}
