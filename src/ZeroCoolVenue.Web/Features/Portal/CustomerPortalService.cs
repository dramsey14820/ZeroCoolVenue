using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Portal;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web.Features.Tours;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Portal;

public sealed class CustomerPortalService : ICustomerPortalService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly TenantBookingRules DefaultBookingRules = new(
        AllowedDaysOfWeek: [1, 2, 3, 4, 5, 6],
        StartHourLocal: 11,
        EndHourLocal: 19,
        SlotDurationMinutes: 60,
        MinLeadHours: 48);

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly ITourSlotEngine _slotEngine;
    private readonly ICalendarSyncService _calendarSyncService;
    private readonly IPaymentService _paymentService;
    private readonly TimeProvider _timeProvider;
    private readonly IEventSheetLifecycleService? _eventSheetLifecycleService;

    public CustomerPortalService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        ITourSlotEngine slotEngine,
        ICalendarSyncService calendarSyncService,
        IPaymentService paymentService,
        TimeProvider timeProvider,
        IEventSheetLifecycleService? eventSheetLifecycleService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(slotEngine);
        ArgumentNullException.ThrowIfNull(calendarSyncService);
        ArgumentNullException.ThrowIfNull(paymentService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _slotEngine = slotEngine;
        _calendarSyncService = calendarSyncService;
        _paymentService = paymentService;
        _timeProvider = timeProvider;
        _eventSheetLifecycleService = eventSheetLifecycleService;
    }

    public async Task<PortalResult<CustomerPortalOverviewResponse>> GetOverviewAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var context = await ResolveCustomerContextAsync(dbContext, cancellationToken);
        if (!context.Succeeded)
        {
            return PortalResult.Fail<CustomerPortalOverviewResponse>(context.StatusCode, context.ErrorMessage!);
        }

        var tenant = context.Tenant!;
        var customerId = context.CustomerUserId;
        var rules = DeserializeBookingRules(tenant.BookingRulesJson);
        var minCancelCutoffUtc = _timeProvider.GetUtcNow().AddHours(Math.Max(0, rules.MinLeadHours));

        var leads = await dbContext.Leads
            .AsNoTracking()
            .Where(l => l.CustomerUserId == customerId)
            .ToListAsync(cancellationToken);

        var tours = await dbContext.TourBookings
            .AsNoTracking()
            .Where(b => b.CustomerUserId == customerId)
            .ToListAsync(cancellationToken);

        var reservations = await dbContext.EventReservations
            .AsNoTracking()
            .Where(r => r.CustomerUserId == customerId)
            .OrderBy(r => r.EventDate)
            .ToListAsync(cancellationToken);

        var payments = await dbContext.Payments
            .AsNoTracking()
            .Where(p => p.CustomerUserId == customerId)
            .ToListAsync(cancellationToken);

        var spaces = await dbContext.VenueSpaces
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Name)
            .Select(s => new PortalSpaceOptionDto(s.Id, s.Name, s.CapacityMin, s.CapacityMax))
            .ToListAsync(cancellationToken);

        var packages = await dbContext.EventPackages
            .AsNoTracking()
            .Where(p => p.IsActive && !p.IsSample && !p.IsDraft)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .Select(p => new PortalPackageOptionDto(p.Id, p.Name, p.GuestTierLabel, p.PriceDisplay, p.PriceCents))
            .ToListAsync(cancellationToken);

        var overview = new CustomerPortalOverviewResponse(
            VenueName: tenant.Name,
            CustomerFullName: _currentUserService.FullName ?? _currentUserService.Email ?? "Guest",
            CustomerEmail: _currentUserService.Email ?? string.Empty,
            MinTourNoticeHours: Math.Max(0, rules.MinLeadHours),
            Requests: leads.OrderByDescending(l => l.CreatedAtUtc).Select(MapLead).ToList(),
            Tours: tours.OrderBy(t => t.TourStartUtc).Select(t => MapTour(t, tenant.TimeZoneId, minCancelCutoffUtc)).ToList(),
            Reservations: reservations.Select(MapReservation).ToList(),
            Payments: payments.OrderByDescending(p => p.CreatedAtUtc).Select(MapPayment).ToList(),
            AvailableSpaces: spaces,
            AvailablePackages: packages);

        return PortalResult.Ok(overview);
    }

    public async Task<PortalResult<CustomerLeadDto>> UpdateRequestAsync(
        Guid leadId,
        UpdateCustomerRequestInput request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var context = await ResolveCustomerContextAsync(dbContext, cancellationToken);
        if (!context.Succeeded)
        {
            return PortalResult.Fail<CustomerLeadDto>(context.StatusCode, context.ErrorMessage!);
        }

        if (!string.IsNullOrWhiteSpace(request.Notes) && request.Notes.Trim().Length > 2000)
        {
            return PortalResult.Fail<CustomerLeadDto>(
                StatusCodes.Status400BadRequest,
                "Notes must be 2000 characters or fewer.");
        }

        var lead = await dbContext.Leads
            .FirstOrDefaultAsync(l => l.Id == leadId && l.CustomerUserId == context.CustomerUserId, cancellationToken);

        if (lead is null)
        {
            return PortalResult.Fail<CustomerLeadDto>(StatusCodes.Status404NotFound, "Venue request not found.");
        }

        lead.EventType = NormalizeOptional(request.EventType, 80);
        lead.PreferredEventDate = request.PreferredEventDate;
        lead.GuestCountRange = NormalizeOptional(request.GuestCountRange, 60);
        lead.Notes = NormalizeOptional(request.Notes, 2000);

        await dbContext.SaveChangesAsync(cancellationToken);
        return PortalResult.Ok(MapLead(lead));
    }

    public async Task<PortalResult<CustomerTourDto>> CancelTourAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        Tenant tenant;
        TourBooking? booking;
        DateTimeOffset minCancelCutoffUtc;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var context = await ResolveCustomerContextAsync(dbContext, cancellationToken);
            if (!context.Succeeded)
            {
                return PortalResult.Fail<CustomerTourDto>(context.StatusCode, context.ErrorMessage!);
            }

            tenant = context.Tenant!;
            booking = await dbContext.TourBookings
                .FirstOrDefaultAsync(b => b.Id == bookingId && b.CustomerUserId == context.CustomerUserId, cancellationToken);

            if (booking is null)
            {
                return PortalResult.Fail<CustomerTourDto>(StatusCodes.Status404NotFound, "Tour booking not found.");
            }

            if (!string.Equals(booking.Status, TourBookingStatuses.Confirmed, StringComparison.Ordinal))
            {
                return PortalResult.Fail<CustomerTourDto>(
                    StatusCodes.Status409Conflict,
                    $"Only confirmed tour bookings can be cancelled (current status: {booking.Status}).");
            }

            var rules = DeserializeBookingRules(tenant.BookingRulesJson);
            var minLeadHours = Math.Max(0, rules.MinLeadHours);
            minCancelCutoffUtc = _timeProvider.GetUtcNow().AddHours(minLeadHours);

            if (booking.TourStartUtc < minCancelCutoffUtc)
            {
                return PortalResult.Fail<CustomerTourDto>(
                    StatusCodes.Status400BadRequest,
                    $"Tours cannot be cancelled within {minLeadHours} hours of the scheduled start time. Please contact the venue.");
            }

            booking.Status = TourBookingStatuses.Cancelled;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(booking.ExternalCalendarEventId))
        {
            await _calendarSyncService.DeleteSyncedEventAsync(booking.ExternalCalendarEventId, cancellationToken);
        }

        return PortalResult.Ok(MapTour(booking, tenant.TimeZoneId, minCancelCutoffUtc));
    }

    public async Task<PortalResult<CustomerReservationDto>> UpdateReservationOptionsAsync(
        Guid reservationId,
        UpdateReservationOptionsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var context = await ResolveCustomerContextAsync(dbContext, cancellationToken);
        if (!context.Succeeded)
        {
            return PortalResult.Fail<CustomerReservationDto>(context.StatusCode, context.ErrorMessage!);
        }

        var reservation = await dbContext.EventReservations
            .FirstOrDefaultAsync(r => r.Id == reservationId && r.CustomerUserId == context.CustomerUserId, cancellationToken);

        if (reservation is null)
        {
            return PortalResult.Fail<CustomerReservationDto>(StatusCodes.Status404NotFound, "Event reservation not found.");
        }

        if (!IsEditableReservationStatus(reservation.Status))
        {
            return PortalResult.Fail<CustomerReservationDto>(
                StatusCodes.Status409Conflict,
                $"Reservation options are locked when status is {reservation.Status}.");
        }

        var selectedSpaces = request.SelectedSpaceIds?.Distinct().ToList() ?? [];
        if (selectedSpaces.Count > 0)
        {
            var validSpaceCount = await dbContext.VenueSpaces
                .AsNoTracking()
                .CountAsync(s => s.IsActive && selectedSpaces.Contains(s.Id), cancellationToken);

            if (validSpaceCount != selectedSpaces.Count)
            {
                return PortalResult.Fail<CustomerReservationDto>(
                    StatusCodes.Status400BadRequest,
                    "One or more selected venue spaces are invalid for this venue.");
            }
        }

        var previousPackageName = reservation.PackageName;

        if (request.PackageId.HasValue)
        {
            var package = await dbContext.EventPackages
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    p => p.Id == request.PackageId.Value && p.IsActive && !p.IsSample && !p.IsDraft,
                    cancellationToken);

            if (package is null)
            {
                return PortalResult.Fail<CustomerReservationDto>(
                    StatusCodes.Status400BadRequest,
                    "Selected event package is invalid or not bookable for this venue.");
            }

            reservation.PackageId = package.Id;
            reservation.PackageName = package.Name;
            if (package.PriceCents.HasValue && package.PriceCents.Value > 0)
            {
                reservation.TotalContractCents = package.PriceCents.Value;
            }
        }

        var cleanedOptions = request.SelectedOptions?
            .Where(o => !string.IsNullOrWhiteSpace(o))
            .Select(o => o.Trim())
            .Take(20)
            .ToList() ?? [];

        reservation.SelectedSpaceIdsJson = JsonSerializer.Serialize(selectedSpaces);
        reservation.SelectedOptionsJson = JsonSerializer.Serialize(cleanedOptions);

        await dbContext.SaveChangesAsync(cancellationToken);

        if (_eventSheetLifecycleService is not null
            && !string.Equals(previousPackageName, reservation.PackageName, StringComparison.Ordinal))
        {
            await _eventSheetLifecycleService.SyncReservationDetailsToSheetAsync(
                reservation.Id,
                previousPackageName: previousPackageName,
                changeSource: "Customer portal package update",
                cancellationToken: cancellationToken);
        }

        return PortalResult.Ok(MapReservation(reservation));
    }

    public async Task<PortalResult<CheckoutSessionResponse>> InitiateReservationPaymentAsync(
        Guid reservationId,
        CustomerInitiatePaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        EventReservation? reservation;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var context = await ResolveCustomerContextAsync(dbContext, cancellationToken);
            if (!context.Succeeded)
            {
                return PortalResult.Fail<CheckoutSessionResponse>(context.StatusCode, context.ErrorMessage!);
            }

            reservation = await dbContext.EventReservations
                .AsNoTracking()
                .Include(r => r.Lead)
                .FirstOrDefaultAsync(r => r.Id == reservationId && r.CustomerUserId == context.CustomerUserId, cancellationToken);
        }

        if (reservation is null)
        {
            return PortalResult.Fail<CheckoutSessionResponse>(StatusCodes.Status404NotFound, "Event reservation not found.");
        }

        var checkoutResult = await _paymentService.CreateCheckoutSessionAsync(
            new CreateCheckoutRequest(
                PaymentType: request.PaymentType,
                ReservationId: reservation.Id,
                EventDate: reservation.EventDate,
                FullName: _currentUserService.FullName ?? reservation.Lead?.FullName ?? "Customer",
                Email: _currentUserService.Email ?? reservation.Lead?.Email ?? string.Empty,
                Phone: reservation.Lead?.Phone,
                EventType: reservation.Lead?.EventType,
                PackageName: reservation.PackageName,
                AcceptedNonRefundableTerms: request.AcceptedNonRefundableTerms,
                SuccessUrl: request.SuccessUrl ?? "/portal?payment=success",
                CancelUrl: request.CancelUrl ?? "/portal?payment=cancelled"),
            cancellationToken);

        return checkoutResult.Succeeded
            ? PortalResult.Ok(checkoutResult.Value!, checkoutResult.StatusCode)
            : PortalResult.Fail<CheckoutSessionResponse>(checkoutResult.StatusCode, checkoutResult.ErrorMessage ?? "Payment initiation failed.");
    }

    private async Task<ResolvedCustomerContext> ResolveCustomerContextAsync(
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return ResolvedCustomerContext.Fail(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return ResolvedCustomerContext.Fail(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        if (!_currentUserService.Roles.Contains(AppRoles.VenueCustomer, StringComparer.Ordinal)
            || _currentUserService.TenantId != _tenantContext.TenantId.Value)
        {
            return ResolvedCustomerContext.Fail(StatusCodes.Status403Forbidden, "Customer access is restricted to your registered venue.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

        if (tenant is null)
        {
            return ResolvedCustomerContext.Fail(StatusCodes.Status404NotFound, "Active venue tenant not found.");
        }

        return ResolvedCustomerContext.Ok(tenant, _currentUserService.UserId.Value);
    }

    private CustomerTourDto MapTour(TourBooking booking, string timeZoneId, DateTimeOffset minCancelCutoffUtc) =>
        new(
            BookingId: booking.Id,
            TourStartUtc: booking.TourStartUtc,
            TourEndUtc: booking.TourEndUtc,
            LocalTourLabel: _slotEngine.FormatLocalTourLabel(booking.TourStartUtc, booking.TourEndUtc, timeZoneId),
            Status: booking.Status,
            CanCancel: string.Equals(booking.Status, TourBookingStatuses.Confirmed, StringComparison.Ordinal)
                       && booking.TourStartUtc >= minCancelCutoffUtc,
            CreatedAtUtc: booking.CreatedAtUtc);

    private static CustomerLeadDto MapLead(Lead lead) =>
        new(
            Id: lead.Id,
            FullName: lead.FullName,
            Email: lead.Email,
            Phone: lead.Phone,
            EventType: lead.EventType,
            PreferredEventDate: lead.PreferredEventDate,
            GuestCountRange: lead.GuestCountRange,
            Notes: lead.Notes,
            Source: lead.Source,
            Status: lead.Status,
            CreatedAtUtc: lead.CreatedAtUtc);

    private static CustomerReservationDto MapReservation(EventReservation reservation)
    {
        var remaining = Math.Max(0, reservation.TotalContractCents - reservation.DepositPaidCents);
        return new CustomerReservationDto(
            Id: reservation.Id,
            EventDate: reservation.EventDate,
            SelectedSpaceIds: DeserializeGuidList(reservation.SelectedSpaceIdsJson),
            PackageId: reservation.PackageId,
            PackageName: reservation.PackageName,
            SelectedOptions: DeserializeStringList(reservation.SelectedOptionsJson),
            Status: reservation.Status,
            TotalContractCents: reservation.TotalContractCents,
            DepositPaidCents: reservation.DepositPaidCents,
            RemainingBalanceCents: remaining,
            BalanceDueDate: reservation.BalanceDueDate,
            CanEditOptions: IsEditableReservationStatus(reservation.Status),
            CreatedAtUtc: reservation.CreatedAtUtc);
    }

    private static CustomerPaymentDto MapPayment(Payment payment) =>
        new(
            Id: payment.Id,
            ReservationId: payment.ReservationId,
            Provider: payment.Provider,
            ExternalCheckoutId: payment.ExternalCheckoutId,
            ExternalPaymentId: payment.ExternalPaymentId,
            PaymentType: payment.PaymentType,
            AmountCents: payment.AmountCents,
            Currency: payment.Currency,
            Status: payment.Status,
            CreatedAtUtc: payment.CreatedAtUtc);

    private static bool IsEditableReservationStatus(string status) =>
        string.Equals(status, ReservationStatuses.PendingDeposit, StringComparison.Ordinal)
        || string.Equals(status, ReservationStatuses.DateHeld, StringComparison.Ordinal);

    private static TenantBookingRules DeserializeBookingRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return DefaultBookingRules;
        }

        try
        {
            return JsonSerializer.Deserialize<TenantBookingRules>(json, JsonOptions) ?? DefaultBookingRules;
        }
        catch (JsonException)
        {
            return DefaultBookingRules;
        }
    }

    private static List<Guid> DeserializeGuidList(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<Guid>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static List<string> DeserializeStringList(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private readonly record struct ResolvedCustomerContext(
        bool Succeeded,
        int StatusCode,
        string? ErrorMessage,
        Tenant? Tenant,
        Guid CustomerUserId)
    {
        public static ResolvedCustomerContext Ok(Tenant tenant, Guid customerUserId) =>
            new(true, StatusCodes.Status200OK, null, tenant, customerUserId);

        public static ResolvedCustomerContext Fail(int statusCode, string errorMessage) =>
            new(false, statusCode, errorMessage, null, Guid.Empty);
    }
}
